use bytemuck::{Pod, Zeroable};
use glam::{Mat4, Vec3};

#[repr(C)]
#[derive(Clone, Copy, Pod, Zeroable)]
struct HighlightUniform {
    view: [[f32; 4]; 4],
    projection: [[f32; 4]; 4],
    block_pos: [f32; 3],
    _pad: f32,
}

/// Шейдер подсветки блока (аналог `HighlightShader : ShaderProgram` из
/// C#, `Shaders/highlight.vert`/`highlight.frag`): позиции рёбер
/// смещаются к центру блока `uBlockPos` и проецируются view*projection.
pub struct HighlightShader {
    module: wgpu::ShaderModule,
    bind_group_layout: wgpu::BindGroupLayout,
    uniform_buf: wgpu::Buffer,
    bind_group: wgpu::BindGroup,
}

impl HighlightShader {
    pub const WGSL: &'static str = r#"
struct HighlightUniform {
    view: mat4x4<f32>,
    projection: mat4x4<f32>,
    block_pos: vec3<f32>,
};
@group(0) @binding(0) var<uniform> u: HighlightUniform;

struct VsIn {
    @location(0) pos: vec3<f32>,
};

@vertex
fn vs_main(in: VsIn) -> @builtin(position) vec4<f32> {
    let world = in.pos + u.block_pos;
    return u.projection * u.view * vec4<f32>(world, 1.0);
}

@fragment
fn fs_main() -> @location(0) vec4<f32> {
    // Цвет контура — стабильно тёмный (в C# задавался в highlight.frag).
    return vec4<f32>(0.0, 0.0, 0.0, 0.6);
}
"#;

    pub fn new(device: &wgpu::Device) -> Self {
        let module = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("highlight shader"),
            source: wgpu::ShaderSource::Wgsl(Self::WGSL.into()),
        });

        let bind_group_layout =
            device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
                label: Some("highlight uniform layout"),
                entries: &[wgpu::BindGroupLayoutEntry {
                    binding: 0,
                    visibility: wgpu::ShaderStages::VERTEX_FRAGMENT,
                    ty: wgpu::BindingType::Buffer {
                        ty: wgpu::BufferBindingType::Uniform,
                        has_dynamic_offset: false,
                        min_binding_size: wgpu::BufferSize::new(
                            std::mem::size_of::<HighlightUniform>() as u64
                        ),
                    },
                    count: None,
                }],
            });

        let uniform_buf = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("highlight uniform"),
            size: std::mem::size_of::<HighlightUniform>() as u64,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        let bind_group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("highlight bind group"),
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

    /// Записывает view, projection и позицию блока одним uniform-батчем
    /// (C# отдельными `UniformMatrix4`/`Uniform3` — в wgpu буфер один).
    pub fn write_uniform(
        &self,
        queue: &wgpu::Queue,
        view: Mat4,
        projection: Mat4,
        block_pos: Vec3,
    ) {
        queue.write_buffer(
            &self.uniform_buf,
            0,
            bytemuck::bytes_of(&HighlightUniform {
                view: view.to_cols_array_2d(),
                projection: projection.to_cols_array_2d(),
                block_pos: block_pos.to_array(),
                _pad: 0.0,
            }),
        );
    }
}
