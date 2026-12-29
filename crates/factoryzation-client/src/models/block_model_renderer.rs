use std::cell::{Cell, RefCell};
use std::collections::{HashMap, HashSet};
use std::sync::{Arc, Weak};

use bytemuck::{Pod, Zeroable};
use glam::{Mat4, Vec3};
use wgpu::util::DeviceExt;

use factoryzation_common::math::Vector3Int;
use factoryzation_common::world::{BlockId, Chunk};
use factoryzation_game::world::VoxelWorld;

use super::abstractions::IMeshBuilder;
use super::bb_mesh_builder::BbMeshBuilder;
use super::bb_model_loader::BbModelLoader;
use super::model_cache::ModelCache;

use factoryzation_engine::rendering::ModelTextureRegistry;

/// Максимум источников света фонарей (аналог `MaxLights` из C#).
pub const MAX_LIGHTS: usize = 16;

/// Максимум draw'ей на кадр в одном uniform-буфере.
pub(crate) const MAX_UNIFORM_DRAWS: usize = 4096;

/// WGSL-аналог `Shaders/item.vert` + `Shaders/item.frag`.
const ITEM_SHADER: &str = r#"
struct ViewProj {
    view_proj: mat4x4<f32>,
};
@group(0) @binding(0) var<uniform> u_view_proj: ViewProj;

struct ModelU {
    model: mat4x4<f32>,
    glow: f32,
};
@group(1) @binding(0) var<uniform> u_model: ModelU;

@group(2) @binding(0) var u_texture: texture_2d<f32>;
@group(2) @binding(1) var u_sampler: sampler;

struct VsIn {
    @location(0) position: vec3<f32>,
    @location(1) normal: vec3<f32>,
    @location(2) uv: vec2<f32>,
};

struct VsOut {
    @builtin(position) clip: vec4<f32>,
    @location(0) uv: vec2<f32>,
    @location(1) normal: vec3<f32>,
};

@vertex
fn vs_main(in: VsIn) -> VsOut {
    var out: VsOut;
    let world = u_model.model * vec4<f32>(in.position, 1.0);
    out.clip = u_view_proj.view_proj * world;
    out.uv = in.uv;
    // C#: mat3(transpose(inverse(uModel))) * inNormal.
    let c0 = u_model.model[0].xyz;
    let c1 = u_model.model[1].xyz;
    let c2 = u_model.model[2].xyz;
    let n0 = cross(c1, c2);
    let n1 = cross(c2, c0);
    let n2 = cross(c0, c1);
    let det = dot(c0, n0);
    let normal_mat = mat3x3<f32>(n0 / det, n1 / det, n2 / det);
    out.normal = normal_mat * in.normal;
    return out;
}

@fragment
fn fs_main(in: VsOut) -> @location(0) vec4<f32> {
    let tex = textureSample(u_texture, u_sampler, in.uv);
    if (tex.a < 0.1) {
        discard;
    }
    if (u_model.glow >= 0.5) {
        // Self-illuminated model (e.g. lantern): full texture color plus a
        // warm emission boost.
        let glow = tex.rgb * 1.2 + vec3<f32>(0.35, 0.22, 0.08);
        return vec4<f32>(glow, tex.a);
    }
    let light_dir = normalize(vec3<f32>(0.3, 1.0, 0.5));
    let diff = max(dot(in.normal, light_dir), 0.0);
    let ambient = 0.4;
    let light = ambient + diff * 0.6;
    return vec4<f32>(tex.rgb * light, tex.a);
}
"#;

#[repr(C)]
#[derive(Clone, Copy, Pod, Zeroable)]
pub(crate) struct ViewProjUniform {
    pub view_proj: [[f32; 4]; 4],
}

#[repr(C)]
#[derive(Clone, Copy, Pod, Zeroable)]
pub(crate) struct ModelUniform {
    pub model: [[f32; 4]; 4],
    pub glow: f32,
    _pad: [f32; 3],
}

impl ModelUniform {
    pub fn new(model: Mat4, glow: bool) -> Self {
        Self {
            model: model.to_cols_array_2d(),
            glow: if glow { 1.0 } else { 0.0 },
            _pad: [0.0; 3],
        }
    }
}

/// Общий wgpu-пайплайн предметов (bbmodel-блоки, дропы): шейдер item,
/// uniform-буферы view/proj и model (dynamic offsets), сэмплер и привязки
/// текстур. Один экземпляр делится всеми рендерерами предметов.
pub(crate) struct ItemPipeline {
    pub device: Arc<wgpu::Device>,
    pub queue: Arc<wgpu::Queue>,
    pipeline: wgpu::RenderPipeline,
    /// Каркасный режим (аналог `glPolygonMode(GL_LINE)`); `None`, если
    /// драйвер не поддерживает `POLYGON_MODE_LINE`.
    line_pipeline: Option<wgpu::RenderPipeline>,
    view_proj_buf: wgpu::Buffer,
    view_proj_bind_group: wgpu::BindGroup,
    model_uniform_buf: wgpu::Buffer,
    model_bind_group: wgpu::BindGroup,
    pub sampler: wgpu::Sampler,
    texture_bind_layout: wgpu::BindGroupLayout,
    pub stride: usize,
}

impl ItemPipeline {
    pub fn new(
        device: &Arc<wgpu::Device>,
        queue: &Arc<wgpu::Queue>,
        format: wgpu::TextureFormat,
    ) -> Self {
        let shader = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("item shader"),
            source: wgpu::ShaderSource::Wgsl(ITEM_SHADER.into()),
        });

        let view_proj_layout = device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("item view_proj layout"),
            entries: &[wgpu::BindGroupLayoutEntry {
                binding: 0,
                visibility: wgpu::ShaderStages::VERTEX_FRAGMENT,
                ty: wgpu::BindingType::Buffer {
                    ty: wgpu::BufferBindingType::Uniform,
                    has_dynamic_offset: false,
                    min_binding_size: None,
                },
                count: None,
            }],
        });

        let model_layout = device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("item model layout"),
            entries: &[wgpu::BindGroupLayoutEntry {
                binding: 0,
                visibility: wgpu::ShaderStages::VERTEX_FRAGMENT,
                ty: wgpu::BindingType::Buffer {
                    ty: wgpu::BufferBindingType::Uniform,
                    has_dynamic_offset: true,
                    min_binding_size: wgpu::BufferSize::new(
                        std::mem::size_of::<ModelUniform>() as u64
                    ),
                },
                count: None,
            }],
        });

        let texture_bind_layout =
            device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
                label: Some("item texture layout"),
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

        let pipeline_layout = device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some("item pipeline layout"),
            bind_group_layouts: &[&view_proj_layout, &model_layout, &texture_bind_layout],
            push_constant_ranges: &[],
        });

        let make_pipeline = |polygon_mode: wgpu::PolygonMode| device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
            label: Some("item pipeline"),
            layout: Some(&pipeline_layout),
            vertex: wgpu::VertexState {
                module: &shader,
                entry_point: "vs_main",
                compilation_options: Default::default(),
                buffers: &[wgpu::VertexBufferLayout {
                    array_stride: BbVertexStride::STRIDE as u64,
                    step_mode: wgpu::VertexStepMode::Vertex,
                    attributes: &wgpu::vertex_attr_array![0 => Float32x3, 1 => Float32x3, 2 => Float32x2],
                }],
            },
            fragment: Some(wgpu::FragmentState {
                module: &shader,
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
                cull_mode: None,
                polygon_mode,
                ..Default::default()
            },
            depth_stencil: Some(wgpu::DepthStencilState {
                format: wgpu::TextureFormat::Depth32Float,
                depth_write_enabled: true,
                depth_compare: wgpu::CompareFunction::Less,
                stencil: wgpu::StencilState::default(),
                bias: wgpu::DepthBiasState::default(),
            }),
            multisample: wgpu::MultisampleState::default(),
            multiview: None,
        });

        let pipeline = make_pipeline(wgpu::PolygonMode::Fill);
        let line_pipeline = if device
            .features()
            .contains(wgpu::Features::POLYGON_MODE_LINE)
        {
            Some(make_pipeline(wgpu::PolygonMode::Line))
        } else {
            None
        };

        let view_proj_buf = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("item view_proj"),
            size: std::mem::size_of::<ViewProjUniform>() as u64,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        let view_proj_bind_group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("item view_proj bind group"),
            layout: &view_proj_layout,
            entries: &[wgpu::BindGroupEntry {
                binding: 0,
                resource: view_proj_buf.as_entire_binding(),
            }],
        });

        let stride = 256.max(
            device
                .limits()
                .min_uniform_buffer_offset_alignment as usize,
        );
        let model_uniform_buf = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("item model uniforms"),
            size: (stride * MAX_UNIFORM_DRAWS) as u64,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        let model_bind_group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("item model bind group"),
            layout: &model_layout,
            entries: &[wgpu::BindGroupEntry {
                binding: 0,
                resource: wgpu::BindingResource::Buffer(wgpu::BufferBinding {
                    buffer: &model_uniform_buf,
                    offset: 0,
                    size: wgpu::BufferSize::new(std::mem::size_of::<ModelUniform>() as u64),
                }),
            }],
        });

        let sampler = device.create_sampler(&wgpu::SamplerDescriptor {
            label: Some("item sampler"),
            mag_filter: wgpu::FilterMode::Nearest,
            min_filter: wgpu::FilterMode::Nearest,
            ..Default::default()
        });

        Self {
            device: Arc::clone(device),
            queue: Arc::clone(queue),
            pipeline,
            line_pipeline,
            view_proj_buf,
            view_proj_bind_group,
            model_uniform_buf,
            model_bind_group,
            sampler,
            texture_bind_layout,
            stride,
        }
    }

    /// Пишет view-projection матрицу на этот кадр.
    pub fn write_view_proj(&self, view_proj: Mat4) {
        self.queue.write_buffer(
            &self.view_proj_buf,
            0,
            bytemuck::bytes_of(&ViewProjUniform {
                view_proj: view_proj.to_cols_array_2d(),
            }),
        );
    }

    /// Батч-запись всех model-матриц кадра (шаг = `stride`, каждая
    /// привязывается через dynamic offset).
    pub fn write_models(&self, uniforms: &[ModelUniform]) -> usize {
        let count = uniforms.len().min(MAX_UNIFORM_DRAWS);
        if count == 0 {
            return 0;
        }
        let mut bytes = vec![0u8; count * self.stride];
        for (i, u) in uniforms[..count].iter().enumerate() {
            let slice = bytemuck::bytes_of(u);
            bytes[i * self.stride..i * self.stride + slice.len()].copy_from_slice(slice);
        }
        self.queue
            .write_buffer(&self.model_uniform_buf, 0, &bytes);
        count
    }

    pub fn make_texture_bind_group(&self, texture_view: &wgpu::TextureView) -> wgpu::BindGroup {
        self.device
            .create_bind_group(&wgpu::BindGroupDescriptor {
                label: Some("item texture bind group"),
                layout: &self.texture_bind_layout,
                entries: &[
                    wgpu::BindGroupEntry {
                        binding: 0,
                        resource: wgpu::BindingResource::TextureView(texture_view),
                    },
                    wgpu::BindGroupEntry {
                        binding: 1,
                        resource: wgpu::BindingResource::Sampler(&self.sampler),
                    },
                ],
            })
    }

    /// Привязывает пайплайн и view-proj группу в начале pass'а.
    /// `wireframe` — каркасный режим (`POLYGON_MODE_LINE`), если драйвер
    /// его поддерживает; иначе откат на обычный fill-пайплайн.
    pub fn bind_frame<'a>(&'a self, pass: &mut wgpu::RenderPass<'a>, wireframe: bool) {
        let pipeline = if wireframe {
            self.line_pipeline.as_ref().unwrap_or(&self.pipeline)
        } else {
            &self.pipeline
        };
        pass.set_pipeline(pipeline);
        pass.set_bind_group(0, &self.view_proj_bind_group, &[]);
    }

    /// Рисует один предмет: текстура + model-матрица (dynamic offset `i`).
    pub fn draw<'a>(
        &'a self,
        pass: &mut wgpu::RenderPass<'a>,
        texture_bind: &'a wgpu::BindGroup,
        vertex_buffer: &'a wgpu::Buffer,
        index_buffer: &'a wgpu::Buffer,
        index_count: u32,
        draw_index: usize,
    ) {
        pass.set_bind_group(2, texture_bind, &[]);
        pass.set_bind_group(
            1,
            &self.model_bind_group,
            &[(draw_index * self.stride) as u32],
        );
        pass.set_vertex_buffer(0, vertex_buffer.slice(..));
        pass.set_index_buffer(index_buffer.slice(..), wgpu::IndexFormat::Uint32);
        pass.draw_indexed(0..index_count, 0, 0..1);
    }
}

/// Зеркало `BbVertex::STRIDE` без циклического импорта в шейдерной константе.
struct BbVertexStride;
impl BbVertexStride {
    const STRIDE: u32 = 32;
}

struct GpuMesh {
    #[allow(dead_code)]
    vertex_buffer: wgpu::Buffer,
    #[allow(dead_code)]
    index_buffer: wgpu::Buffer,
    index_count: u32,
}

struct ModelInfo {
    center: Vec3,
    scale: f32,
}

#[derive(Clone, Copy)]
struct DrawItem {
    pos: Vec3,
    block: BlockId,
}

/// Рендер 3D bbmodel-блоков (например, CrystalLanternUp) по закэшированным
/// позициям (аналог `BlockModelRenderer` из C#). Позиции копятся через
/// [`on_block_changed`](Self::on_block_changed) и сканируются только при
/// рендере — без полного скана чанков каждый кадр.
pub struct BlockModelRenderer {
    item: ItemPipeline,

    model_cache: ModelCache,
    texture_registry: Arc<ModelTextureRegistry>,

    block_texture_names: HashMap<BlockId, String>,
    gpu_buffers: HashMap<BlockId, GpuMesh>,
    model_info: HashMap<BlockId, ModelInfo>,
    texture_bind_groups: HashMap<String, wgpu::BindGroup>,

    registered_blocks: HashSet<BlockId>,
    positions: RefCell<HashSet<Vector3Int>>,
    render_distance: Cell<f32>,

    // Кэшированные света фонарей: перестраиваются только при
    // установке/сломе фонаря или новом скане чанка, не каждый кадр.
    lantern_positions: RefCell<Vec<Vec3>>,
    lantern_set: RefCell<HashSet<Vector3Int>>,
    lights_version: Cell<i32>,

    world: RefCell<Option<Weak<VoxelWorld>>>,

    scratch: RefCell<Vec<DrawItem>>,
    uniform_scratch: RefCell<Vec<ModelUniform>>,
}

const LANTERN_LIGHT_RADIUS: f32 = 14.0;
const LANTERN_LIGHT_COLOR: Vec3 = Vec3::new(1.0, 0.85, 0.55);

impl BlockModelRenderer {
    pub fn new(
        device: &Arc<wgpu::Device>,
        queue: &Arc<wgpu::Queue>,
        format: wgpu::TextureFormat,
        texture_registry: Arc<ModelTextureRegistry>,
    ) -> Self {
        let item = ItemPipeline::new(device, queue, format);
        Self {
            item,
            model_cache: ModelCache::new(Box::new(BbModelLoader::new())),
            texture_registry,
            block_texture_names: HashMap::new(),
            gpu_buffers: HashMap::new(),
            model_info: HashMap::new(),
            texture_bind_groups: HashMap::new(),
            registered_blocks: HashSet::new(),
            positions: RefCell::new(HashSet::new()),
            render_distance: Cell::new(80.0),
            lantern_positions: RefCell::new(Vec::new()),
            lantern_set: RefCell::new(HashSet::new()),
            lights_version: Cell::new(0),
            world: RefCell::new(None),
            scratch: RefCell::new(Vec::new()),
            uniform_scratch: RefCell::new(Vec::new()),
        }
    }

    pub fn lights_version(&self) -> i32 {
        self.lights_version.get()
    }

    pub fn set_render_distance(&self, distance: f32) {
        self.render_distance.set(distance);
    }

    pub fn register_block_model(&mut self, block_id: BlockId, model_path: &str) {
        if self.gpu_buffers.contains_key(&block_id) {
            return;
        }

        let model = self.model_cache.get_or_load(model_path, -1);

        let mut mesh = BbMeshBuilder::new();
        mesh.build(&model);

        let mut min = Vec3::splat(f32::MAX);
        let mut max = Vec3::splat(f32::MIN);
        for v in mesh.vertices() {
            min = min.min(v.position);
            max = max.max(v.position);
        }
        let center = (min + max) * 0.5;

        let mut texture_name = model.name.clone();
        if model.has_external_texture {
            if let Some(file_path) = &model.texture_file_path {
                if !file_path.is_empty() {
                    texture_name = file_path.clone();
                    self.texture_registry.register_texture(
                        &texture_name,
                        file_path,
                        model.texture_width.max(0) as u32,
                        model.texture_height.max(0) as u32,
                    );
                }
            }
        } else if let Some(data) = &model.texture_data {
            if !data.is_empty() {
                self.texture_registry.register_texture_data(
                    &texture_name,
                    data.clone(),
                    model.texture_width.max(0) as u32,
                    model.texture_height.max(0) as u32,
                );
            }
        }

        self.block_texture_names.insert(block_id, texture_name.clone());
        self.model_info.insert(
            block_id,
            ModelInfo {
                center,
                scale: 1.0,
            },
        );
        self.registered_blocks.insert(block_id);

        self.upload_mesh(block_id, &mesh);
        self.ensure_texture_bind_group(&texture_name);
        mesh.dispose();
    }

    fn ensure_texture_bind_group(&mut self, texture_name: &str) {
        if self.texture_bind_groups.contains_key(texture_name) {
            return;
        }
        let texture = self
            .texture_registry
            .get_or_load_texture(&self.item.device, &self.item.queue, texture_name);
        let bind_group = self.item.make_texture_bind_group(&texture);
        self.texture_bind_groups
            .insert(texture_name.to_string(), bind_group);
    }

    pub fn on_block_changed(&self, x: i32, y: i32, z: i32, block: BlockId) {
        let pos = Vector3Int::new(x, y, z);
        if self.registered_blocks.contains(&block) {
            self.positions.borrow_mut().insert(pos);
        } else {
            self.positions.borrow_mut().remove(&pos);
        }

        if block == BlockId::Lantern {
            if self.lantern_set.borrow_mut().insert(pos) {
                self.lantern_positions
                    .borrow_mut()
                    .push(Vec3::new(x as f32 + 0.5, y as f32 + 0.6, z as f32 + 0.5));
                self.lights_version.set(self.lights_version.get() + 1);
            }
        } else if self.lantern_set.borrow_mut().remove(&pos) {
            self.lights_version.set(self.lights_version.get() + 1);
            let mut lanterns = self.lantern_positions.borrow_mut();
            for i in 0..lanterns.len() {
                let p = lanterns[i];
                if (p.x - 0.5) as i32 == x
                    && (p.y - 0.6) as i32 == y
                    && (p.z - 0.5) as i32 == z
                {
                    let last = lanterns.len() - 1;
                    lanterns[i] = lanterns[last];
                    lanterns.pop();
                    break;
                }
            }
        }
    }

    pub fn scan_chunk(&self, chunk: &Chunk) {
        // Быстрый скан: таблица зарегистрированных id (8-битный id в вокселе)
        // вместо HashSet-поиска на каждый из 32768 вокселей.
        let mut is_registered = [false; 256];
        for block in &self.registered_blocks {
            is_registered[*block as u16 as usize & 0xFF] = true;
        }
        let origin = chunk.world_origin;
        let origin = Vector3Int::new(origin.x as i32, origin.y as i32, origin.z as i32);
        let data = chunk.get_voxel_data();
        let size = Chunk::SIZE as usize;
        let mut positions = self.positions.borrow_mut();
        let mut lantern_set = self.lantern_set.borrow_mut();
        let mut lantern_positions = self.lantern_positions.borrow_mut();
        let mut lights_version = self.lights_version.get();
        let mut idx = 0usize;
        for z in 0..size {
            for y in 0..size {
                for x in 0..size {
                    let id = (data[idx] & 0xFF) as usize;
                    idx += 1;
                    if !is_registered[id] {
                        continue;
                    }
                    let block_id = BlockId::from_u16(id as u16).unwrap_or(BlockId::Air);
                    let pos = Vector3Int::new(
                        origin.x + x as i32,
                        origin.y + y as i32,
                        origin.z + z as i32,
                    );
                    positions.insert(pos);
                    if block_id == BlockId::Lantern && lantern_set.insert(pos) {
                        lantern_positions.push(Vec3::new(
                            pos.x as f32 + 0.5,
                            pos.y as f32 + 0.6,
                            pos.z as f32 + 0.5,
                        ));
                        lights_version += 1;
                    }
                }
            }
        }
        self.lights_version.set(lights_version);
    }

    pub fn render<'a>(
        &'a self,
        pass: &mut wgpu::RenderPass<'a>,
        view_proj: Mat4,
        camera_pos: Vec3,
    ) {
        if self.positions.borrow().is_empty() {
            return;
        }

        self.item.write_view_proj(view_proj);

        let dist_sq = self.render_distance.get() * self.render_distance.get();

        let world = self.world.borrow().as_ref().and_then(|w| w.upgrade());
        {
            let mut scratch = self.scratch.borrow_mut();
            scratch.clear();
            for &pos in self.positions.borrow().iter() {
                let block_world_pos =
                    Vec3::new(pos.x as f32 + 0.5, pos.y as f32 + 0.5, pos.z as f32 + 0.5);
                if block_world_pos.distance_squared(camera_pos) > dist_sq {
                    continue;
                }
                let block = match &world {
                    Some(w) => w.get_block(pos.x, pos.y, pos.z),
                    None => BlockId::Air,
                };
                if !self.gpu_buffers.contains_key(&block) {
                    continue;
                }
                scratch.push(DrawItem {
                    pos: block_world_pos,
                    block,
                });
                if scratch.len() >= MAX_UNIFORM_DRAWS {
                    break;
                }
            }
            if scratch.is_empty() {
                return;
            }

            let mut uniform_scratch = self.uniform_scratch.borrow_mut();
            uniform_scratch.clear();
            for item in scratch.iter() {
                let info = &self.model_info[&item.block];
                let center = Mat4::from_translation(-info.center);
                let scale = Mat4::from_scale(Vec3::splat(info.scale));
                let lift = Mat4::from_translation(item.pos);
                // C#: center * scale * lift (row-vector) → обратный glam-порядок.
                let model = lift * scale * center;
                uniform_scratch.push(ModelUniform::new(
                    model,
                    item.block == BlockId::Lantern,
                ));
            }
            self.item.write_models(&uniform_scratch);
        }
        let count = self.scratch.borrow().len().min(MAX_UNIFORM_DRAWS);

        let this: &'a Self = self;
        this.item.bind_frame(pass, false);
        let scratch = this.scratch.borrow();
        for (i, item) in scratch.iter().take(count).enumerate() {
            let Some(buffers) = this.gpu_buffers.get(&item.block) else {
                continue;
            };
            let Some(texture_name) = this.block_texture_names.get(&item.block) else {
                continue;
            };
            let Some(texture_bind) = this.texture_bind_groups.get(texture_name) else {
                continue;
            };

            this.item.draw(
                pass,
                texture_bind,
                &buffers.vertex_buffer,
                &buffers.index_buffer,
                buffers.index_count,
                i,
            );
        }
    }

    /// Копирует до `positions.len()` ближайших закэшированных светов фонарей
    /// в выходные срезы. Без аллокаций: выбор — инкрементальная частичная
    /// сортировка выбором по квадратам расстояний.
    pub fn get_lantern_lights(
        &self,
        around: Vec3,
        max_distance: f32,
        positions: &mut [Vec3],
        radii: &mut [f32],
        colors: &mut [Vec3],
    ) -> usize {
        let max_out = positions.len().min(radii.len()).min(colors.len());
        let lantern_positions = self.lantern_positions.borrow();
        let lantern_count = lantern_positions.len();
        if max_out == 0 || lantern_count == 0 {
            return 0;
        }

        let max_dist_sq = max_distance * max_distance;
        let mut best_dist_sq = vec![0f32; max_out];
        let mut out_count = 0usize;
        let mut worst_dist_sq = f32::MAX;
        let mut worst_idx = 0usize;

        for i in 0..lantern_count {
            let center = lantern_positions[i];
            let dx = center.x - around.x;
            let dy = center.y - around.y;
            let dz = center.z - around.z;
            let d_sq = dx * dx + dy * dy + dz * dz;
            if d_sq > max_dist_sq || d_sq >= worst_dist_sq {
                continue;
            }

            if out_count < max_out {
                best_dist_sq[out_count] = d_sq;
                positions[out_count] = center;
                if d_sq > worst_dist_sq || out_count == 0 {
                    worst_dist_sq = d_sq;
                    worst_idx = out_count;
                }
                out_count += 1;
                if out_count == max_out {
                    // Буфер заполнен: дальше отслеживаем самый дальний.
                    worst_dist_sq = best_dist_sq[0];
                    worst_idx = 0;
                    for j in 1..out_count {
                        if best_dist_sq[j] > worst_dist_sq {
                            worst_dist_sq = best_dist_sq[j];
                            worst_idx = j;
                        }
                    }
                }
            } else {
                // Заменяем самый дальний выбранный свет более близким.
                best_dist_sq[worst_idx] = d_sq;
                positions[worst_idx] = center;
                worst_dist_sq = best_dist_sq[0];
                worst_idx = 0;
                for j in 1..out_count {
                    if best_dist_sq[j] > worst_dist_sq {
                        worst_dist_sq = best_dist_sq[j];
                        worst_idx = j;
                    }
                }
            }
        }

        for i in 0..out_count {
            radii[i] = LANTERN_LIGHT_RADIUS;
            colors[i] = LANTERN_LIGHT_COLOR;
        }
        out_count
    }

    pub fn set_world(&self, world: Weak<VoxelWorld>) {
        self.positions.borrow_mut().clear();
        self.lantern_positions.borrow_mut().clear();
        self.lantern_set.borrow_mut().clear();
        if let Some(w) = world.upgrade() {
            let chunks = w.rent_loaded_chunks();
            for chunk in &chunks {
                self.scan_chunk(chunk);
            }
        }
        *self.world.borrow_mut() = Some(world);
    }

    fn upload_mesh(&mut self, block_id: BlockId, mesh: &BbMeshBuilder) {
        if mesh.vertex_count() == 0 {
            return;
        }

        let vertex_buffer = self
            .item
            .device
            .create_buffer_init(&wgpu::util::BufferInitDescriptor {
                label: Some("item vertex buffer"),
                contents: bytemuck::cast_slice(mesh.vertices()),
                usage: wgpu::BufferUsages::VERTEX,
            });
        let index_buffer = self
            .item
            .device
            .create_buffer_init(&wgpu::util::BufferInitDescriptor {
                label: Some("item index buffer"),
                contents: bytemuck::cast_slice(mesh.indices()),
                usage: wgpu::BufferUsages::INDEX,
            });

        self.gpu_buffers.insert(
            block_id,
            GpuMesh {
                vertex_buffer,
                index_buffer,
                index_count: mesh.index_count() as u32,
            },
        );
    }

    pub fn dispose(&mut self) {
        self.gpu_buffers.clear();
        self.texture_bind_groups.clear();
    }
}
