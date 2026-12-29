use bytemuck::{Pod, Zeroable};

#[repr(C)]
#[derive(Clone, Copy, Pod, Zeroable)]
struct AfterimageUniform {
    intensity: f32,
    aspect: f32,
    _pad: [f32; 2],
}

/// Шейдер afterimage-эффекта (аналог `AfterimageShader : ShaderProgram` из
/// C#, `Shaders/afterimage.vert`/`afterimage.frag`): полноэкранный квад с
/// uniform'ами интенсивности и соотношения сторон.
pub struct AfterimageShader {
    module: wgpu::ShaderModule,
    bind_group_layout: wgpu::BindGroupLayout,
    uniform_buf: wgpu::Buffer,
    bind_group: wgpu::BindGroup,
}

impl AfterimageShader {
    pub const WGSL: &'static str = r#"
struct AfterimageUniform {
    intensity: f32,
    aspect: f32,
    _pad0: f32,
    _pad1: f32,
};
@group(0) @binding(0) var<uniform> u: AfterimageUniform;

struct VsIn {
    @location(0) pos: vec2<f32>,
};

struct VsOut {
    @builtin(position) clip: vec4<f32>,
    @location(0) uv: vec2<f32>,
};

@vertex
fn vs_main(in: VsIn) -> VsOut {
    var out: VsOut;
    out.uv = in.pos * 0.5 + 0.5;
    out.clip = vec4<f32>(in.pos, 0.9999, 1.0);
    return out;
}

@fragment
fn fs_main(in: VsOut) -> @location(0) vec4<f32> {
    var center = in.uv - vec2<f32>(0.5);
    center.x = center.x * u.aspect;
    let dist = length(center);

    let spread = mix(12.0, 0.6, u.intensity);
    let glow = exp(-dist * spread) * 0.5;
    let core = exp(-dist * 15.0) * 1.0;

    let alpha = (glow + core) * u.intensity * 1.0;
    let color = vec3<f32>(0.6, 0.6, 0.6);

    return vec4<f32>(color * alpha, alpha);
}
"#;

    pub fn new(device: &wgpu::Device) -> Self {
        let module = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("afterimage shader"),
            source: wgpu::ShaderSource::Wgsl(Self::WGSL.into()),
        });

        let bind_group_layout =
            device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
                label: Some("afterimage uniform layout"),
                entries: &[wgpu::BindGroupLayoutEntry {
                    binding: 0,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Buffer {
                        ty: wgpu::BufferBindingType::Uniform,
                        has_dynamic_offset: false,
                        min_binding_size: wgpu::BufferSize::new(
                            std::mem::size_of::<AfterimageUniform>() as u64
                        ),
                    },
                    count: None,
                }],
            });

        let uniform_buf = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("afterimage uniform"),
            size: std::mem::size_of::<AfterimageUniform>() as u64,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        let bind_group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("afterimage bind group"),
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

    /// Оба uniform'а одной записью (C# два отдельных `Uniform1`:
    /// `SetIntensity`/`SetAspect`).
    pub fn write_params(&self, queue: &wgpu::Queue, intensity: f32, aspect: f32) {
        queue.write_buffer(
            &self.uniform_buf,
            0,
            bytemuck::bytes_of(&AfterimageUniform {
                intensity,
                aspect,
                _pad: [0.0; 2],
            }),
        );
    }
}
