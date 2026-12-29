use glam::{Vec2, Vec3, Vec4};

const TEX_SIZE: usize = 64;
const WORLD_SIZE: f32 = 32.0;
const INVERSE_WORLD_SIZE: f32 = 1.0 / WORLD_SIZE;

const DECAY_PER_SECOND: f32 = 0.215;
const ENTITY_STRENGTH: f32 = 200.0;
const TRAIL_HITBOX_SCALE: f32 = 0.55;

/// Запись движущейся сущности для поля следов.
#[derive(Clone, Copy)]
pub struct EntityTrailEntry {
    pub position: Vec3,
    pub velocity: Vec3,
    pub hitbox_width: f32,
    pub hitbox_height: f32,
    pub is_grounded: bool,
}

impl EntityTrailEntry {
    pub fn new(
        position: Vec3,
        velocity: Vec3,
        hitbox_width: f32,
        hitbox_height: f32,
        is_grounded: bool,
    ) -> Self {
        Self {
            position,
            velocity,
            hitbox_width,
            hitbox_height,
            is_grounded,
        }
    }
}

/// CPU-side поле следов: записывает движение хитбоксов сущностей в
/// текстуру, которую grass-шейдер сэмплирует, чтобы отгибать траву от
/// сущностей (аналог `EntityTrailField` из C#).
///
/// Раскладка текстуры (RGBA):
///   R,G = направление движения (кодировано 0..1, в шейдере *2-1)
///   B   = сила взаимодействия (0 = нет, 1 = сильно)
///   A   = Y-позиция ног сущности (кодировано 0..255)
///
/// TrailParams.xy = мировое начало поля, z = обратный мировой размер
/// (UV = worldPos * z), w = общая сила (0 = выключено).
pub struct EntityTrailField {
    texture: wgpu::Texture,
    view: wgpu::TextureView,
    sampler: wgpu::Sampler,
    cpu_buffer: Vec<u8>,
}

impl EntityTrailField {
    pub fn new(device: &wgpu::Device, queue: &wgpu::Queue) -> Self {
        let texture = device.create_texture(&wgpu::TextureDescriptor {
            label: Some("entity trail field"),
            size: wgpu::Extent3d {
                width: TEX_SIZE as u32,
                height: TEX_SIZE as u32,
                depth_or_array_layers: 1,
            },
            mip_level_count: 1,
            sample_count: 1,
            dimension: wgpu::TextureDimension::D2,
            format: wgpu::TextureFormat::Rgba8Unorm,
            usage: wgpu::TextureUsages::TEXTURE_BINDING | wgpu::TextureUsages::COPY_DST,
            view_formats: &[],
        });
        let view = texture.create_view(&Default::default());
        // ClampToEdge + Linear — как TexParameterI в C#.
        let sampler = device.create_sampler(&wgpu::SamplerDescriptor {
            label: Some("entity trail sampler"),
            address_mode_u: wgpu::AddressMode::ClampToEdge,
            address_mode_v: wgpu::AddressMode::ClampToEdge,
            mag_filter: wgpu::FilterMode::Linear,
            min_filter: wgpu::FilterMode::Linear,
            ..Default::default()
        });

        let cpu_buffer = vec![0u8; TEX_SIZE * TEX_SIZE * 4];
        queue.write_texture(
            wgpu::ImageCopyTexture {
                texture: &texture,
                mip_level: 0,
                origin: wgpu::Origin3d::ZERO,
                aspect: wgpu::TextureAspect::All,
            },
            &cpu_buffer,
            wgpu::ImageDataLayout {
                offset: 0,
                bytes_per_row: Some(4 * TEX_SIZE as u32),
                rows_per_image: Some(TEX_SIZE as u32),
            },
            wgpu::Extent3d {
                width: TEX_SIZE as u32,
                height: TEX_SIZE as u32,
                depth_or_array_layers: 1,
            },
        );

        Self {
            texture,
            view,
            sampler,
            cpu_buffer,
        }
    }

    pub fn texture(&self) -> &wgpu::Texture {
        &self.texture
    }

    pub fn view(&self) -> &wgpu::TextureView {
        &self.view
    }

    pub fn sampler(&self) -> &wgpu::Sampler {
        &self.sampler
    }

    /// Вызывается каждый кадр до рендера: гасит старый след и пишет новые
    /// данные сущностей. `entities` — (позиция, скорость, ширина/высота
    /// хитбока, на земле ли).
    pub fn update(
        &mut self,
        queue: &wgpu::Queue,
        entities: &[EntityTrailEntry],
        player_pos: Vec3,
        dt: f32,
    ) {
        let origin_x = player_pos.x - WORLD_SIZE * 0.5;
        let origin_z = player_pos.z - WORLD_SIZE * 0.5;

        let decay_factor = DECAY_PER_SECOND.powf(dt);

        for px in self.cpu_buffer.chunks_exact_mut(4) {
            px[0] = (px[0] as f32 * decay_factor) as u8;
            px[1] = (px[1] as f32 * decay_factor) as u8;
            px[2] = (px[2] as f32 * decay_factor) as u8;
        }

        for entry in entities {
            if !entry.is_grounded {
                continue;
            }

            let speed = entry.velocity.length();
            let trail_half_w = entry.hitbox_width * 0.5 * TRAIL_HITBOX_SCALE;

            let min_x = entry.position.x - trail_half_w;
            let max_x = entry.position.x + trail_half_w;
            let min_z = entry.position.z - trail_half_w;
            let max_z = entry.position.z + trail_half_w;

            let tex_min_x = ((min_x - origin_x) * INVERSE_WORLD_SIZE * TEX_SIZE as f32) as i32;
            let tex_max_x =
                ((max_x - origin_x) * INVERSE_WORLD_SIZE * TEX_SIZE as f32) as i32;
            let tex_min_z = ((min_z - origin_z) * INVERSE_WORLD_SIZE * TEX_SIZE as f32) as i32;
            let tex_max_z =
                ((max_z - origin_z) * INVERSE_WORLD_SIZE * TEX_SIZE as f32) as i32;

            let tex_min_x = tex_min_x.max(0) as usize;
            let tex_max_x = (tex_max_x.min(TEX_SIZE as i32 - 1)) as usize;
            let tex_min_z = tex_min_z.max(0) as usize;
            let tex_max_z = (tex_max_z.min(TEX_SIZE as i32 - 1)) as usize;

            let enc_y = (entry.position.y as i32).clamp(0, 255) as u8;

            for tz in tex_min_z..=tex_max_z {
                for tx in tex_min_x..=tex_max_x {
                    let idx = (tz * TEX_SIZE + tx) * 4;

                    if speed >= 0.05 {
                        let mut dir = Vec2::new(entry.velocity.x, entry.velocity.z);
                        if dir.length_squared() > 0.001 {
                            dir = dir.normalize();
                        } else {
                            continue;
                        }

                        let enc_dir_x = ((dir.x * 0.5 + 0.5) * 255.0) as u8;
                        let enc_dir_y = ((dir.y * 0.5 + 0.5) * 255.0) as u8;
                        let normalized_speed = (speed / 8.0).min(1.0);
                        let strength = (normalized_speed * ENTITY_STRENGTH).min(255.0) as u8;

                        if strength >= self.cpu_buffer[idx + 2] {
                            self.cpu_buffer[idx] = enc_dir_x;
                            self.cpu_buffer[idx + 1] = enc_dir_y;
                            self.cpu_buffer[idx + 3] = enc_y;
                        }
                        self.cpu_buffer[idx + 2] = self.cpu_buffer[idx + 2].max(strength);
                    } else {
                        self.cpu_buffer[idx + 2] = self.cpu_buffer[idx + 2].max(255);
                    }
                }
            }
        }

        queue.write_texture(
            wgpu::ImageCopyTexture {
                texture: &self.texture,
                mip_level: 0,
                origin: wgpu::Origin3d::ZERO,
                aspect: wgpu::TextureAspect::All,
            },
            &self.cpu_buffer,
            wgpu::ImageDataLayout {
                offset: 0,
                bytes_per_row: Some(4 * TEX_SIZE as u32),
                rows_per_image: Some(TEX_SIZE as u32),
            },
            wgpu::Extent3d {
                width: TEX_SIZE as u32,
                height: TEX_SIZE as u32,
                depth_or_array_layers: 1,
            },
        );
    }

    pub fn get_trail_params(&self, player_pos: Vec3) -> Vec4 {
        let origin_x = player_pos.x - WORLD_SIZE * 0.5;
        let origin_z = player_pos.z - WORLD_SIZE * 0.5;
        Vec4::new(origin_x, origin_z, INVERSE_WORLD_SIZE, 1.0)
    }

    pub fn get_trail_noise_origin(&self, player_pos: Vec3) -> Vec2 {
        Vec2::new(player_pos.x, player_pos.z)
    }
}
