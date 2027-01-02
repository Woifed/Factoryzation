use std::sync::Arc;

use bytemuck::{Pod, Zeroable};
use glam::{Mat4, Vec2, Vec3};
use wgpu::util::DeviceExt;

use factoryzation_common::world::BlockRegistry;
use factoryzation_game::world::VoxelWorld;

const PARTICLE_COUNT: usize = 20000;
const BOX_SIZE: f32 = 90.0;
const STREAK: f32 = 0.9;
/// 1 колонка на мировой блок (BOX_SIZE единиц).
const VOXEL_RES: usize = 90;
/// Колонка без твёрдого блока в боксе.
const SENTINEL: f32 = -1e9;

#[repr(C)]
#[derive(Clone, Copy, Pod, Zeroable)]
struct RainUniform {
    view: [[f32; 4]; 4],
    projection: [[f32; 4]; 4],
    cam_center: [f32; 3],
    box_size: f32,
    box_min: [f32; 3],
    fall: f32,
    streak: f32,
    speed: f32,
    wind: [f32; 2],
    wind_offset: [f32; 2],
    density: f32,
    /// Выравнивание vec3 color до 16 (WGSL uniform layout).
    _pad0: f32,
    color: [f32; 3],
    alpha: f32,
    atmosphere_distance: f32,
    /// Хвост до кратности 16 (WGSL struct size = 224).
    _pad1: [f32; 3],
}

/// Вершина капли: seed(3) + параметр вдоль линии (1), stride 16.
#[repr(C)]
#[derive(Clone, Copy, Default, Pod, Zeroable)]
struct RainVertex {
    seed: [f32; 3],
    t: f32,
}

/// Детерминированный генератор позиций в [0, 1).
struct Rng(u64);

impl Rng {
    fn new(seed: u64) -> Self {
        Self(seed.max(1))
    }

    fn next_f32(&mut self) -> f32 {
        // xorshift64*
        let mut x = self.0;
        x ^= x >> 12;
        x ^= x << 25;
        x ^= x >> 27;
        self.0 = x;
        let bits = (x.wrapping_mul(0x2545F4914F6CDD1D) >> 40) as u32;
        bits as f32 / (1u32 << 24) as f32
    }
}

/// Рендер дождя (аналог `RainRenderer` из C#): 20000 линейных капель в
/// боксе вокруг камеры + 2D heightmap-окклюзия (дождь падает на верхушку
/// твёрдого блока колонки, обрезается под кронами/крышами и не виден
/// под землёй).
pub struct RainRenderer {
    device: Arc<wgpu::Device>,
    queue: Arc<wgpu::Queue>,

    pipeline: wgpu::RenderPipeline,
    uniform_buf: wgpu::Buffer,
    uniform_bind_group: wgpu::BindGroup,
    texture_layout: wgpu::BindGroupLayout,
    vertex_buf: wgpu::Buffer,
    vertex_count: u32,

    height_tex: wgpu::Texture,
    height_view: wgpu::TextureView,
    sampler: wgpu::Sampler,
    height_bind_group: wgpu::BindGroup,
    column_top: Vec<f32>,
    box_min: Vec3,
    anchor_x: i32,
    anchor_y: i32,
    anchor_z: i32,
    volume_init: bool,

    fall: f32,
    wind_offset: Vec2,
}

impl RainRenderer {
    pub fn new(
        device: &Arc<wgpu::Device>,
        queue: &Arc<wgpu::Queue>,
        format: wgpu::TextureFormat,
    ) -> Self {
        // Высотная карта: R32f, Nearest, ClampToEdge.
        let height_tex = device.create_texture(&wgpu::TextureDescriptor {
            label: Some("rain heightmap"),
            size: wgpu::Extent3d {
                width: VOXEL_RES as u32,
                height: VOXEL_RES as u32,
                depth_or_array_layers: 1,
            },
            mip_level_count: 1,
            sample_count: 1,
            dimension: wgpu::TextureDimension::D2,
            format: wgpu::TextureFormat::R32Float,
            usage: wgpu::TextureUsages::TEXTURE_BINDING | wgpu::TextureUsages::COPY_DST,
            view_formats: &[],
        });
        let height_view = height_tex.create_view(&Default::default());
        let sampler = device.create_sampler(&wgpu::SamplerDescriptor {
            label: Some("rain heightmap sampler"),
            address_mode_u: wgpu::AddressMode::ClampToEdge,
            address_mode_v: wgpu::AddressMode::ClampToEdge,
            mag_filter: wgpu::FilterMode::Nearest,
            min_filter: wgpu::FilterMode::Nearest,
            ..Default::default()
        });
        let column_top = vec![SENTINEL; VOXEL_RES * VOXEL_RES];

        // Частицы: по 2 вершины на каплю (seed + t = 0/1), детерминированный
        // seed одинаков у пары — линия строится в вершинном шейдере.
        let mut rng = Rng::new(1337);
        let mut data = vec![RainVertex::default(); PARTICLE_COUNT * 2];
        for i in 0..PARTICLE_COUNT {
            let sx = rng.next_f32();
            let sy = rng.next_f32();
            let sz = rng.next_f32();
            data[i * 2] = RainVertex {
                seed: [sx, sy, sz],
                t: 0.0,
            };
            data[i * 2 + 1] = RainVertex {
                seed: [sx, sy, sz],
                t: 1.0,
            };
        }
        let vertex_count = (PARTICLE_COUNT * 2) as u32;
        let vertex_buf = device.create_buffer_init(&wgpu::util::BufferInitDescriptor {
            label: Some("rain particles"),
            contents: bytemuck::cast_slice(&data),
            usage: wgpu::BufferUsages::VERTEX,
        });

        let uniform_layout = device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("rain uniform layout"),
            entries: &[wgpu::BindGroupLayoutEntry {
                binding: 0,
                visibility: wgpu::ShaderStages::VERTEX_FRAGMENT,
                ty: wgpu::BindingType::Buffer {
                    ty: wgpu::BufferBindingType::Uniform,
                    has_dynamic_offset: false,
                    min_binding_size: wgpu::BufferSize::new(
                        std::mem::size_of::<RainUniform>() as u64
                    ),
                },
                count: None,
            }],
        });

        let texture_layout = device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("rain heightmap layout"),
            entries: &[
                wgpu::BindGroupLayoutEntry {
                    binding: 0,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    // R32Float не фильтруется — Nearest.
                    ty: wgpu::BindingType::Texture {
                        sample_type: wgpu::TextureSampleType::Float { filterable: false },
                        view_dimension: wgpu::TextureViewDimension::D2,
                        multisampled: false,
                    },
                    count: None,
                },
                wgpu::BindGroupLayoutEntry {
                    binding: 1,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Sampler(wgpu::SamplerBindingType::NonFiltering),
                    count: None,
                },
            ],
        });

        let uniform_buf = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("rain uniform"),
            size: std::mem::size_of::<RainUniform>() as u64,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        let uniform_bind_group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("rain uniform bind group"),
            layout: &uniform_layout,
            entries: &[wgpu::BindGroupEntry {
                binding: 0,
                resource: uniform_buf.as_entire_binding(),
            }],
        });

        let height_bind_group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("rain heightmap bind group"),
            layout: &texture_layout,
            entries: &[
                wgpu::BindGroupEntry {
                    binding: 0,
                    resource: wgpu::BindingResource::TextureView(&height_view),
                },
                wgpu::BindGroupEntry {
                    binding: 1,
                    resource: wgpu::BindingResource::Sampler(&sampler),
                },
            ],
        });

        let module = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("rain shader"),
            source: wgpu::ShaderSource::Wgsl(Self::WGSL.into()),
        });

        let pipeline_layout = device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some("rain pipeline layout"),
            bind_group_layouts: &[&uniform_layout, &texture_layout],
            push_constant_ranges: &[],
        });

        let pipeline = device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
            label: Some("rain pipeline"),
            layout: Some(&pipeline_layout),
            vertex: wgpu::VertexState {
                module: &module,
                entry_point: "vs_main",
                compilation_options: Default::default(),
                buffers: &[wgpu::VertexBufferLayout {
                    array_stride: std::mem::size_of::<RainVertex>() as u64,
                    step_mode: wgpu::VertexStepMode::Vertex,
                    attributes: &wgpu::vertex_attr_array![0 => Float32x3, 1 => Float32],
                }],
            },
            fragment: Some(wgpu::FragmentState {
                module: &module,
                entry_point: "fs_main",
                compilation_options: Default::default(),
                targets: &[Some(wgpu::ColorTargetState {
                    format,
                    // C#: BlendFunc(SrcAlpha, OneMinusSrcAlpha).
                    blend: Some(wgpu::BlendState::ALPHA_BLENDING),
                    write_mask: wgpu::ColorWrites::ALL,
                })],
            }),
            primitive: wgpu::PrimitiveState {
                topology: wgpu::PrimitiveTopology::LineList,
                cull_mode: None,
                ..Default::default()
            },
            // C#: DepthTest включён, DepthMask(false) — читаем, не пишем.
            depth_stencil: Some(wgpu::DepthStencilState {
                format: wgpu::TextureFormat::Depth32Float,
                depth_write_enabled: false,
                // Reversed-Z: инвертированное сравнение (см. gl_renderer).
                depth_compare: wgpu::CompareFunction::Greater,
                stencil: wgpu::StencilState::default(),
                bias: wgpu::DepthBiasState::default(),
            }),
            multisample: wgpu::MultisampleState::default(),
            multiview: None,
        });

        Self {
            device: Arc::clone(device),
            queue: Arc::clone(queue),
            pipeline,
            uniform_buf,
            uniform_bind_group,
            texture_layout,
            vertex_buf,
            vertex_count,
            height_tex,
            height_view,
            sampler,
            height_bind_group,
            column_top,
            box_min: Vec3::ZERO,
            anchor_x: 0,
            anchor_y: 0,
            anchor_z: 0,
            volume_init: false,
            fall: 0.0,
            wind_offset: Vec2::ZERO,
        }
    }

    /// WGSL-порт `rain.vert` + `rain.frag`.
    const WGSL: &'static str = r#"
struct RainUniform {
    view: mat4x4<f32>,
    projection: mat4x4<f32>,
    cam_center: vec3<f32>,
    box_size: f32,
    box_min: vec3<f32>,
    fall: f32,
    streak: f32,
    speed: f32,
    wind: vec2<f32>,
    wind_offset: vec2<f32>,
    density: f32,
    _pad0: f32,
    color: vec3<f32>,
    alpha: f32,
    atmosphere_distance: f32,
};
@group(0) @binding(0) var<uniform> u: RainUniform;

@group(1) @binding(0) var u_height: texture_2d<f32>;
@group(1) @binding(1) var u_height_sampler: sampler;

struct VsIn {
    @location(0) seed: vec3<f32>,
    @location(1) t: f32,
};

struct VsOut {
    @builtin(position) clip: vec4<f32>,
    @location(0) frag_dist: f32,
    @location(1) frag_world_pos: vec3<f32>,
};

fn hash(p: vec2<f32>) -> f32 {
    return fract(sin(dot(p, vec2<f32>(12.9898, 78.233))) * 43758.5453);
}

fn glsl_mod(x: f32, y: f32) -> f32 {
    return x - y * floor(x / y);
}

@vertex
fn vs_main(in: VsIn) -> VsOut {
    var out: VsOut;
    // Variable density: randomly hide a fraction of the drops. Both endpoints
    // of a streak share the same seed, so the whole streak is discarded.
    let r = hash(in.seed.xz);
    if (r > u.density) {
        out.clip = vec4<f32>(2.0, 2.0, 2.0, 1.0);
        out.frag_dist = 0.0;
        out.frag_world_pos = vec3<f32>(0.0);
        return out;
    }

    let x = u.cam_center.x + (in.seed.x - 0.5) * u.box_size;
    let z = u.cam_center.z + (in.seed.z - 0.5) * u.box_size;

    // Falling: wrap vertically so the field stays centred on the camera.
    let y_local = in.seed.y * u.box_size - u.fall;
    let y_top = u.cam_center.y + glsl_mod(y_local, u.box_size) - u.box_size * 0.5;

    // The whole rain field drifts with the wind. Wrap it inside the box so it
    // stays continuous and bounded around the camera.
    let x_drift = x + u.wind_offset.x;
    let z_drift = z + u.wind_offset.y;
    let x_wrapped = u.cam_center.x
        + glsl_mod(x_drift - u.cam_center.x + u.box_size * 0.5, u.box_size)
        - u.box_size * 0.5;
    let z_wrapped = u.cam_center.z
        + glsl_mod(z_drift - u.cam_center.z + u.box_size * 0.5, u.box_size)
        - u.box_size * 0.5;

    let dir = normalize(vec3<f32>(u.wind.x, -u.speed, u.wind.y));
    let world_pos = vec3<f32>(x_wrapped, y_top, z_wrapped) + dir * (in.t * u.streak);

    out.frag_world_pos = world_pos;

    let view_pos = u.view * vec4<f32>(world_pos, 1.0);
    out.frag_dist = length(world_pos - u.cam_center);

    out.clip = u.projection * view_pos;
    return out;
}

@fragment
fn fs_main(in: VsOut) -> @location(0) vec4<f32> {
    // Heightmap collision: discard the fragment if it has dropped below the
    // topmost solid surface of its (x,z) column (terrain / canopy / roof).
    let uv = vec2<f32>(
        (in.frag_world_pos.x - u.box_min.x) / u.box_size,
        (in.frag_world_pos.z - u.box_min.z) / u.box_size,
    );
    if (uv.x >= 0.0 && uv.x <= 1.0 && uv.y >= 0.0 && uv.y <= 1.0) {
        let surface_y = textureSampleLevel(u_height, u_height_sampler, uv, 0.0).r;
        // +1.0 so rain disappears at the top face of the surface block.
        if (in.frag_world_pos.y < surface_y + 1.0) {
            discard;
        }
    }

    let fade = 1.0 - clamp(in.frag_dist / u.atmosphere_distance, 0.0, 1.0);
    let alpha = u.alpha * fade;
    return vec4<f32>(u.color, alpha);
}
"#;

    // speed    - fall speed of the drops (world units / sec)
    // density  - fraction of drops drawn, 0..1
    // wind     - horizontal wind velocity (x, z) in world units / sec
    #[allow(clippy::too_many_arguments)]
    pub fn render<'a>(
        &'a mut self,
        pass: &mut wgpu::RenderPass<'a>,
        view: Mat4,
        projection: Mat4,
        cam_center: Vec3,
        atmosphere_distance: f32,
        dt: f32,
        speed: f32,
        density: f32,
        wind: Vec2,
        world: Option<&VoxelWorld>,
        streak_scale: f32,
        color: Vec3,
    ) {
        // Интегрируем движение — изменения speed/wind не вызывают скачков.
        self.fall = (self.fall + speed * dt) % BOX_SIZE;
        self.wind_offset += wind * dt;
        self.wind_offset.x %= BOX_SIZE;
        self.wind_offset.y %= BOX_SIZE;

        if let Some(world) = world {
            self.update_occlusion(world, cam_center);
        }

        let uniform = RainUniform {
            view: view.to_cols_array_2d(),
            projection: projection.to_cols_array_2d(),
            cam_center: cam_center.to_array(),
            box_size: BOX_SIZE,
            box_min: self.box_min.to_array(),
            fall: self.fall,
            streak: STREAK * streak_scale,
            speed,
            wind: wind.to_array(),
            wind_offset: self.wind_offset.to_array(),
            density,
            _pad0: 0.0,
            color: color.to_array(),
            alpha: 0.45,
            atmosphere_distance,
            _pad1: [0.0; 3],
        };
        self.queue
            .write_buffer(&self.uniform_buf, 0, bytemuck::bytes_of(&uniform));

        // Группа heightmap-текстуры (создаётся на кадр — C# перепривязка
        // юнита; кэш будет на этапе оптимизации).
        let this: &'a Self = &*self;
        pass.set_pipeline(&this.pipeline);
        pass.set_bind_group(0, &this.uniform_bind_group, &[]);
        pass.set_bind_group(1, &this.height_bind_group, &[]);
        pass.set_vertex_buffer(0, this.vertex_buf.slice(..));
        pass.draw(0..this.vertex_count, 0..1);
    }

    // Maintains a 2D heightmap of the world around the camera. Only the
    // (x,z) footprint matters for rain collision, so the cache scrolls one
    // column at a time toward the camera on the X/Z axes: only the newly
    // exposed slab's column tops are recomputed. Vertical (Y) motion does
    // not change the per-column surface height, so it only moves the box
    // anchor.
    fn update_occlusion(&mut self, world: &VoxelWorld, cam_center: Vec3) {
        let half = (VOXEL_RES / 2) as i32;
        let desired_x = cam_center.x.floor() as i32 - half;
        let desired_y = cam_center.y.floor() as i32 - half;
        let desired_z = cam_center.z.floor() as i32 - half;

        if !self.volume_init
            || self.anchor_x.abs_diff(desired_x) >= VOXEL_RES as u32
            || self.anchor_z.abs_diff(desired_z) >= VOXEL_RES as u32
        {
            self.anchor_x = desired_x;
            self.anchor_y = desired_y;
            self.anchor_z = desired_z;
            self.build_full(world);
            self.volume_init = true;
        } else {
            // Прокрутка к желаемому якорю, не больше одного столбца за шаг.
            let mut guard = 0;
            while (self.anchor_x != desired_x
                || self.anchor_y != desired_y
                || self.anchor_z != desired_z)
                && guard < VOXEL_RES as i32 * 3
            {
                guard += 1;
                let dx = desired_x - self.anchor_x;
                let dy = desired_y - self.anchor_y;
                let dz = desired_z - self.anchor_z;

                if dx.abs() >= dz.abs() && dx != 0 {
                    let dir = if dx > 0 { 1 } else { -1 };
                    self.anchor_x += dir;
                    self.scroll_x(world, dir);
                } else if dz != 0 {
                    let dir = if dz > 0 { 1 } else { -1 };
                    self.anchor_z += dir;
                    self.scroll_z(world, dir);
                } else if dy != 0 {
                    let dir = if dy > 0 { 1 } else { -1 };
                    self.anchor_y += dir;
                } else {
                    break;
                }
            }

            // Не успели догнать (большой прыжок камеры) — полная пересборка.
            if self.anchor_x != desired_x
                || self.anchor_y != desired_y
                || self.anchor_z != desired_z
            {
                self.anchor_x = desired_x;
                self.anchor_y = desired_y;
                self.anchor_z = desired_z;
                self.build_full(world);
            }
        }

        self.box_min = Vec3::new(
            self.anchor_x as f32,
            self.anchor_y as f32,
            self.anchor_z as f32,
        );

        self.queue.write_texture(
            wgpu::ImageCopyTexture {
                texture: &self.height_tex,
                mip_level: 0,
                origin: wgpu::Origin3d::ZERO,
                aspect: wgpu::TextureAspect::All,
            },
            bytemuck::cast_slice(&self.column_top),
            wgpu::ImageDataLayout {
                offset: 0,
                bytes_per_row: Some(4 * VOXEL_RES as u32),
                rows_per_image: Some(VOXEL_RES as u32),
            },
            wgpu::Extent3d {
                width: VOXEL_RES as u32,
                height: VOXEL_RES as u32,
                depth_or_array_layers: 1,
            },
        );
    }

    fn idx(x: usize, z: usize) -> usize {
        x + z * VOXEL_RES
    }

    /// Highest solid block's world Y in the column (wx, wz) within the
    /// box's vertical range, or SENTINEL if the column is empty.
    fn column_top(&self, world: &VoxelWorld, wx: i32, wz: i32) -> f32 {
        let mut y = self.anchor_y + VOXEL_RES as i32 - 1;
        while y >= self.anchor_y {
            if BlockRegistry::has_collision(world.get_block(wx, y, wz)) {
                return y as f32;
            }
            y -= 1;
        }
        SENTINEL
    }

    fn build_full(&mut self, world: &VoxelWorld) {
        for z in 0..VOXEL_RES {
            let wz = self.anchor_z + z as i32;
            for x in 0..VOXEL_RES {
                let wx = self.anchor_x + x as i32;
                let top = self.column_top(world, wx, wz);
                self.column_top[Self::idx(x, z)] = top;
            }
        }
    }

    /// Fetches the column top for the slab newly exposed after a ±1 step
    /// on the X axis and shifts the existing heightmap toward it.
    fn scroll_x(&mut self, world: &VoxelWorld, dir: i32) {
        let slab = if dir > 0 { VOXEL_RES - 1 } else { 0 };
        Self::shift_columns(&mut self.column_top, if dir > 0 { 1 } else { -1 }, 0);
        for z in 0..VOXEL_RES {
            let wz = self.anchor_z + z as i32;
            let wx = self.anchor_x + slab as i32;
            let top = self.column_top(world, wx, wz);
            self.column_top[Self::idx(slab, z)] = top;
        }
    }

    fn scroll_z(&mut self, world: &VoxelWorld, dir: i32) {
        let slab = if dir > 0 { VOXEL_RES - 1 } else { 0 };
        Self::shift_columns(&mut self.column_top, 0, if dir > 0 { 1 } else { -1 });
        for x in 0..VOXEL_RES {
            let wx = self.anchor_x + x as i32;
            let wz = self.anchor_z + slab as i32;
            let top = self.column_top(world, wx, wz);
            self.column_top[Self::idx(x, slab)] = top;
        }
    }

    /// Keep the overlapping columns when the anchor moves; the caller
    /// fills the newly exposed edge. `copy_within` handles overlap.
    fn shift_columns(data: &mut [f32], dx: i32, dz: i32) {
        if dx != 0 {
            for row in data.chunks_exact_mut(VOXEL_RES) {
                if dx > 0 {
                    row.copy_within(1..VOXEL_RES, 0);
                } else {
                    row.copy_within(..VOXEL_RES - 1, 1);
                }
            }
        }
        if dz > 0 {
            data.copy_within(VOXEL_RES.., 0);
        } else if dz < 0 {
            data.copy_within(..VOXEL_RES * (VOXEL_RES - 1), VOXEL_RES);
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn seeds_cover_the_rain_volume() {
        let mut rng = Rng::new(1337);
        let mut bins = [[0; 10]; 3];
        for _ in 0..PARTICLE_COUNT {
            for axis in &mut bins {
                let seed = rng.next_f32();
                assert!((0.0..1.0).contains(&seed));
                axis[(seed * 10.0) as usize] += 1;
            }
        }
        assert!(bins.iter().flatten().all(|&n| (1700..2300).contains(&n)));
    }

    #[test]
    fn heightmap_preserves_overlapping_world_columns() {
        let width = VOXEL_RES as i32;
        let original: Vec<f32> = (0..width * width).map(|id| id as f32).collect();
        for (dx, dz) in [(1, 0), (-1, 0), (0, 1), (0, -1), (-1, 1)] {
            let mut shifted = original.clone();
            RainRenderer::shift_columns(&mut shifted, dx, dz);
            for z in 0..width {
                for x in 0..width {
                    if (0..width).contains(&(x + dx)) && (0..width).contains(&(z + dz)) {
                        assert_eq!(shifted[(x + z * width) as usize],
                                   original[((x + dx) + (z + dz) * width) as usize]);
                    }
                }
            }
        }
    }
}
