use std::sync::Arc;

use wgpu::util::DeviceExt;
use glam::{Mat4, Vec2, Vec3};

use factoryzation_common::world::BlockId;
use factoryzation_engine::rendering::frustum::Frustum;

use super::entity_trail_field::{EntityTrailEntry, EntityTrailField};
use super::grass_shader::{GrassParams, GrassShader};

const BLADES_PER_BLOCK_NEAR: usize = 12;
const BLADES_PER_BLOCK_MID: usize = 8;
const BLADES_PER_BLOCK_FAR: usize = 4;
const LOD_NEAR_DIST: f32 = 256.0;
const LOD_MID_DIST: f32 = 576.0;
const BLADE_HEIGHT: f32 = 0.4;

const CLUMPS_PER_CELL: usize = 4;
const CLUMP_CELL_SIZE: f32 = 4.0;

const NOISE_SIZE: usize = 128;
const NOISE_SCALE: f32 = 0.08;

const INSTANCE_FLOATS: usize = 8;

fn hash21(x: f32, z: f32) -> f32 {
    let n = (x * 127.1 + z * 311.7).sin() * 43758.5453;
    n - n.floor()
}

fn hash21_vec2(p: Vec2) -> f32 {
    hash21(p.x, p.y)
}

fn noise_fast(p: Vec2) -> f32 {
    let i = Vec2::new(p.x.floor(), p.y.floor());
    let f = p - i;
    let f = f * f * (Vec2::splat(3.0) - f * 2.0);
    let a = hash21_vec2(i);
    let b = hash21_vec2(i + Vec2::X);
    let c = hash21_vec2(i + Vec2::Y);
    let d = hash21_vec2(i + Vec2::ONE);
    let lerp = |x: f32, y: f32, t: f32| x + (y - x) * t;
    lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y)
}

fn voronoi_noise(p: Vec2) -> f32 {
    let i = Vec2::new(p.x.floor(), p.y.floor());
    let f = p - i;

    let mut min_dist = 1.0f32;
    for x in -1i32..=1 {
        for y in -1i32..=1 {
            let neighbor = Vec2::new(x as f32, y as f32);
            let cell = i + neighbor;
            let point = Vec2::new(
                hash21_vec2(cell) * 0.5
                    + 0.25
                    + (hash21_vec2(cell + Vec2::new(31.7, 17.3)) * 6.2831).sin() * 0.25,
                hash21_vec2(cell + Vec2::new(91.1, 63.7)) * 0.5
                    + 0.25
                    + (hash21_vec2(cell + Vec2::new(47.3, 83.9)) * 6.2831).cos() * 0.25,
            );
            let diff = neighbor + point - f;
            min_dist = min_dist.min(diff.length_squared());
        }
    }
    min_dist
}

/// Рендер травы инстансированными лезвиями (аналог `GrassRenderer` из
/// C#): LOD по дистанции (12/8/4 лезвий на блок), кластеризация
/// (clumps), ветровой шум-текстура, поле следов сущностей.
pub struct GrassRenderer {
    device: Arc<wgpu::Device>,
    queue: Arc<wgpu::Queue>,
    shader: GrassShader,

    blade_buf: wgpu::Buffer,
    instance_buf: wgpu::Buffer,
    instance_capacity: usize,

    wind_noise_view: wgpu::TextureView,
    sampler: wgpu::Sampler,

    trail_field: EntityTrailField,

    instance_data: Vec<f32>,

    pipeline: wgpu::RenderPipeline,
    texture_layout: wgpu::BindGroupLayout,
    texture_bind_group: Option<wgpu::BindGroup>,
}

impl GrassRenderer {
    pub fn new(
        device: &Arc<wgpu::Device>,
        queue: &Arc<wgpu::Queue>,
        format: wgpu::TextureFormat,
    ) -> Self {
        let mut shader = GrassShader::new(&device);

        // Лезвие: 6 вершин, stride 20 (pos3 + uv2).
        let blade_vertices: [f32; 30] = [
            0.0, 0.0, 0.0, -1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 0.0, -1.0, 1.0, 0.0,
            0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 1.0, 0.0, 0.0, 0.0, -1.0, 1.0,
        ];
        let blade_buf = device.create_buffer_init(&wgpu::util::BufferInitDescriptor {
            label: Some("grass blade vertices"),
            contents: bytemuck::cast_slice(&blade_vertices),
            usage: wgpu::BufferUsages::VERTEX,
        });

        let instance_buf = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("grass instances"),
            size: 1,
            usage: wgpu::BufferUsages::VERTEX | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });

        // Ветровой шум: voronoi*0.6 + perlin*0.4, 128×128, Repeat+Linear.
        let mut data = vec![0u8; NOISE_SIZE * NOISE_SIZE * 4];
        for y in 0..NOISE_SIZE {
            for x in 0..NOISE_SIZE {
                let fx = x as f32 * NOISE_SCALE;
                let fy = y as f32 * NOISE_SCALE;

                let voronoi = voronoi_noise(Vec2::new(fx, fy));
                let perlin = noise_fast(Vec2::new(fx * 0.5, fy * 0.5));
                let combined = (voronoi * 0.6 + perlin * 0.4).clamp(0.0, 1.0);

                let val = (combined * 255.0) as u8;
                let idx = (y * NOISE_SIZE + x) * 4;
                data[idx] = val;
                data[idx + 1] = val;
                data[idx + 2] = val;
                data[idx + 3] = 255;
            }
        }

        let wind_noise = device.create_texture(&wgpu::TextureDescriptor {
            label: Some("grass wind noise"),
            size: wgpu::Extent3d {
                width: NOISE_SIZE as u32,
                height: NOISE_SIZE as u32,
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
                texture: &wind_noise,
                mip_level: 0,
                origin: wgpu::Origin3d::ZERO,
                aspect: wgpu::TextureAspect::All,
            },
            &data,
            wgpu::ImageDataLayout {
                offset: 0,
                bytes_per_row: Some(4 * NOISE_SIZE as u32),
                rows_per_image: Some(NOISE_SIZE as u32),
            },
            wgpu::Extent3d {
                width: NOISE_SIZE as u32,
                height: NOISE_SIZE as u32,
                depth_or_array_layers: 1,
            },
        );
        let wind_noise_view = wind_noise.create_view(&Default::default());

        // Repeat + Linear (как TexParameterI в C#).
        let sampler = device.create_sampler(&wgpu::SamplerDescriptor {
            label: Some("grass sampler"),
            address_mode_u: wgpu::AddressMode::Repeat,
            address_mode_v: wgpu::AddressMode::Repeat,
            mag_filter: wgpu::FilterMode::Linear,
            min_filter: wgpu::FilterMode::Linear,
            ..Default::default()
        });

        let trail_field = EntityTrailField::new(&device, &queue);

        let texture_layout = shader
            .take_texture_bind_group_layout()
            .expect("grass shader texture layout");

        let pipeline_layout = device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some("grass pipeline layout"),
            bind_group_layouts: &[shader.bind_group_layout(), &texture_layout],
            push_constant_ranges: &[],
        });

        let module = shader.module();
        let pipeline = device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
            label: Some("grass pipeline"),
            layout: Some(&pipeline_layout),
            vertex: wgpu::VertexState {
                module,
                entry_point: "vs_main",
                compilation_options: Default::default(),
                buffers: &[
                    wgpu::VertexBufferLayout {
                        array_stride: 20,
                        step_mode: wgpu::VertexStepMode::Vertex,
                        attributes: &wgpu::vertex_attr_array![0 => Float32x3, 1 => Float32x2],
                    },
                    wgpu::VertexBufferLayout {
                        array_stride: (INSTANCE_FLOATS * 4) as u64,
                        step_mode: wgpu::VertexStepMode::Instance,
                        attributes: &wgpu::vertex_attr_array![
                            2 => Float32x3, 3 => Float32, 4 => Float32x4
                        ],
                    },
                ],
            },
            fragment: Some(wgpu::FragmentState {
                module,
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
                topology: wgpu::PrimitiveTopology::TriangleList,
                cull_mode: None,
                ..Default::default()
            },
            // C#: DepthFunc(Lequal) на время отрисовки травы.
            depth_stencil: Some(wgpu::DepthStencilState {
                format: wgpu::TextureFormat::Depth32Float,
                depth_write_enabled: true,
                // Reversed-Z: инвертированное сравнение (см. gl_renderer).
                depth_compare: wgpu::CompareFunction::GreaterEqual,
                stencil: wgpu::StencilState::default(),
                bias: wgpu::DepthBiasState::default(),
            }),
            multisample: wgpu::MultisampleState::default(),
            multiview: None,
        });

        Self {
            device: Arc::clone(device),
            queue: Arc::clone(queue),
            shader,
            blade_buf,
            instance_buf,
            instance_capacity: 0,
            wind_noise_view,
            sampler,
            trail_field,
            instance_data: Vec::with_capacity(8192),
            pipeline,
            texture_layout,
            texture_bind_group: None,
        }
    }

    pub fn update_trail(&mut self, entities: &[EntityTrailEntry], player_pos: Vec3, dt: f32) {
        self.trail_field
            .update(&self.queue, entities, player_pos, dt);
    }

    fn find_nearest_clump(&self, bx: f32, bz: f32) -> (f32, f32, f32, f32) {
        let cell_x = (bx / CLUMP_CELL_SIZE).floor() * CLUMP_CELL_SIZE;
        let cell_z = (bz / CLUMP_CELL_SIZE).floor() * CLUMP_CELL_SIZE;

        let mut best_dist = f32::MAX;
        let mut off_x = 0.0;
        let mut off_z = 0.0;
        let mut coherence = 0.5;
        let mut rest_curve = 0.0;

        for i in 0..CLUMPS_PER_CELL {
            let i = i as f32;
            let cx = cell_x + hash21(cell_x + i * 7.31, cell_z + i * 13.17) * CLUMP_CELL_SIZE;
            let cz = cell_z + hash21(cell_z + i * 11.23, cell_x + i * 5.71) * CLUMP_CELL_SIZE;

            let dx = bx - cx;
            let dz = bz - cz;
            let dist = dx * dx + dz * dz;

            if dist < best_dist {
                best_dist = dist;
                off_x = dx;
                off_z = dz;
                coherence = 0.5 + hash21(cx + i * 3.17, cz + i * 7.91) * 0.5;
                rest_curve = (hash21(cx + i * 19.31, cz + i * 23.77) - 0.5) * 0.9;
            }
        }

        (off_x, off_z, coherence, rest_curve)
    }

    fn emit_instance(
        &mut self,
        px: f32,
        py: f32,
        pz: f32,
        seed: f32,
        clump_off_x: f32,
        clump_off_z: f32,
        clump_coherence: f32,
        clump_rest_curve: f32,
    ) {
        self.instance_data.extend_from_slice(&[
            px,
            py,
            pz,
            seed,
            clump_off_x,
            clump_off_z,
            clump_coherence,
            clump_rest_curve,
        ]);
    }

    /// Пересобирает инстансы травы. `get_world_block` — доступ к блокам
    /// мира (x, y, z) -> BlockId.
    pub fn rebuild(
        &mut self,
        mut get_world_block: impl FnMut(i32, i32, i32) -> BlockId,
        center_x: i32,
        center_z: i32,
        range: i32,
        frustum: &Frustum,
        camera_pos: Vec3,
    ) {
        self.instance_data.clear();

        let min_x = center_x - range;
        let min_z = center_z - range;
        let max_x = center_x + range;
        let max_z = center_z + range;
        let cam_x = camera_pos.x;
        let cam_z = camera_pos.z;

        for wx in min_x..max_x {
            for wz in min_z..max_z {
                let block_center_x = wx as f32 + 0.5;
                let block_center_z = wz as f32 + 0.5;
                let dx = block_center_x - cam_x;
                let dz = block_center_z - cam_z;
                let dist_sq = dx * dx + dz * dz;

                if !frustum.intersects_aabb(
                    Vec3::new(wx as f32, 0.0, wz as f32),
                    Vec3::new((wx + 1) as f32, 65.0, (wz + 1) as f32),
                ) {
                    continue;
                }

                let blades_count = if dist_sq < LOD_NEAR_DIST {
                    BLADES_PER_BLOCK_NEAR
                } else if dist_sq < LOD_MID_DIST {
                    BLADES_PER_BLOCK_MID
                } else {
                    BLADES_PER_BLOCK_FAR
                };

                let mut clump = (0.0f32, 0.0f32, 0.5f32, 0.0f32);
                let mut clump_cached = false;

                for wy in (0..=63).rev() {
                    let block = get_world_block(wx, wy, wz);
                    if block == BlockId::Air {
                        continue;
                    }

                    if block != BlockId::Grass {
                        break;
                    }

                    let above = get_world_block(wx, wy + 1, wz);
                    if above != BlockId::Air {
                        break;
                    }

                    if !clump_cached {
                        clump = self.find_nearest_clump(block_center_x, block_center_z);
                        clump_cached = true;
                    }

                    for b in 0..blades_count {
                        let bf = b as f32;
                        let seed = hash21(
                            wx as f32 * 7.0 + wz as f32 * 13.0 + bf * 37.0,
                            wy as f32 * 11.0 + bf * 59.0,
                        );
                        let _seed2 = hash21(
                            wx as f32 * 19.0 + wz as f32 * 7.0 + bf * 41.0,
                            wy as f32 * 3.0 + bf * 67.0,
                        );

                        let fx = hash21(wx as f32 + bf * 0.1, wz as f32 + bf * 0.3);
                        let fz = hash21(wz as f32 + bf * 0.2, wx as f32 + bf * 0.7);

                        let px = wx as f32 + 0.10 + fx * 0.80;
                        let pz = wz as f32 + 0.10 + fz * 0.80;
                        let py = wy as f32 + 1.0;

                        self.emit_instance(
                            px,
                            py,
                            pz,
                            seed,
                            clump.0,
                            clump.1,
                            clump.2,
                            clump.3,
                        );
                    }

                    break;
                }
            }
        }
    }

    #[allow(clippy::too_many_arguments)]
    pub fn render<'a>(
        &'a mut self,
        pass: &mut wgpu::RenderPass<'a>,
        atlas_view: &wgpu::TextureView,
        view: Mat4,
        projection: Mat4,
        light_dir: Vec3,
        time: f32,
        wind_dir: Vec3,
        player_pos: Vec3,
        saturation: f32,
        ambient: f32,
        diffuse: f32,
        grass_brightness: f32,
        fog_density: f32,
        fog_color: Vec3,
        fog_start: f32,
        point_light_count: usize,
        point_light_pos: &[f32],
        point_light_radius: &[f32],
        point_light_color: &[f32],
    ) {
        if self.instance_data.is_empty() {
            return;
        }

        let mut p = GrassParams::default();
        p.view = view.to_cols_array_2d();
        p.projection = projection.to_cols_array_2d();
        p.light_dir = light_dir.to_array();
        p.time = time;
        p.wind_dir = wind_dir.to_array();
        p.grass_brightness = grass_brightness;
        p.ambient = ambient;
        p.diffuse = diffuse;
        p.saturation = saturation;
        p.fog_density = fog_density;
        p.fog_color = fog_color.to_array();
        p.fog_start = fog_start;
        p.camera_pos = player_pos.to_array();

        p.blade_gradient_bottom = 0.85;
        p.blade_gradient_top = 1.15;
        p.blade_gradient_curve = 1.4;
        p.style_vanilla = 0.0;
        p.blade_visual_height = BLADE_HEIGHT;
        p.blade_width = 1.0;

        let mut wind_dir_2d = Vec2::new(wind_dir.x, wind_dir.z);
        wind_dir_2d = if wind_dir_2d.length_squared() > 0.001 {
            wind_dir_2d.normalize()
        } else {
            Vec2::X
        };

        p.noise_scroll_offset = [time * 0.03, time * 0.02];
        p.wind_strength = wind_dir.length();
        p.wind_direction = wind_dir_2d.to_array();
        p.plant_bob_phase = time * 1.1;

        p.trail_params = self.trail_field.get_trail_params(player_pos).to_array();
        p.trail_noise_origin = self
            .trail_field
            .get_trail_noise_origin(player_pos)
            .to_array();

        let count = point_light_count.min(16);
        p.point_light_count = count as u32;
        for i in 0..count {
            if let Some(o) = point_light_pos.get(i * 3..i * 3 + 3) {
                p.point_light_pos[i] = [o[0], o[1], o[2], 0.0];
            }
            p.point_light_radius[i] =
                [point_light_radius.get(i).copied().unwrap_or(0.0), 0.0, 0.0, 0.0];
            if let Some(o) = point_light_color.get(i * 3..i * 3 + 3) {
                p.point_light_color[i] = [o[0], o[1], o[2], 0.0];
            }
        }

        self.shader.write_params(&self.queue, &p);

        // Группа текстур: атлас + шум ветра + поле следов + сэмплер.
        // Создаётся каждый кадр (C# — перепривязка юнитов); при необходимости
        // будет закэширована на этапе оптимизации.
        let texture_bind_group = self.device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("grass texture bind group"),
            layout: &self.texture_layout,
            entries: &[
                wgpu::BindGroupEntry {
                    binding: 0,
                    resource: wgpu::BindingResource::TextureView(atlas_view),
                },
                wgpu::BindGroupEntry {
                    binding: 1,
                    resource: wgpu::BindingResource::TextureView(self.trail_field.view()),
                },
                wgpu::BindGroupEntry {
                    binding: 2,
                    resource: wgpu::BindingResource::TextureView(&self.wind_noise_view),
                },
                wgpu::BindGroupEntry {
                    binding: 3,
                    resource: wgpu::BindingResource::Sampler(&self.sampler),
                },
            ],
        });
        self.texture_bind_group = Some(texture_bind_group);

        // Загрузка инстансов в GPU.
        let needed = std::mem::size_of_val(self.instance_data.as_slice());
        if needed > self.instance_capacity {
            self.instance_capacity = needed.next_power_of_two();
            self.instance_buf = self
                .device
                .create_buffer(&wgpu::BufferDescriptor {
                    label: Some("grass instances"),
                    size: self.instance_capacity as u64,
                    usage: wgpu::BufferUsages::VERTEX | wgpu::BufferUsages::COPY_DST,
                    mapped_at_creation: false,
                });
        }
        self.queue
            .write_buffer(&self.instance_buf, 0, bytemuck::cast_slice(&self.instance_data));

        let instance_count = (self.instance_data.len() / INSTANCE_FLOATS) as u32;

        let this: &'a Self = &*self;
        pass.set_pipeline(&this.pipeline);
        pass.set_bind_group(0, this.shader.bind_group(), &[]);
        pass.set_bind_group(1, this.texture_bind_group.as_ref().unwrap(), &[]);
        pass.set_vertex_buffer(0, this.blade_buf.slice(..));
        pass.set_vertex_buffer(1, this.instance_buf.slice(..));
        pass.draw(0..6, 0..instance_count);
    }
}
