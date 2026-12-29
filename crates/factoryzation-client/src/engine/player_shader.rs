use bytemuck::{Pod, Zeroable};
use glam::{Mat4, Vec3};

#[repr(C)]
#[derive(Clone, Copy, Pod, Zeroable)]
struct PlayerUniform {
    view: [[f32; 4]; 4],
    projection: [[f32; 4]; 4],
    offset: [f32; 3],
    _pad0: f32,
    scale: [f32; 3],
    _pad1: f32,
    color: [f32; 3],
    _pad2: f32,
}

/// Шейдер хитбоксов/моделей игроков (аналог `PlayerShader : ShaderProgram`
/// из C#, `Shaders/player.vert`/`player.frag`): view/projection + сдвиг,
/// масштаб и цвет игрока.
pub struct PlayerShader {
    module: wgpu::ShaderModule,
    bind_group_layout: wgpu::BindGroupLayout,
    uniform_buf: wgpu::Buffer,
    bind_group: wgpu::BindGroup,
}

impl PlayerShader {
    pub const WGSL: &'static str = r#"
struct PlayerUniform {
    view: mat4x4<f32>,
    projection: mat4x4<f32>,
    offset: vec3<f32>,
    scale: vec3<f32>,
    color: vec3<f32>,
};
@group(0) @binding(0) var<uniform> u: PlayerUniform;

struct VsIn {
    @location(0) position: vec3<f32>,
};

@vertex
fn vs_main(in: VsIn) -> @builtin(position) vec4<f32> {
    let world = in.position * u.scale + u.offset;
    return u.projection * u.view * vec4<f32>(world, 1.0);
}

@fragment
fn fs_main() -> @location(0) vec4<f32> {
    return vec4<f32>(u.color, 1.0);
}
"#;

    pub fn new(device: &wgpu::Device) -> Self {
        let module = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("player shader"),
            source: wgpu::ShaderSource::Wgsl(Self::WGSL.into()),
        });

        let bind_group_layout =
            device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
                label: Some("player uniform layout"),
                entries: &[wgpu::BindGroupLayoutEntry {
                    binding: 0,
                    visibility: wgpu::ShaderStages::VERTEX_FRAGMENT,
                    ty: wgpu::BindingType::Buffer {
                        ty: wgpu::BufferBindingType::Uniform,
                        has_dynamic_offset: false,
                        min_binding_size: wgpu::BufferSize::new(
                            std::mem::size_of::<PlayerUniform>() as u64
                        ),
                    },
                    count: None,
                }],
            });

        let uniform_buf = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("player uniform"),
            size: std::mem::size_of::<PlayerUniform>() as u64,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        let bind_group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("player bind group"),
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

    /// C#: `SetView`/`SetProjection`/`SetOffset`/`SetScale`/`SetColor` —
    /// отдельными `Uniform*`; здесь одной записью (offset/scale/color
    /// пишутся одним батчем).
    pub fn write_params(
        &self,
        queue: &wgpu::Queue,
        view: Mat4,
        projection: Mat4,
        offset: Vec3,
        scale: Vec3,
        color: Vec3,
    ) {
        queue.write_buffer(
            &self.uniform_buf,
            0,
            bytemuck::bytes_of(&PlayerUniform {
                view: view.to_cols_array_2d(),
                projection: projection.to_cols_array_2d(),
                offset: offset.to_array(),
                _pad0: 0.0,
                scale: scale.to_array(),
                _pad1: 0.0,
                color: color.to_array(),
                _pad2: 0.0,
            }),
        );
    }
}
