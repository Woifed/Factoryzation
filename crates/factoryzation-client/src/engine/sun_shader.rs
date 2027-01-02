use bytemuck::{Pod, Zeroable};
use glam::{Mat4, Vec3};

#[repr(C)]
#[derive(Clone, Copy, Pod, Zeroable)]
struct SunUniform {
    view: [[f32; 4]; 4],
    projection: [[f32; 4]; 4],
    sun_dir: [f32; 3],
    day_factor: f32,
    sky_color: [f32; 3],
    _pad0: f32,
    sunset_color: [f32; 3],
    _pad1: f32,
    zenith_color: [f32; 3],
    _pad2: f32,
}

/// Шейдер солнца (аналог `SunShader : ShaderProgram` из C#,
/// `Shaders/sun.vert`/`sun.frag`): направление солнца, цвета неба/
/// заката/зенита и фактор дня.
pub struct SunShader {
    module: wgpu::ShaderModule,
    bind_group_layout: wgpu::BindGroupLayout,
    uniform_buf: wgpu::Buffer,
    bind_group: wgpu::BindGroup,
}

impl SunShader {
    pub const WGSL: &'static str = r#"
struct SunUniform {
    view: mat4x4<f32>,
    projection: mat4x4<f32>,
    sun_dir: vec3<f32>,
    day_factor: f32,
    sky_color: vec3<f32>,
    _pad0: f32,
    sunset_color: vec3<f32>,
    _pad1: f32,
    zenith_color: vec3<f32>,
    _pad2: f32,
};
@group(0) @binding(0) var<uniform> u: SunUniform;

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
    // Reversed-Z: «почему-то на бесконечности» = NDC z=-1 (дальняя
    // плоскость). Пайплайн солнца: Compare::Always, depth не пишется,
    // так что значение только для корректности, не для теста.
    out.clip = vec4<f32>(in.pos, -0.9999, 1.0);
    return out;
}

fn smoothstep_e(e0: f32, e1: f32, x: f32) -> f32 {
    let t = clamp((x - e0) / (e1 - e0), 0.0, 1.0);
    return t * t * (3.0 - 2.0 * t);
}

@fragment
fn fs_main(in: VsOut) -> @location(0) vec4<f32> {
    let ndc = in.uv * 2.0 - 1.0;
    let ray_dir = normalize(vec3<f32>(
        ndc.x / u.projection[0].x,
        ndc.y / u.projection[1].y,
        -1.0,
    ));

    let sun_dir_view = normalize((u.view * vec4<f32>(u.sun_dir, 0.0)).xyz);
    let cos_angle = dot(ray_dir, sun_dir_view);

    let sun_dist = 1.0 - max(cos_angle, 0.0);
    let gradient_strength = smoothstep_e(0.4, -0.05, u.sun_dir.y);
    let gradient_factor = smoothstep_e(0.0, 1.0, sun_dist) * gradient_strength;

    var sky_color = mix(u.sky_color, u.sunset_color, min(gradient_factor * 2.0, 1.0));
    sky_color = mix(sky_color, u.zenith_color, max(gradient_factor * 2.0 - 1.0, 0.0));

    let sun_visibility = smoothstep_e(-0.1, 0.15, u.sun_dir.y);
    let sun_disk = smoothstep_e(0.9996, 0.9998, cos_angle) * sun_visibility;
    let inner_glow = pow(max(0.0, cos_angle), 1024.0) * 1.5 * sun_visibility;
    let outer_angle = max(0.0, cos_angle);
    var outer_glow = exp(-pow(1.0 - outer_angle, 2.0) * 48.0) * 0.10 * sun_visibility;
    let dawn_fade = smoothstep_e(-0.05, 0.12, u.sun_dir.y);
    outer_glow = outer_glow * dawn_fade;

    let sun_core = vec3<f32>(1.0, 0.98, 0.92);
    let sun_halo = vec3<f32>(1.0, 0.9, 0.7);

    var color = sky_color;
    color = color + sun_halo * outer_glow;
    color = color + sun_core * inner_glow;
    color = mix(color, sun_core, sun_disk);

    let moon_color = vec3<f32>(0.6, 0.65, 0.75);
    let moon_glow = pow(max(0.0, cos_angle), 64.0) * 0.08 * (1.0 - sun_visibility);
    color = color + moon_color * moon_glow;

    return vec4<f32>(color, 1.0);
}
"#;

    pub fn new(device: &wgpu::Device) -> Self {
        let module = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("sun shader"),
            source: wgpu::ShaderSource::Wgsl(Self::WGSL.into()),
        });

        let bind_group_layout =
            device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
                label: Some("sun uniform layout"),
                entries: &[wgpu::BindGroupLayoutEntry {
                    binding: 0,
                    visibility: wgpu::ShaderStages::VERTEX_FRAGMENT,
                    ty: wgpu::BindingType::Buffer {
                        ty: wgpu::BufferBindingType::Uniform,
                        has_dynamic_offset: false,
                        min_binding_size: wgpu::BufferSize::new(
                            std::mem::size_of::<SunUniform>() as u64
                        ),
                    },
                    count: None,
                }],
            });

        let uniform_buf = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("sun uniform"),
            size: std::mem::size_of::<SunUniform>() as u64,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        let bind_group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("sun bind group"),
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

    /// C#: SetView/SetProjection/SetSunDir/SetSkyColor/SetSunsetColor/
    /// SetZenithColor/SetDayFactor — одной записью.
    pub fn write_params(
        &self,
        queue: &wgpu::Queue,
        view: Mat4,
        projection: Mat4,
        sun_dir: Vec3,
        day_factor: f32,
        sky_color: Vec3,
        sunset_color: Vec3,
        zenith_color: Vec3,
    ) {
        queue.write_buffer(
            &self.uniform_buf,
            0,
            bytemuck::bytes_of(&SunUniform {
                view: view.to_cols_array_2d(),
                projection: projection.to_cols_array_2d(),
                sun_dir: sun_dir.to_array(),
                day_factor,
                sky_color: sky_color.to_array(),
                _pad0: 0.0,
                sunset_color: sunset_color.to_array(),
                _pad1: 0.0,
                zenith_color: zenith_color.to_array(),
                _pad2: 0.0,
            }),
        );
    }
}
