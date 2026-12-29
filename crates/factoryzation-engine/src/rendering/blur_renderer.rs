use wgpu::{
    BindGroupDescriptor, BindGroupEntry, BindGroupLayout, BindGroupLayoutDescriptor,
    BindGroupLayoutEntry, BindingResource, BindingType, ColorTargetState, ColorWrites,
    CommandEncoder, Device, FragmentState, LoadOp, MultisampleState, Operations, PipelineLayout,
    PipelineLayoutDescriptor, PolygonMode, RenderPipeline, RenderPipelineDescriptor, Sampler,
    SamplerBindingType, SamplerDescriptor, ShaderModule, ShaderStages, StoreOp, TextureFormat,
    TextureSampleType, TextureView, VertexState,
};

use super::blur_shader::{BlurShader, BlurUniforms};
use super::scene_fbo::SceneFbo;

/// Полноэкранный проход пост-обработки (аналог `BlurRenderer` из C#):
/// рисует один треугольник поверх кадра, сэмплируя цвет и глубину сцены.
///
/// Вместо `DrawArrays(Triangles, 0, 3)` c VAO — `render_pipeline` с
/// `vertex: VertexState` без буфера: вершина берётся из `@builtin(vertex_index)`.
pub struct BlurRenderer {
    shader: BlurShader,
    pipeline: RenderPipeline,
    bind_group_layout: BindGroupLayout,
    uniform_buffer: wgpu::Buffer,
    scene_sampler: Sampler,
    depth_sampler: Sampler,
}

#[derive(Clone, Copy, Debug)]
pub struct BlurParams {
    pub rain_blur: f32,
    pub near: f32,
    pub far: f32,
    pub time: f32,
    pub max_radius: f32,
}

impl Default for BlurParams {
    fn default() -> Self {
        Self {
            rain_blur: 0.0,
            near: 0.1,
            far: 1000.0,
            time: 0.0,
            max_radius: 14.0,
        }
    }
}

impl BlurRenderer {
    /// `shader_module` — модуль из `Shaders/blur.vert` + `Shaders/blur.frag`
    /// (в wgpu оба стадии живут в одном WGSL-модуле).
    pub fn new(device: &Device, target_format: TextureFormat, shader_module: &ShaderModule) -> Self {
        let bind_group_layout = device.create_bind_group_layout(&BindGroupLayoutDescriptor {
            label: Some("blur_bgl"),
            entries: &[
                BindGroupLayoutEntry {
                    binding: 0,
                    visibility: ShaderStages::FRAGMENT,
                    ty: BindingType::Buffer {
                        ty: wgpu::BufferBindingType::Uniform,
                        has_dynamic_offset: false,
                        min_binding_size: None,
                    },
                    count: None,
                },
                BindGroupLayoutEntry {
                    binding: 1,
                    visibility: ShaderStages::FRAGMENT,
                    ty: BindingType::Texture {
                        sample_type: TextureSampleType::Float { filterable: true },
                        view_dimension: wgpu::TextureViewDimension::D2,
                        multisampled: false,
                    },
                    count: None,
                },
                BindGroupLayoutEntry {
                    binding: 2,
                    visibility: ShaderStages::FRAGMENT,
                    ty: BindingType::Texture {
                        sample_type: TextureSampleType::Depth,
                        view_dimension: wgpu::TextureViewDimension::D2,
                        multisampled: false,
                    },
                    count: None,
                },
                BindGroupLayoutEntry {
                    binding: 3,
                    visibility: ShaderStages::FRAGMENT,
                    ty: BindingType::Sampler(SamplerBindingType::Filtering),
                    count: None,
                },
                BindGroupLayoutEntry {
                    binding: 4,
                    visibility: ShaderStages::FRAGMENT,
                    ty: BindingType::Sampler(SamplerBindingType::NonFiltering),
                    count: None,
                },
            ],
        });

        let pipeline_layout = device.create_pipeline_layout(&PipelineLayoutDescriptor {
            label: Some("blur_pl"),
            bind_group_layouts: &[&bind_group_layout],
            push_constant_ranges: &[],
        });

        let pipeline = device.create_render_pipeline(&RenderPipelineDescriptor {
            label: Some("blur_pipeline"),
            layout: Some(&pipeline_layout),
            vertex: VertexState {
                module: shader_module,
                entry_point: "vs_main",
                compilation_options: Default::default(),
                buffers: &[],
            },
            fragment: Some(FragmentState {
                module: shader_module,
                entry_point: "fs_main",
                compilation_options: Default::default(),
                targets: &[Some(ColorTargetState {
                    format: target_format,
                    blend: None,
                    write_mask: ColorWrites::ALL,
                })],
            }),
            primitive: wgpu::PrimitiveState {
                topology: wgpu::PrimitiveTopology::TriangleList,
                polygon_mode: PolygonMode::Fill,
                ..Default::default()
            },
            depth_stencil: None,
            multisample: MultisampleState::default(),
            multiview: None,
        });

        let uniform_buffer = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("blur_uniforms"),
            size: std::mem::size_of::<BlurUniforms>() as u64,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });

        // C#: текстура сцены — Linear + ClampToEdge, глубина — Nearest + ClampToEdge.
        let scene_sampler = device.create_sampler(&SamplerDescriptor {
            label: Some("blur_scene_sampler"),
            address_mode_u: wgpu::AddressMode::ClampToEdge,
            address_mode_v: wgpu::AddressMode::ClampToEdge,
            mag_filter: wgpu::FilterMode::Linear,
            min_filter: wgpu::FilterMode::Linear,
            ..Default::default()
        });
        let depth_sampler = device.create_sampler(&SamplerDescriptor {
            label: Some("blur_depth_sampler"),
            address_mode_u: wgpu::AddressMode::ClampToEdge,
            address_mode_v: wgpu::AddressMode::ClampToEdge,
            mag_filter: wgpu::FilterMode::Nearest,
            min_filter: wgpu::FilterMode::Nearest,
            ..Default::default()
        });

        Self {
            shader: BlurShader::new(),
            pipeline,
            bind_group_layout,
            uniform_buffer,
            scene_sampler,
            depth_sampler,
        }
    }

    pub fn shader(&self) -> &BlurShader {
        &self.shader
    }

    pub fn shader_mut(&mut self) -> &mut BlurShader {
        &mut self.shader
    }

    /// Аналог `Render(...)`: настраивает юниформы и рисует полноэкранный
    /// треугольник в `target_view` (обычно — backbuffer).
    ///
    /// Bind group пересоздаётся на каждый вызов: текстуры сцены меняются
    /// при ресайзе (`SceneFbo::initialize`).
    pub fn render(
        &mut self,
        device: &Device,
        queue: &wgpu::Queue,
        encoder: &mut CommandEncoder,
        target_view: &TextureView,
        scene_fbo: &SceneFbo,
        params: BlurParams,
    ) {
        let (width, height) = scene_fbo.size();

        self.shader.set_scene(0);
        self.shader.set_depth(1);
        self.shader.set_resolution(width as f32, height as f32);
        self.shader.set_blur(params.rain_blur);
        self.shader.set_near(params.near);
        self.shader.set_far(params.far);
        self.shader.set_max_radius(params.max_radius);
        self.shader.set_time(params.time);

        queue.write_buffer(&self.uniform_buffer, 0, self.shader.uniform_bytes());

        let bind_group = device.create_bind_group(&BindGroupDescriptor {
            label: Some("blur_bg"),
            layout: &self.bind_group_layout,
            entries: &[
                BindGroupEntry {
                    binding: 0,
                    resource: self.uniform_buffer.as_entire_binding(),
                },
                BindGroupEntry {
                    binding: 1,
                    resource: BindingResource::TextureView(scene_fbo.color_view()),
                },
                BindGroupEntry {
                    binding: 2,
                    resource: BindingResource::TextureView(scene_fbo.depth_view()),
                },
                BindGroupEntry {
                    binding: 3,
                    resource: BindingResource::Sampler(&self.scene_sampler),
                },
                BindGroupEntry {
                    binding: 4,
                    resource: BindingResource::Sampler(&self.depth_sampler),
                },
            ],
        });

        let mut pass = encoder.begin_render_pass(&wgpu::RenderPassDescriptor {
            label: Some("blur_pass"),
            color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                view: target_view,
                resolve_target: None,
                ops: Operations {
                    load: LoadOp::Load,
                    store: StoreOp::Store,
                },
            })],
            depth_stencil_attachment: None,
            timestamp_writes: None,
            occlusion_query_set: None,
        });
        pass.set_pipeline(&self.pipeline);
        pass.set_bind_group(0, &bind_group, &[]);
        pass.draw(0..3, 0..1);
    }
}
