use bytemuck::{Pod, Zeroable};
use glam::Mat4;

#[repr(C)]
#[derive(Clone, Copy, Pod, Zeroable)]
struct PreviewUniform {
    view: [[f32; 4]; 4],
    projection: [[f32; 4]; 4],
    model: [[f32; 4]; 4],
    alpha: f32,
    _pad: [f32; 3],
}

/// Шейдер полупрозрачного превью устанавливаемого мультиблока: та же
/// текстурная раскладка, что у world-шейдера (group1: атлас/модель/сэмплер),
/// но свой uniform с view/projection/model и постоянной прозрачностью.
pub struct BlockPreviewShader {
    module: wgpu::ShaderModule,
    bind_group_layout: wgpu::BindGroupLayout,
    uniform_buf: wgpu::Buffer,
    bind_group: wgpu::BindGroup,
}

impl BlockPreviewShader {
    pub const WGSL: &'static str = r#"
struct PreviewUniform {
    view: mat4x4<f32>,
    projection: mat4x4<f32>,
    model: mat4x4<f32>,
    alpha: f32,
};
@group(0) @binding(0) var<uniform> u: PreviewUniform;

@group(1) @binding(0) var u_atlas: texture_2d<f32>;
@group(1) @binding(1) var u_model_tex: texture_2d<f32>;
@group(1) @binding(2) var u_sampler: sampler;

struct VsIn {
    @location(0) position: vec3<f32>,
    @location(1) normal: vec3<f32>,
    @location(2) color: vec3<f32>,
    @location(3) ao: f32,
    @location(4) uv: vec2<f32>,
    @location(5) uv2: vec2<f32>,
};

struct VsOut {
    @builtin(position) clip: vec4<f32>,
    @location(0) frag_color: vec3<f32>,
    @location(1) frag_normal: vec3<f32>,
    @location(2) frag_uv: vec2<f32>,
};

@vertex
fn vs_main(in: VsIn) -> VsOut {
    var out: VsOut;
    let world_pos = u.model * vec4<f32>(in.position, 1.0);
    out.clip = u.projection * u.view * world_pos;
    out.frag_color = in.color;
    out.frag_normal = in.normal;
    out.frag_uv = in.uv;
    return out;
}

@fragment
fn fs_main(in: VsOut) -> @location(0) vec4<f32> {
    let tex = textureSampleLevel(u_atlas, u_sampler, in.frag_uv, 0.0);
    let normal = normalize(in.frag_normal);
    let light_dir = normalize(vec3<f32>(0.35, 1.0, 0.45));
    let shade = 0.65 + 0.35 * max(dot(normal, light_dir), 0.0);
    // Как в world-шейдере: атлас хранится в Rgba8Unorm, гамма применяется
    // вручную, чтобы оттенок совпадал с реальным блоком.
    let color = pow(tex.rgb * in.frag_color * shade, vec3<f32>(1.0 / 2.2));
    return vec4<f32>(color, tex.a * u.alpha);
}
"#;

    pub fn new(device: &wgpu::Device) -> Self {
        let module = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("block preview shader"),
            source: wgpu::ShaderSource::Wgsl(Self::WGSL.into()),
        });

        let bind_group_layout =
            device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
                label: Some("block preview uniform layout"),
                entries: &[wgpu::BindGroupLayoutEntry {
                    binding: 0,
                    visibility: wgpu::ShaderStages::VERTEX_FRAGMENT,
                    ty: wgpu::BindingType::Buffer {
                        ty: wgpu::BufferBindingType::Uniform,
                        has_dynamic_offset: false,
                        min_binding_size: wgpu::BufferSize::new(
                            std::mem::size_of::<PreviewUniform>() as u64,
                        ),
                    },
                    count: None,
                }],
            });

        let uniform_buf = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("block preview uniform"),
            size: std::mem::size_of::<PreviewUniform>() as u64,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        let bind_group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("block preview bind group"),
            layout: &bind_group_layout,
            entries: &[wgpu::BindGroupEntry {
                binding: 0,
                resource: uniform_buf.as_entire_binding(),
            }],
        });

        Self {
            module,
            bind_group_layout,
            uniform_buf,
            bind_group,
        }
    }

    pub fn module(&self) -> &wgpu::ShaderModule {
        &self.module
    }

    pub fn bind_group_layout(&self) -> &wgpu::BindGroupLayout {
        &self.bind_group_layout
    }

    pub fn bind_group(&self) -> &wgpu::BindGroup {
        &self.bind_group
    }

    pub fn write_uniform(
        &self,
        queue: &wgpu::Queue,
        view: Mat4,
        projection: Mat4,
        model: Mat4,
        alpha: f32,
    ) {
        queue.write_buffer(
            &self.uniform_buf,
            0,
            bytemuck::bytes_of(&PreviewUniform {
                view: view.to_cols_array_2d(),
                projection: projection.to_cols_array_2d(),
                model: model.to_cols_array_2d(),
                alpha,
                _pad: [0.0; 3],
            }),
        );
    }
}
