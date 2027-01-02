#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// GPU-бэкенд очереди [`ModGraphics`] (движок не знает о GPU): забирает
// команды модов каждый кадр, создаёт текстуры/шейдеры/меши и рисует их.
//
// Кадровый контракт:
//
// 1. `prepare(...)` — в начале кадра: ресурсные команды исполняются сразу,
//    команды отрисовки складываются в два списка (Screen/World) + текст;
//    uniform- и вершинный буферы кадра выгружаются на GPU.
// 2. `render_world(&mut pass)` — внутри surface-pass'а (3D, depth).
// 3. `render_screen(encoder, view)` — отдельный pass после `hud_flush` (2D).
// 4. `render_text(...)` — последним: глифы через шрифтовой рендерер HUD,
//    поэтому текст модов всегда поверх их квадов (документированное
//    ограничение: слой не учитывается, alpha глифа = 1).
//
// Контракт кастомного шейдера (см. `GraphicsCommand::RegisterShader`):
// точки входа `vs_main`/`fs_main`, тот же вершинный формат, group(0)
// binding(0) — uniform `ModUniforms`, group(1) — texture+sampler.

use std::collections::HashMap;

use glam::Mat4;

use factoryzation_engine::modding::graphics::{
    DrawCommand, DrawPayload, DrawSpec, GraphicsCommand, ModUniforms, ModVertex, RenderSpace,
};

use wgpu::util::DeviceExt;

/// Шаг слота uniform'а в буфере (dynamic offset, выравнивание wgpu).
const UNIFORM_STRIDE: u64 = 256;
/// Стартовое число слотов uniform-буфера.
const INITIAL_UNIFORM_SLOTS: u64 = 64;
/// Стартовый объём вершинного буфера кадра.
const INITIAL_VERTEX_BYTES: u64 = 64 * 1024;

/// Встроенный шейдер модов: текстура × цвет вершины, без освещения.
const BUILTIN_WGSL: &str = r#"
struct ModUniforms {
    view_proj: mat4x4<f32>,
    model: mat4x4<f32>,
    color_mul: vec4<f32>,
    params: vec4<f32>,
};

@group(0) @binding(0) var<uniform> u: ModUniforms;

struct VsIn {
    @location(0) position: vec3<f32>,
    @location(1) uv: vec2<f32>,
    @location(2) color: vec4<f32>,
};

struct VsOut {
    @builtin(position) clip: vec4<f32>,
    @location(0) uv: vec2<f32>,
    @location(1) color: vec4<f32>,
};

@vertex
fn vs_main(in: VsIn) -> VsOut {
    var out: VsOut;
    out.clip = u.view_proj * (u.model * vec4<f32>(in.position, 1.0));
    out.uv = in.uv;
    out.color = in.color * u.color_mul;
    return out;
}

@group(1) @binding(0) var t_diffuse: texture_2d<f32>;
@group(1) @binding(1) var t_sampler: sampler;

@fragment
fn fs_main(in: VsOut) -> @location(0) vec4<f32> {
    let tex = textureSample(t_diffuse, t_sampler, in.uv);
    return tex * in.color;
}
"#;

/// Текстура мода + bind-группы под оба сэмплера (nearest для экрана,
/// linear для мира).
struct TextureEntry {
    screen_bg: wgpu::BindGroup,
    world_bg: wgpu::BindGroup,
}

/// Сохраняемый меш на GPU.
struct MeshEntry {
    vertex_buffer: wgpu::Buffer,
    index_buffer: wgpu::Buffer,
    index_count: u32,
}

/// Кастомный шейдер: модуль + лениво создаваемые пайплайны.
struct ShaderEntry {
    module: wgpu::ShaderModule,
}

/// Подготовленный draw call кадра.
struct PreparedDraw {
    layer: i32,
    /// Индекс в `pipelines`.
    pipeline: usize,
    /// `None` — белая текстура-заглушка.
    texture: Option<String>,
    uniform_offset: u64,
    /// Смещение (в байтах) в общем вершинном буфере кадра.
    vertex_offset: u64,
    vertex_count: u32,
    /// Ключ сохраняемого меша (индексная отрисовка вместо geometry).
    mesh: Option<String>,
    index_count: u32,
}

/// Подготовленная надпись (только Screen).
struct PreparedText {
    layer: i32,
    text: String,
    x: f32,
    y: f32,
    size: f32,
    color: [f32; 4],
}

pub struct ModRenderBackend {
    textures: HashMap<String, TextureEntry>,
    shaders: HashMap<String, ShaderEntry>,
    meshes: HashMap<String, MeshEntry>,

    /// 0 — встроенный Screen, 1 — встроенный World, далее кастомные.
    pipelines: Vec<wgpu::RenderPipeline>,
    custom_pipelines: HashMap<(String, RenderSpace), usize>,

    uniform_layout: wgpu::BindGroupLayout,
    texture_layout: wgpu::BindGroupLayout,
    uniform_buffer: wgpu::Buffer,
    uniform_bind_group: wgpu::BindGroup,
    uniform_slots: u64,

    nearest_sampler: wgpu::Sampler,
    linear_sampler: wgpu::Sampler,
    white_screen_bg: wgpu::BindGroup,
    white_world_bg: wgpu::BindGroup,

    vertex_buffer: wgpu::Buffer,
    vertex_capacity: u64,

    surface_format: wgpu::TextureFormat,
    /// Последний вьюпорт (пиксели) — для конвертации текста в NDC.
    viewport: (u32, u32),

    // ===================== Состояние кадра =====================
    uniform_data: Vec<u8>,
    vertex_data: Vec<ModVertex>,
    screen_draws: Vec<PreparedDraw>,
    world_draws: Vec<PreparedDraw>,
    text_draws: Vec<PreparedText>,
    screen_offsets: Vec<u32>,
    world_offsets: Vec<u32>,
}

impl ModRenderBackend {
    pub fn new(device: &wgpu::Device, surface_format: wgpu::TextureFormat) -> Self {
        // group(0): uniform с dynamic offset (слот 256 байт).
        let uniform_layout = device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("mod uniform layout"),
            entries: &[wgpu::BindGroupLayoutEntry {
                binding: 0,
                visibility: wgpu::ShaderStages::VERTEX_FRAGMENT,
                ty: wgpu::BindingType::Buffer {
                    ty: wgpu::BufferBindingType::Uniform,
                    has_dynamic_offset: true,
                    min_binding_size: wgpu::BufferSize::new(
                        std::mem::size_of::<ModUniforms>() as u64
                    ),
                },
                count: None,
            }],
        });
        // group(1): текстура + сэмплер.
        let texture_layout = device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("mod texture layout"),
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

        let nearest_sampler = device.create_sampler(&wgpu::SamplerDescriptor {
            label: Some("mod nearest sampler"),
            address_mode_u: wgpu::AddressMode::ClampToEdge,
            address_mode_v: wgpu::AddressMode::ClampToEdge,
            address_mode_w: wgpu::AddressMode::ClampToEdge,
            mag_filter: wgpu::FilterMode::Nearest,
            min_filter: wgpu::FilterMode::Nearest,
            mipmap_filter: wgpu::FilterMode::Nearest,
            ..Default::default()
        });
        let linear_sampler = device.create_sampler(&wgpu::SamplerDescriptor {
            label: Some("mod linear sampler"),
            address_mode_u: wgpu::AddressMode::ClampToEdge,
            address_mode_v: wgpu::AddressMode::ClampToEdge,
            address_mode_w: wgpu::AddressMode::ClampToEdge,
            mag_filter: wgpu::FilterMode::Linear,
            min_filter: wgpu::FilterMode::Linear,
            mipmap_filter: wgpu::FilterMode::Nearest,
            ..Default::default()
        });

        // Белая текстура-заглушка (1×1) для цветных квадов без текстуры.
        let white = device.create_texture(&wgpu::TextureDescriptor {
            label: Some("mod white texture"),
            size: wgpu::Extent3d {
                width: 1,
                height: 1,
                depth_or_array_layers: 1,
            },
            mip_level_count: 1,
            sample_count: 1,
            dimension: wgpu::TextureDimension::D2,
            format: wgpu::TextureFormat::Rgba8Unorm,
            usage: wgpu::TextureUsages::TEXTURE_BINDING | wgpu::TextureUsages::COPY_DST,
            view_formats: &[],
        });
        let white_view = white.create_view(&wgpu::TextureViewDescriptor::default());
        let white_screen_bg = Self::texture_bind_group(
            device,
            &texture_layout,
            &white_view,
            &nearest_sampler,
            "mod white (screen)",
        );
        let white_world_bg = Self::texture_bind_group(
            device,
            &texture_layout,
            &white_view,
            &linear_sampler,
            "mod white (world)",
        );

        // Встроенный шейдер + пайплайны обоих пространств.
        let builtin = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("mod builtin shader"),
            source: wgpu::ShaderSource::Wgsl(BUILTIN_WGSL.into()),
        });
        let pipelines = vec![
            Self::build_pipeline(
                device,
                &builtin,
                surface_format,
                RenderSpace::Screen,
                &uniform_layout,
                &texture_layout,
                "mod screen pipeline",
            ),
            Self::build_pipeline(
                device,
                &builtin,
                surface_format,
                RenderSpace::World,
                &uniform_layout,
                &texture_layout,
                "mod world pipeline",
            ),
        ];

        let uniform_slots = INITIAL_UNIFORM_SLOTS;
        let uniform_buffer = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("mod uniform buffer"),
            size: uniform_slots * UNIFORM_STRIDE,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        let uniform_bind_group =
            Self::uniform_bind_group(device, &uniform_layout, &uniform_buffer);

        let vertex_capacity = INITIAL_VERTEX_BYTES;
        let vertex_buffer = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("mod vertex buffer"),
            size: vertex_capacity,
            usage: wgpu::BufferUsages::VERTEX | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });

        Self {
            textures: HashMap::new(),
            shaders: HashMap::new(),
            meshes: HashMap::new(),
            pipelines,
            custom_pipelines: HashMap::new(),
            uniform_layout,
            texture_layout,
            uniform_buffer,
            uniform_bind_group,
            uniform_slots,
            nearest_sampler,
            linear_sampler,
            white_screen_bg,
            white_world_bg,
            vertex_buffer,
            vertex_capacity,
            surface_format,
            viewport: (1280, 720),
            uniform_data: Vec::new(),
            vertex_data: Vec::new(),
            screen_draws: Vec::new(),
            world_draws: Vec::new(),
            text_draws: Vec::new(),
            screen_offsets: Vec::new(),
            world_offsets: Vec::new(),
        }
    }

    // ===================== Подготовка кадра =====================

    /// Забирает команды из очереди и готовит кадр.
    ///
    /// `draw == false` — исполняются только ресурсные команды (моды,
    /// загруженные в меню, продолжают регистрировать текстуры/шейдеры).
    pub fn prepare(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        commands: Vec<GraphicsCommand>,
        world_view_proj: Mat4,
        viewport: (u32, u32),
        render_draws: bool,
    ) {
        self.viewport = (viewport.0.max(1), viewport.1.max(1));
        self.uniform_data.clear();
        self.vertex_data.clear();
        self.screen_draws.clear();
        self.world_draws.clear();
        self.text_draws.clear();
        self.screen_offsets.clear();
        self.world_offsets.clear();

        let screen_view_proj = screen_view_proj(viewport.0, viewport.1);

        for command in commands {
            match command {
                GraphicsCommand::RegisterTexture {
                    mod_id,
                    name,
                    width,
                    height,
                    rgba,
                } => {
                    let key = scoped(&mod_id, &name);
                    self.register_texture(device, queue, &key, width, height, &rgba);
                }
                GraphicsCommand::RegisterShader {
                    mod_id,
                    name,
                    source,
                } => {
                    let key = scoped(&mod_id, &name);
                    self.register_shader(device, &key, &source);
                }
                GraphicsCommand::CreateMesh {
                    mod_id,
                    name,
                    vertices,
                    indices,
                } => {
                    let key = scoped(&mod_id, &name);
                    self.create_mesh(device, &key, &vertices, &indices);
                }
                GraphicsCommand::DestroyMesh { mod_id, name } => {
                    self.meshes.remove(&scoped(&mod_id, &name));
                }
                GraphicsCommand::ReleaseMod { mod_id } => {
                    self.release_mod(&mod_id);
                }
                GraphicsCommand::Draw(draw_cmd) => {
                    if render_draws {
                        self.push_draw(device, draw_cmd, screen_view_proj, world_view_proj);
                    }
                }
            }
        }

        self.screen_draws.sort_by_key(|d| d.layer);
        self.world_draws.sort_by_key(|d| d.layer);
        self.text_draws.sort_by_key(|t| t.layer);
        self.screen_offsets = self.screen_draws.iter().map(|d| d.uniform_offset as u32).collect();
        self.world_offsets = self.world_draws.iter().map(|d| d.uniform_offset as u32).collect();

        self.upload_frame(device, queue);
    }

    /// Ресурсные команды без рисования: удобно, когда кадр не идёт в мир.
    pub fn ingest(&mut self, device: &wgpu::Device, queue: &wgpu::Queue, commands: Vec<GraphicsCommand>) {
        self.prepare(device, queue, commands, Mat4::IDENTITY, (1, 1), false);
    }

    fn push_draw(
        &mut self,
        device: &wgpu::Device,
        draw: DrawCommand,
        screen_view_proj: Mat4,
        world_view_proj: Mat4,
    ) {
        let spec = draw.spec;
        let space = spec.space;
        let view_proj = match space {
            RenderSpace::Screen => screen_view_proj,
            RenderSpace::World => world_view_proj,
        };

        match draw.payload {
            DrawPayload::Text {
                text,
                x,
                y,
                size,
                color,
            } => {
                // Текст только в экранных координатах.
                if matches!(space, RenderSpace::Screen) && !text.is_empty() {
                    self.text_draws.push(PreparedText {
                        layer: spec.layer,
                        text,
                        x,
                        y,
                        size,
                        color,
                    });
                }
            }
            DrawPayload::Geometry(vertices) => {
                if vertices.is_empty() {
                    return;
                }
                let Some(pipeline) = self.resolve_pipeline(device, spec.shader.as_deref(), space)
                else {
                    return;
                };
                // Незарегистрированная текстура → белая заглушка.
                let texture = match &spec.texture {
                    Some(key) if self.textures.contains_key(key) => Some(key.clone()),
                    _ => None,
                };
                let uniform_offset = self.push_uniform(view_proj, &spec);
                let vertex_offset = (self.vertex_data.len() * std::mem::size_of::<ModVertex>()) as u64;
                let vertex_count = vertices.len() as u32;
                self.vertex_data.extend_from_slice(&vertices);
                self.draws_mut(space).push(PreparedDraw {
                    layer: spec.layer,
                    pipeline,
                    texture,
                    uniform_offset,
                    vertex_offset,
                    vertex_count,
                    mesh: None,
                    index_count: 0,
                });
            }
            DrawPayload::Mesh(name) => {
                let key = scoped(&draw.mod_id, &name);
                let Some(index_count) = self.meshes.get(&key).map(|m| m.index_count) else {
                    return;
                };
                let Some(pipeline) = self.resolve_pipeline(device, spec.shader.as_deref(), space)
                else {
                    return;
                };
                let texture = match &spec.texture {
                    Some(key) if self.textures.contains_key(key) => Some(key.clone()),
                    _ => None,
                };
                let uniform_offset = self.push_uniform(view_proj, &spec);
                self.draws_mut(space).push(PreparedDraw {
                    layer: spec.layer,
                    pipeline,
                    texture,
                    uniform_offset,
                    vertex_offset: 0,
                    vertex_count: 0,
                    mesh: Some(key),
                    index_count,
                });
            }
        }
    }

    /// Пишет uniform одного draw call'а в общий буфер кадра, возвращает offset.
    fn push_uniform(&mut self, view_proj: Mat4, spec: &DrawSpec) -> u64 {
        let start = self.uniform_data.len();
        let uniforms = ModUniforms {
            view_proj: view_proj.to_cols_array_2d(),
            model: spec.model,
            color_mul: spec.color_mul,
            params: spec.params,
        };
        self.uniform_data
            .extend_from_slice(bytemuck::bytes_of(&uniforms));
        // Выравнивание слота под dynamic offset (256).
        self.uniform_data.resize(start + UNIFORM_STRIDE as usize, 0);
        start as u64
    }

    fn draws_mut(&mut self, space: RenderSpace) -> &mut Vec<PreparedDraw> {
        match space {
            RenderSpace::Screen => &mut self.screen_draws,
            RenderSpace::World => &mut self.world_draws,
        }
    }

    /// Выгружает uniform/вершины кадра на GPU (с ростом буферов).
    fn upload_frame(&mut self, device: &wgpu::Device, queue: &wgpu::Queue) {
        if self.uniform_data.len() as u64 > self.uniform_slots * UNIFORM_STRIDE {
            let slots = ((self.uniform_data.len() as u64) / UNIFORM_STRIDE + 1)
                .next_power_of_two()
                .max(INITIAL_UNIFORM_SLOTS);
            self.uniform_buffer = device.create_buffer(&wgpu::BufferDescriptor {
                label: Some("mod uniform buffer"),
                size: slots * UNIFORM_STRIDE,
                usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
                mapped_at_creation: false,
            });
            self.uniform_bind_group =
                Self::uniform_bind_group(device, &self.uniform_layout, &self.uniform_buffer);
            self.uniform_slots = slots;
        }
        if !self.uniform_data.is_empty() {
            queue.write_buffer(&self.uniform_buffer, 0, &self.uniform_data);
        }

        let vertex_bytes =
            (self.vertex_data.len() * std::mem::size_of::<ModVertex>()) as u64;
        if vertex_bytes > self.vertex_capacity {
            let capacity = vertex_bytes.next_power_of_two().max(INITIAL_VERTEX_BYTES);
            self.vertex_buffer = device.create_buffer(&wgpu::BufferDescriptor {
                label: Some("mod vertex buffer"),
                size: capacity,
                usage: wgpu::BufferUsages::VERTEX | wgpu::BufferUsages::COPY_DST,
                mapped_at_creation: false,
            });
            self.vertex_capacity = capacity;
        }
        if vertex_bytes > 0 {
            queue.write_buffer(&self.vertex_buffer, 0, bytemuck::cast_slice(&self.vertex_data));
        }
    }

    // ===================== Отрисовка =====================

    /// 3D-отрисовка модов внутри surface-pass'а (depth уже включён).
    pub fn render_world<'p>(&'p self, pass: &mut wgpu::RenderPass<'p>) {
        for (i, draw) in self.world_draws.iter().enumerate() {
            self.issue(pass, draw, &self.world_offsets[i], RenderSpace::World);
        }
    }

    /// 2D-отрисовка модов отдельным pass'ом поверх HUD.
    pub fn render_screen(&self, encoder: &mut wgpu::CommandEncoder, target: &wgpu::TextureView) {
        if self.screen_draws.is_empty() {
            return;
        }
        {
            let mut pass = encoder.begin_render_pass(&wgpu::RenderPassDescriptor {
                label: Some("mod screen pass"),
                color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                    view: target,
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
            for (i, draw) in self.screen_draws.iter().enumerate() {
                self.issue(&mut pass, draw, &self.screen_offsets[i], RenderSpace::Screen);
            }
        }
    }

    /// Текст модов — последним (поверх их квадов и HUD).
    pub fn render_text(
        &self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        encoder: &mut wgpu::CommandEncoder,
        target: &wgpu::TextureView,
        text: &mut crate::engine::TextRenderer,
    ) {
        if self.text_draws.is_empty() {
            return;
        }
        // Пиксели (top-left, Y-down) → NDC (Y-up), как у HUD-текста.
        let (w, h) = self.viewport;
        let (w, h) = (w.max(1) as f32, h.max(1) as f32);
        for t in &self.text_draws {
            let ox = (t.x / w) * 2.0 - 1.0;
            let oy = 1.0 - (t.y / h) * 2.0;
            let scale = t.size * 2.0 / h;
            text.draw_text(&t.text, ox, oy, scale, t.color[0], t.color[1], t.color[2]);
        }
        text.flush_text(device, queue, encoder, target);
    }

    fn issue<'p>(
        &'p self,
        pass: &mut wgpu::RenderPass<'p>,
        draw: &'p PreparedDraw,
        offset: &'p u32,
        space: RenderSpace,
    ) {
        let Some(pipeline) = self.pipelines.get(draw.pipeline) else {
            return;
        };
        pass.set_pipeline(pipeline);
        pass.set_bind_group(0, &self.uniform_bind_group, std::slice::from_ref(offset));
        pass.set_bind_group(1, self.texture_bg(&draw.texture, space), &[]);
        if let Some(mesh_key) = &draw.mesh {
            let Some(mesh) = self.meshes.get(mesh_key) else {
                return;
            };
            pass.set_vertex_buffer(0, mesh.vertex_buffer.slice(..));
            pass.set_index_buffer(mesh.index_buffer.slice(..), wgpu::IndexFormat::Uint32);
            pass.draw_indexed(0..draw.index_count, 0, 0..1);
        } else {
            pass.set_vertex_buffer(0, self.vertex_buffer.slice(draw.vertex_offset..));
            pass.draw(0..draw.vertex_count, 0..1);
        }
    }

    fn texture_bg(&self, key: &Option<String>, space: RenderSpace) -> &wgpu::BindGroup {
        let white = match space {
            RenderSpace::Screen => &self.white_screen_bg,
            RenderSpace::World => &self.white_world_bg,
        };
        match key.as_deref().and_then(|k| self.textures.get(k)) {
            Some(entry) => match space {
                RenderSpace::Screen => &entry.screen_bg,
                RenderSpace::World => &entry.world_bg,
            },
            None => white,
        }
    }

    // ===================== Ресурсы =====================

    fn register_texture(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        key: &str,
        width: u32,
        height: u32,
        rgba: &[u8],
    ) {
        if width == 0 || height == 0 || rgba.len() != (width as usize) * (height as usize) * 4 {
            eprintln!("[ModRender] invalid texture {key} ({width}x{height})");
            return;
        }
        let texture = device.create_texture(&wgpu::TextureDescriptor {
            label: Some("mod texture"),
            size: wgpu::Extent3d {
                width,
                height,
                depth_or_array_layers: 1,
            },
            mip_level_count: 1,
            sample_count: 1,
            dimension: wgpu::TextureDimension::D2,
            format: wgpu::TextureFormat::Rgba8Unorm,
            usage: wgpu::TextureUsages::TEXTURE_BINDING | wgpu::TextureUsages::COPY_DST,
            view_formats: &[],
        });
        queue.write_texture(
            wgpu::ImageCopyTexture {
                texture: &texture,
                mip_level: 0,
                origin: wgpu::Origin3d::ZERO,
                aspect: wgpu::TextureAspect::All,
            },
            rgba,
            wgpu::ImageDataLayout {
                offset: 0,
                bytes_per_row: Some(width * 4),
                rows_per_image: Some(height),
            },
            wgpu::Extent3d {
                width,
                height,
                depth_or_array_layers: 1,
            },
        );
        let view = texture.create_view(&wgpu::TextureViewDescriptor::default());
        let screen_bg = Self::texture_bind_group(
            device,
            &self.texture_layout,
            &view,
            &self.nearest_sampler,
            key,
        );
        let world_bg = Self::texture_bind_group(
            device,
            &self.texture_layout,
            &view,
            &self.linear_sampler,
            key,
        );
        self.textures.insert(
            key.to_string(),
            TextureEntry {
                screen_bg,
                world_bg,
            },
        );
    }

    fn register_shader(&mut self, device: &wgpu::Device, key: &str, source: &str) {
        device.push_error_scope(wgpu::ErrorFilter::Validation);
        let module = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some(key),
            source: wgpu::ShaderSource::Wgsl(source.into()),
        });
        let error = pollster::block_on(device.pop_error_scope());
        if let Some(error) = error {
            eprintln!("[ModRender] shader {key} rejected: {error}");
            self.shaders.remove(key);
            return;
        }
        // Старые пайплайны этого шейдера больше неактуальны.
        let stale: Vec<(String, RenderSpace)> = self
            .custom_pipelines
            .keys()
            .filter(|(k, _)| k.as_str() == key)
            .cloned()
            .collect();
        for k in stale {
            self.custom_pipelines.remove(&k);
        }
        self.shaders.insert(key.to_string(), ShaderEntry { module });
    }

    fn create_mesh(
        &mut self,
        device: &wgpu::Device,
        key: &str,
        vertices: &[ModVertex],
        indices: &[u32],
    ) {
        if vertices.is_empty() || indices.is_empty() {
            return;
        }
        let vertex_buffer = device.create_buffer_init(&wgpu::util::BufferInitDescriptor {
            label: Some("mod mesh verts"),
            contents: bytemuck::cast_slice(vertices),
            usage: wgpu::BufferUsages::VERTEX,
        });
        let index_buffer = device.create_buffer_init(&wgpu::util::BufferInitDescriptor {
            label: Some("mod mesh indices"),
            contents: bytemuck::cast_slice(indices),
            usage: wgpu::BufferUsages::INDEX,
        });
        self.meshes.insert(
            key.to_string(),
            MeshEntry {
                vertex_buffer,
                index_buffer,
                index_count: indices.len() as u32,
            },
        );
    }

    /// Полная выгрузка GPU-ресурсов мода.
    fn release_mod(&mut self, mod_id: &str) {
        let prefix = format!("{mod_id}/");
        self.textures.retain(|k, _| !k.starts_with(prefix.as_str()));
        self.meshes.retain(|k, _| !k.starts_with(prefix.as_str()));
        self.shaders.retain(|k, _| !k.starts_with(prefix.as_str()));
        let stale: Vec<(String, RenderSpace)> = self
            .custom_pipelines
            .keys()
            .filter(|(k, _)| k.starts_with(prefix.as_str()))
            .cloned()
            .collect();
        for k in stale {
            self.custom_pipelines.remove(&k);
        }
    }

    // ===================== Пайплайны =====================

    /// Индекс пайплайна для draw call'а; `None` — кастомный шейдер невалиден
    /// (команда отбрасывается, ошибка уже напечатана).
    fn resolve_pipeline(
        &mut self,
        device: &wgpu::Device,
        shader: Option<&str>,
        space: RenderSpace,
    ) -> Option<usize> {
        let Some(key) = shader else {
            return Some(match space {
                RenderSpace::Screen => 0,
                RenderSpace::World => 1,
            });
        };
        if let Some(&idx) = self.custom_pipelines.get(&(key.to_string(), space)) {
            return Some(idx);
        }
        // Иммутабельные заимствования `self` заканчиваются вместе с блоком.
        let pipeline = {
            let entry = self.shaders.get(key)?;
            device.push_error_scope(wgpu::ErrorFilter::Validation);
            Self::build_pipeline(
                device,
                &entry.module,
                self.surface_format,
                space,
                &self.uniform_layout,
                &self.texture_layout,
                key,
            )
        };
        let error = pollster::block_on(device.pop_error_scope());
        if let Some(error) = error {
            eprintln!("[ModRender] pipeline for {key} rejected: {error}");
            self.shaders.remove(key);
            return None;
        }
        let idx = self.pipelines.len();
        self.pipelines.push(pipeline);
        self.custom_pipelines.insert((key.to_string(), space), idx);
        Some(idx)
    }

    #[allow(clippy::too_many_arguments)]
    fn build_pipeline(
        device: &wgpu::Device,
        module: &wgpu::ShaderModule,
        format: wgpu::TextureFormat,
        space: RenderSpace,
        uniform_layout: &wgpu::BindGroupLayout,
        texture_layout: &wgpu::BindGroupLayout,
        label: &str,
    ) -> wgpu::RenderPipeline {
        let layout = device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some(label),
            bind_group_layouts: &[uniform_layout, texture_layout],
            push_constant_ranges: &[],
        });
        // Screen — без depth (pass без depth-вложения), World — depth-test
        // LessEqual + запись (surface-pass c Depth32Float).
        let depth_stencil = match space {
            RenderSpace::Screen => None,
            RenderSpace::World => Some(wgpu::DepthStencilState {
                format: wgpu::TextureFormat::Depth32Float,
                depth_write_enabled: true,
                // Reversed-Z: инвертированное сравнение (см. gl_renderer).
                depth_compare: wgpu::CompareFunction::GreaterEqual,
                stencil: wgpu::StencilState::default(),
                bias: wgpu::DepthBiasState::default(),
            }),
        };
        let attributes = wgpu::vertex_attr_array![0 => Float32x3, 1 => Float32x2, 2 => Float32x4];
        device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
            label: Some(label),
            layout: Some(&layout),
            vertex: wgpu::VertexState {
                module,
                entry_point: "vs_main",
                compilation_options: Default::default(),
                buffers: &[wgpu::VertexBufferLayout {
                    array_stride: std::mem::size_of::<ModVertex>() as u64,
                    step_mode: wgpu::VertexStepMode::Vertex,
                    attributes: &attributes,
                }],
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
                polygon_mode: wgpu::PolygonMode::Fill,
                // Обход модов не нормализуется — обе ориентации видимы.
                cull_mode: None,
                front_face: wgpu::FrontFace::Ccw,
                ..Default::default()
            },
            depth_stencil,
            multisample: wgpu::MultisampleState::default(),
            multiview: None,
        })
    }

    fn uniform_bind_group(
        device: &wgpu::Device,
        layout: &wgpu::BindGroupLayout,
        buffer: &wgpu::Buffer,
    ) -> wgpu::BindGroup {
        device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("mod uniform bind group"),
            layout,
            entries: &[wgpu::BindGroupEntry {
                binding: 0,
                resource: buffer.as_entire_binding(),
            }],
        })
    }

    fn texture_bind_group(
        device: &wgpu::Device,
        layout: &wgpu::BindGroupLayout,
        view: &wgpu::TextureView,
        sampler: &wgpu::Sampler,
        label: &str,
    ) -> wgpu::BindGroup {
        device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some(label),
            layout,
            entries: &[
                wgpu::BindGroupEntry {
                    binding: 0,
                    resource: wgpu::BindingResource::TextureView(view),
                },
                wgpu::BindGroupEntry {
                    binding: 1,
                    resource: wgpu::BindingResource::Sampler(sampler),
                },
            ],
        })
    }
}

/// Scoped-ключ ресурса: `имя_мода/имя`.
fn scoped(mod_id: &str, name: &str) -> String {
    format!("{mod_id}/{name}")
}

/// Экранный view-projection: пиксели (top-left, Y-down) → NDC.
fn screen_view_proj(width: u32, height: u32) -> Mat4 {
    let w = width.max(1) as f32;
    let h = height.max(1) as f32;
    Mat4::from_cols_array(&[
        2.0 / w,
        0.0,
        0.0,
        0.0,
        0.0,
        -2.0 / h,
        0.0,
        0.0,
        0.0,
        0.0,
        1.0,
        0.0,
        -1.0,
        1.0,
        0.0,
        1.0,
    ])
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn screen_projection_maps_corners() {
        let m = screen_view_proj(1920, 1080);
        // Левый верхний угол пикселей → NDC (-1, 1).
        let top_left = m * glam::Vec4::new(0.0, 0.0, 0.0, 1.0);
        assert!((top_left.x + 1.0).abs() < 1e-5);
        assert!((top_left.y - 1.0).abs() < 1e-5);
        // Правый нижний → (1, -1): ось Y перевёрнута.
        let bottom_right = m * glam::Vec4::new(1920.0, 1080.0, 0.0, 1.0);
        assert!((bottom_right.x - 1.0).abs() < 1e-5);
        assert!((bottom_right.y + 1.0).abs() < 1e-5);
    }

    #[test]
    fn scoped_key_is_namespaced() {
        assert_eq!(scoped("my-mod", "icon"), "my-mod/icon");
    }

    #[test]
    fn uniform_slot_is_padded_to_stride() {
        // Ручная проверка инварианта `push_uniform`: слот всегда кратен 256.
        let mut data: Vec<u8> = Vec::new();
        let spec = DrawSpec::default();
        let uniforms = ModUniforms {
            view_proj: identity(),
            model: spec.model,
            color_mul: spec.color_mul,
            params: spec.params,
        };
        let start = data.len();
        data.extend_from_slice(bytemuck::bytes_of(&uniforms));
        data.resize(start + UNIFORM_STRIDE as usize, 0);
        assert_eq!(data.len(), UNIFORM_STRIDE as usize);
        assert_eq!(std::mem::size_of::<ModUniforms>(), 160);
    }

    fn identity() -> [[f32; 4]; 4] {
        [
            [1.0, 0.0, 0.0, 0.0],
            [0.0, 1.0, 0.0, 0.0],
            [0.0, 0.0, 1.0, 0.0],
            [0.0, 0.0, 0.0, 1.0],
        ]
    }
}
