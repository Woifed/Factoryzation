#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Перенос `Engine/HudRenderer.cs` — базовый partial HUD: wgpu-пайплайны
// (hud + изометрический блок), текстовый рендерер, атлас и текстура
// кристалла. Методы живут в hud_renderer_{hotbar,inventory,chat,icons}.rs.
//
// Ограничение wgpu: HUD-пайплайны — depth_compare Always, depth_write=false.

use std::cell::{Cell, RefCell};

use wgpu::util::DeviceExt;

use factoryzation_common::world::AtlasConfig;

/// Один draw-диапазон в накопленном буфере изометрических иконок.
pub(crate) struct BlockDraw {
    pub(crate) start: u32,
    pub(crate) count: u32,
    pub(crate) crystal: bool,
}

pub struct HudRenderer {
    pub(crate) device: Arc<wgpu::Device>,
    pub(crate) queue: Arc<wgpu::Queue>,
    pub(crate) surface_format: wgpu::TextureFormat,

    hud_pipeline: RefCell<Option<wgpu::RenderPipeline>>,
    hud_vertex_buf: RefCell<Option<wgpu::Buffer>>,
    block_pipeline: RefCell<Option<wgpu::RenderPipeline>>,
    block_vertex_buf: RefCell<Option<wgpu::Buffer>>,

    /// Bind-группы текстур для изометрических иконок: атлас и автономная
    /// текстура кристалла (обе — texture+sampler).
    atlas_bind_group: RefCell<Option<wgpu::BindGroup>>,
    crystal_bind_group: RefCell<Option<wgpu::BindGroup>>,

    /// Накопленные вершины цветных HUD-треугольников (pos2 + rgba4).
    pub(crate) colored_verts: RefCell<Vec<f32>>,
    /// Накопленные вершины иконок (pos2 + uv2 + shade + alpha).
    pub(crate) block_verts: RefCell<Vec<f32>>,
    pub(crate) block_draws: RefCell<Vec<BlockDraw>>,

    pub(crate) text: RefCell<Option<crate::engine::TextRenderer>>,
    pub(crate) atlas_cols: Cell<u32>,
    pub(crate) atlas_rows: Cell<u32>,
    pub(crate) atlas_tile_size: Cell<u32>,

    /// Флаг наличия отдельной текстуры кристалла (bbmodel-иконки).
    pub(crate) has_crystal_texture: Cell<bool>,

    box_verts_buffer: RefCell<Vec<f32>>,
}

/// C#: `HudRenderer.HotbarSize`/`OpenStorageTopY`.
pub(crate) const HOTBAR_SIZE: usize = 9;
pub(crate) const OPEN_STORAGE_TOP_Y: f32 = 0.6;

use std::sync::Arc;

impl HudRenderer {
    pub fn new(
        device: &Arc<wgpu::Device>,
        queue: &Arc<wgpu::Queue>,
        surface_format: wgpu::TextureFormat,
    ) -> Self {
        Self {
            device: device.clone(),
            queue: queue.clone(),
            surface_format,
            hud_pipeline: RefCell::new(None),
            hud_vertex_buf: RefCell::new(None),
            block_pipeline: RefCell::new(None),
            block_vertex_buf: RefCell::new(None),
            atlas_bind_group: RefCell::new(None),
            crystal_bind_group: RefCell::new(None),
            colored_verts: RefCell::new(Vec::new()),
            block_verts: RefCell::new(Vec::new()),
            block_draws: RefCell::new(Vec::new()),
            text: RefCell::new(None),
            atlas_cols: Cell::new(1),
            atlas_rows: Cell::new(1),
            atlas_tile_size: Cell::new(16),
            has_crystal_texture: Cell::new(false),
            box_verts_buffer: RefCell::new(vec![0.0; 18 * 5]),
        }
    }

    /// C#: `Initialize(atlas, crystalTexture)` + SetupHUD/SetupIsometricBlock
    /// + создание TextRenderer.
    pub fn initialize(&self, atlas: &crate::engine::TextureAtlas, crystal_texture: &wgpu::TextureView) {
        self.atlas_cols.set(atlas.columns().max(1));
        self.atlas_rows.set(atlas.rows().max(1));
        self.atlas_tile_size.set(atlas.tile_size().max(1));
        self.has_crystal_texture.set(true);

        let hud_module = self
            .device
            .create_shader_module(wgpu::ShaderModuleDescriptor {
                label: Some("hud shader"),
                source: wgpu::ShaderSource::Wgsl(Self::HUD_WGSL.into()),
            });
        let block_module = self
            .device
            .create_shader_module(wgpu::ShaderModuleDescriptor {
                label: Some("isometric block shader"),
                source: wgpu::ShaderSource::Wgsl(Self::BLOCK_WGSL.into()),
            });

        // Иконки блоков: одна текстурная bind-группа (текстура + сэмплер),
        // переключаемая между атласом и автономной текстурой кристалла.
        let block_bgl = self
            .device
            .create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
                label: Some("hud block bind group layout"),
                entries: &[
                    wgpu::BindGroupLayoutEntry {
                        binding: 0,
                        visibility: wgpu::ShaderStages::FRAGMENT,
                        ty: wgpu::BindingType::Texture {
                            sample_type: wgpu::TextureSampleType::Float { filterable: true },
                            view_dimension: wgpu::TextureViewDimension::D2,
                            multisampled: false,
                        },
                        count: None,
                    },
                    wgpu::BindGroupLayoutEntry {
                        binding: 1,
                        visibility: wgpu::ShaderStages::FRAGMENT,
                        ty: wgpu::BindingType::Sampler(wgpu::SamplerBindingType::Filtering),
                        count: None,
                    },
                ],
            });

        // HUD-пайплайн (pass-through вершины pos2+color4): без текстуры и depth.
        let hud_attrs = wgpu::vertex_attr_array![0 => Float32x2, 1 => Float32x4];
        *self.hud_pipeline.borrow_mut() = Some(Self::build_pipeline(
            &self.device,
            &hud_module,
            self.surface_format,
            "hud",
            &[],
            24,
            &hud_attrs,
        ));
        let block_attrs = wgpu::vertex_attr_array![0 => Float32x2, 1 => Float32x2, 2 => Float32, 3 => Float32];
        *self.block_pipeline.borrow_mut() = Some(Self::build_pipeline(
            &self.device,
            &block_module,
            self.surface_format,
            "hud block",
            &[&block_bgl],
            24,
            &block_attrs,
        ));

        // Сэмплер как в C# TextureAtlas: Repeat + Nearest.
        let sampler = self.device.create_sampler(&wgpu::SamplerDescriptor {
            label: Some("hud sampler"),
            address_mode_u: wgpu::AddressMode::Repeat,
            address_mode_v: wgpu::AddressMode::Repeat,
            address_mode_w: wgpu::AddressMode::Repeat,
            mag_filter: wgpu::FilterMode::Nearest,
            min_filter: wgpu::FilterMode::Nearest,
            mipmap_filter: wgpu::FilterMode::Nearest,
            ..Default::default()
        });
        if let Some(atlas_view) = atlas.texture_view() {
            *self.atlas_bind_group.borrow_mut() =
                Some(self.device.create_bind_group(&wgpu::BindGroupDescriptor {
                    label: Some("hud atlas bind group"),
                    layout: &block_bgl,
                    entries: &[
                        wgpu::BindGroupEntry {
                            binding: 0,
                            resource: wgpu::BindingResource::TextureView(atlas_view),
                        },
                        wgpu::BindGroupEntry {
                            binding: 1,
                            resource: wgpu::BindingResource::Sampler(&sampler),
                        },
                    ],
                }));
        }
        *self.crystal_bind_group.borrow_mut() =
            Some(self.device.create_bind_group(&wgpu::BindGroupDescriptor {
                label: Some("hud crystal bind group"),
                layout: &block_bgl,
                entries: &[
                    wgpu::BindGroupEntry {
                        binding: 0,
                        resource: wgpu::BindingResource::TextureView(crystal_texture),
                    },
                    wgpu::BindGroupEntry {
                        binding: 1,
                        resource: wgpu::BindingResource::Sampler(&sampler),
                    },
                ],
            }));

        // Вершинные буферы создаются пустыми и растут по мере надобности.
        *self.hud_vertex_buf.borrow_mut() = Some(Self::create_vertex_buf(
            &self.device,
            "hud verts",
            64 * 5 * 4,
        ));
        *self.block_vertex_buf.borrow_mut() = Some(Self::create_vertex_buf(
            &self.device,
            "hud block verts",
            64 * 5 * 4,
        ));

        *self.text.borrow_mut() = Some(crate::engine::TextRenderer::new(
            &self.device,
            &self.queue,
            self.surface_format,
        ));
    }

    /// Дорисовывает накопленные HUD-примитивы в переданный encoder.
    /// Порядок слоёв как в C#-версии (немедленная отрисовка):
    /// цветные треугольники (фон хотбара) → квады (панели/оверлеи) →
    /// изометрические иконки блоков → глифы текста.
    pub fn flush(
        &self,
        _device: &Arc<wgpu::Device>,
        _queue: &Arc<wgpu::Queue>,
        encoder: &mut wgpu::CommandEncoder,
        target_view: &wgpu::TextureView,
    ) {
        // 1. Цветные HUD-треугольники (pos2 + rgba4, stride 24).
        let colored = std::mem::take(&mut *self.colored_verts.borrow_mut());
        if !colored.is_empty() {
            let needed = std::mem::size_of_val(colored.as_slice()) as u64;
            let mut buf_slot = self.hud_vertex_buf.borrow_mut();
            let buf = buf_slot.get_or_insert_with(|| {
                Self::create_vertex_buf(&self.device, "hud verts", 1024)
            });
            if buf.size() < needed {
                *buf = Self::create_vertex_buf(&self.device, "hud verts", needed.next_power_of_two());
            }
            self.queue.write_buffer(buf, 0, bytemuck::cast_slice(&colored));
            let pipeline_slot = self.hud_pipeline.borrow();
            if let Some(pipeline) = pipeline_slot.as_ref() {
                let mut pass = encoder.begin_render_pass(&wgpu::RenderPassDescriptor {
                    label: Some("hud colored pass"),
                    color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                        view: target_view,
                        resolve_target: None,
                        ops: wgpu::Operations {
                            load: wgpu::LoadOp::Load,
                            store: wgpu::StoreOp::Store,
                        },
                    })],
                    depth_stencil_attachment: None,
                    timestamp_writes: None,
                    occlusion_query_set: None,
                });
                pass.set_pipeline(pipeline);
                pass.set_vertex_buffer(0, buf.slice(..));
                pass.draw(0..(colored.len() / 6) as u32, 0..1);
            }
        }

        // 2. Цветные квады TextRenderer (панели инвентаря, оверлеи).
        if let Some(text) = self.text.borrow_mut().as_mut() {
            text.flush_quads(&self.device, &self.queue, encoder, target_view);
        }

        // 3. Изометрические иконки блоков (атлас / текстура кристалла).
        let block_verts = std::mem::take(&mut *self.block_verts.borrow_mut());
        let block_draws = std::mem::take(&mut *self.block_draws.borrow_mut());
        if !block_verts.is_empty() && !block_draws.is_empty() {
            let needed = std::mem::size_of_val(block_verts.as_slice()) as u64;
            let mut buf_slot = self.block_vertex_buf.borrow_mut();
            let buf = buf_slot.get_or_insert_with(|| {
                Self::create_vertex_buf(&self.device, "hud block verts", 1024)
            });
            if buf.size() < needed {
                *buf = Self::create_vertex_buf(
                    &self.device,
                    "hud block verts",
                    needed.next_power_of_two(),
                );
            }
            self.queue
                .write_buffer(buf, 0, bytemuck::cast_slice(&block_verts));
            let pipeline_slot = self.block_pipeline.borrow();
            let atlas_slot = self.atlas_bind_group.borrow();
            let crystal_slot = self.crystal_bind_group.borrow();
            if let Some(pipeline) = pipeline_slot.as_ref() {
                let mut pass = encoder.begin_render_pass(&wgpu::RenderPassDescriptor {
                    label: Some("hud block pass"),
                    color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                        view: target_view,
                        resolve_target: None,
                        ops: wgpu::Operations {
                            load: wgpu::LoadOp::Load,
                            store: wgpu::StoreOp::Store,
                        },
                    })],
                    depth_stencil_attachment: None,
                    timestamp_writes: None,
                    occlusion_query_set: None,
                });
                pass.set_pipeline(pipeline);
                pass.set_vertex_buffer(0, buf.slice(..));
                for d in &block_draws {
                    let bg = if d.crystal {
                        crystal_slot.as_ref()
                    } else {
                        atlas_slot.as_ref()
                    };
                    if let Some(bg) = bg {
                        pass.set_bind_group(0, bg, &[]);
                        pass.draw(d.start..d.start + d.count, 0..1);
                    }
                }
            }
        }

        // 4. Глифы текста поверх иконок.
        if let Some(text) = self.text.borrow_mut().as_mut() {
            text.flush_text(&self.device, &self.queue, encoder, target_view);
        }
    }

    /// Сбрасывает накопленные HUD-примитивы (начало кадра).
    pub fn clear(&self) {
        self.colored_verts.borrow_mut().clear();
        self.block_verts.borrow_mut().clear();
        self.block_draws.borrow_mut().clear();
        if let Some(text) = self.text.borrow_mut().as_mut() {
            text.clear();
        }
    }

    fn build_pipeline(
        device: &wgpu::Device,
        module: &wgpu::ShaderModule,
        format: wgpu::TextureFormat,
        label: &str,
        bind_group_layouts: &[&wgpu::BindGroupLayout],
        stride: u64,
        attributes: &[wgpu::VertexAttribute],
    ) -> wgpu::RenderPipeline {
        let layout = device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some(label),
            bind_group_layouts,
            push_constant_ranges: &[],
        });
        let buffers = [wgpu::VertexBufferLayout {
            array_stride: stride,
            step_mode: wgpu::VertexStepMode::Vertex,
            attributes,
        }];
        device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
            label: Some(label),
            layout: Some(&layout),
            vertex: wgpu::VertexState {
                module,
                entry_point: "vs_main",
                compilation_options: Default::default(),
                buffers: &buffers,
            },
            fragment: Some(wgpu::FragmentState {
                module,
                entry_point: "fs_main",
                compilation_options: Default::default(),
                targets: &[Some(wgpu::ColorTargetState {
                    format,
                    blend: Some(wgpu::BlendState::ALPHA_BLENDING),
                    write_mask: wgpu::ColorWrites::ALL,
                })],
            }),
            primitive: wgpu::PrimitiveState {
                topology: wgpu::PrimitiveTopology::TriangleList,
                ..Default::default()
            },
            // HUD-оверлей рисуется в surface-pass без depth-атачмента.
            depth_stencil: None,
            multisample: wgpu::MultisampleState::default(),
            multiview: None,
        })
    }

    fn create_vertex_buf(device: &wgpu::Device, label: &str, size: u64) -> wgpu::Buffer {
        device.create_buffer(&wgpu::BufferDescriptor {
            label: Some(label),
            size,
            usage: wgpu::BufferUsages::VERTEX | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        })
    }

    /// Проекция изометрии (C#: `IsoProject`).
    pub(crate) fn iso_project(x: f32, y: f32, z: f32) -> (f32, f32) {
        ((x - z) * 0.866, y - (x + z) * 0.5)
    }

    /// Цвет тайла атласа в UV (для HUD-иконок).
    pub(crate) fn atlas_tile_uv(
        &self,
        block: factoryzation_common::items::BlockId,
    ) -> (f32, f32, f32, f32) {
        let cols = self.atlas_cols.get();
        let rows = self.atlas_rows.get();
        let tile = self.atlas_tile_size.get() as f32;
        let col = (block as u32) % cols;
        let row = (block as u32) / cols;
        let inv_w = 1.0 / (cols as f32 * tile);
        let inv_h = 1.0 / (rows as f32 * tile);
        (
            col as f32 * tile * inv_w,
            row as f32 * tile * inv_h,
            (col + 1) as f32 * tile * inv_w,
            (row + 1) as f32 * tile * inv_h,
        )
    }
}

// Перенос `Shaders/hud.vert|frag` (pass-through цвет вершин) и
// `Shaders/block.vert|frag` (изометрическая иконка блока, освещение по
// грани, альфа вершины = uAlpha).
impl HudRenderer {
    const HUD_WGSL: &'static str = r#"
struct VsIn {
    @location(0) pos: vec2<f32>,
    @location(1) color: vec4<f32>,
};
struct VsOut {
    @builtin(position) clip: vec4<f32>,
    @location(0) color: vec4<f32>,
};
@vertex
fn vs_main(in: VsIn) -> VsOut {
    var out: VsOut;
    out.clip = vec4<f32>(in.pos, 0.0, 1.0);
    out.color = in.color;
    return out;
}
@fragment
fn fs_main(in: VsOut) -> @location(0) vec4<f32> {
    return in.color;
}
"#;

    const BLOCK_WGSL: &'static str = r#"
@group(0) @binding(0) var u_tex: texture_2d<f32>;
@group(0) @binding(1) var u_sampler: sampler;
struct VsIn {
    @location(0) pos: vec2<f32>,
    @location(1) uv: vec2<f32>,
    @location(2) shade: f32,
    @location(3) alpha: f32,
};
struct VsOut {
    @builtin(position) clip: vec4<f32>,
    @location(0) uv: vec2<f32>,
    @location(1) shade: f32,
    @location(2) alpha: f32,
};
@vertex
fn vs_main(in: VsIn) -> VsOut {
    var out: VsOut;
    out.clip = vec4<f32>(in.pos, 0.0, 1.0);
    out.uv = in.uv;
    out.shade = in.shade;
    out.alpha = in.alpha;
    return out;
}
@fragment
fn fs_main(in: VsOut) -> @location(0) vec4<f32> {
    let tex = textureSample(u_tex, u_sampler, in.uv);
    var lighting: f32;
    if (in.shade > 1.5) {
        lighting = 1.0;
    } else if (in.shade > 0.5) {
        lighting = 0.75;
    } else {
        lighting = 0.55;
    }
    return vec4<f32>(tex.rgb * lighting, tex.a * in.alpha);
}
"#;
}
