use std::sync::Arc;

use glam::{Mat4, Vec3};

use factoryzation_common::ecs::components::CDroppedItemRender;
use factoryzation_common::world::{BlockId, BlockRegistry};

use crate::engine::mesh_builder::{append_box_verts, bake_model_matrix, BOX_VERTEX_FLOATS};

use super::world_shader::WorldShader;

/// Рендер выпавших блоков-предметов одним батчем (аналог
/// `DroppedItemBatchRenderer` из C#): кубы со стеком счёта, два прохода —
/// тайлы атласа и автономная текстура кристалла (дроп кристалла
/// текстурируется отдельной GL-текстурой, не тайлом атласа).
pub struct DroppedItemBatchRenderer {
    device: Arc<wgpu::Device>,
    vertex_bufs: [wgpu::Buffer; 2],
    vertex_caps: [usize; 2],
    verts: Vec<f32>,
}

impl DroppedItemBatchRenderer {
    pub fn new(device: &Arc<wgpu::Device>, queue: &wgpu::Queue) -> Self {
        let make_buf = || {
            device.create_buffer(&wgpu::BufferDescriptor {
                label: Some("dropped item batch vertices"),
                size: 1,
                usage: wgpu::BufferUsages::VERTEX | wgpu::BufferUsages::COPY_DST,
                mapped_at_creation: false,
            })
        };
        let vertex_bufs = [make_buf(), make_buf()];
        let _ = queue;
        Self {
            device: Arc::clone(device),
            vertex_bufs,
            vertex_caps: [0, 0],
            verts: Vec::with_capacity(256),
        }
    }

    #[allow(clippy::too_many_arguments)]
    pub fn render<'a>(
        &'a mut self,
        queue: &wgpu::Queue,
        pass: &mut wgpu::RenderPass<'a>,
        shader: &'a WorldShader,
        atlas_bind_group: &'a wgpu::BindGroup,
        crystal_bind_group: Option<&'a wgpu::BindGroup>,
        atlas_columns: i32,
        atlas_rows: i32,
        view: Mat4,
        projection: Mat4,
        light_dir: Vec3,
        atmosphere_color: Vec3,
        atmosphere_distance: f32,
        camera_pos: Vec3,
        time: f32,
        items: &[CDroppedItemRender],
        ambient: f32,
        diffuse: f32,
        rain_blur: f32,
        point_light_count: usize,
        point_light_pos: &[f32],
        point_light_radius: &[f32],
        point_light_color: &[f32],
    ) {
        if items.is_empty() {
            return;
        }

        shader.write_frame_uniforms(
            queue,
            view,
            projection,
            light_dir,
            atmosphere_color,
            atmosphere_distance,
            camera_pos,
            time,
            /* is_opaque */ true,
            ambient,
            diffuse,
            rain_blur,
            point_light_count,
            point_light_pos,
            point_light_radius,
            point_light_color,
        );

        let h = 0.125f32;
        let cols = atlas_columns as f32;
        let rows = atlas_rows as f32;

        let mut pass_counts: [usize; 2] = [0, 0];
        // Проход 0 — тайлы атласа, проход 1 — автономная текстура кристалла
        // с полным UV-прямоугольником (0..1).
        for pass_idx in 0..2 {
            let crystal_pass = pass_idx == 1;
            if crystal_pass && crystal_bind_group.is_none() {
                break;
            }

            self.verts.clear();

            for it in items {
                if !it.visible {
                    continue;
                }
                if (it.block == BlockId::Crystal) != crystal_pass {
                    continue;
                }

                let data = BlockRegistry::get(it.block);

                let (mut top_u, mut top_v, mut side_u, mut side_v, mut bot_u, mut bot_v);
                if crystal_pass {
                    // Полный UV-прямоугольник — текстура целиком.
                    top_u = [0.0, 1.0];
                    top_v = [0.0, 1.0];
                    side_u = [0.0, 1.0];
                    side_v = [0.0, 1.0];
                    bot_u = [0.0, 1.0];
                    bot_v = [0.0, 1.0];
                } else {
                    let uv_rect = |tex: i32| -> ([f32; 2], [f32; 2]) {
                        (
                            [
                                (tex % atlas_columns) as f32 / cols,
                                (tex % atlas_columns + 1) as f32 / cols,
                            ],
                            [
                                (tex / atlas_columns) as f32 / rows,
                                (tex / atlas_columns + 1) as f32 / rows,
                            ],
                        )
                    };
                    let (u, v) = uv_rect(data.top_tex);
                    top_u = u;
                    top_v = v;
                    let (u, v) = uv_rect(data.side_tex);
                    side_u = u;
                    side_v = v;
                    let (u, v) = uv_rect(data.bottom_tex);
                    bot_u = u;
                    bot_v = v;
                }

                let bob = (it.age * 3.0).sin() * 0.06;
                // C#: rot * translation (row-vector) → обратный glam-порядок.
                let rot = Mat4::from_rotation_y(it.age * 2.0);
                let translation = Mat4::from_translation(it.position + Vec3::new(0.0, bob, 0.0));
                let base_model = translation * rot;

                let c = it.count.clamp(1, 64);
                let render_count = 1 + (c - 1) / 10;

                for s in 0..render_count {
                    let model = if s > 0 {
                        let a = s as f32 * 2.399_963_2;
                        let r = 0.05 * (s as f32).sqrt();
                        let offset = Vec3::new(a.cos() * r, s as f32 * 0.02, a.sin() * r);
                        // C#: CreateTranslation(offset) * baseModel → base * T.
                        base_model * Mat4::from_translation(offset)
                    } else {
                        base_model
                    };

                    let start_count = self.verts.len();
                    append_box_verts(
                        &mut self.verts,
                        -h,
                        -h,
                        -h,
                        h * 2.0,
                        h * 2.0,
                        h * 2.0,
                        top_u[0],
                        top_v[0],
                        top_u[1],
                        top_v[1],
                        side_u[0],
                        side_v[0],
                        side_u[1],
                        side_v[1],
                        bot_u[0],
                        bot_v[0],
                        bot_u[1],
                        bot_v[1],
                    );
                    if crystal_pass {
                        for vertex in self.verts[start_count..].chunks_exact_mut(BOX_VERTEX_FLOATS) {
                            vertex[12..14].fill(-1.0);
                        }
                    }
                    bake_model_matrix(&mut self.verts, start_count, model);
                }
            }

            if self.verts.is_empty() {
                continue;
            }

            let needed = std::mem::size_of_val(self.verts.as_slice());
            if needed > self.vertex_caps[pass_idx] {
                self.vertex_caps[pass_idx] = needed.next_power_of_two();
                self.vertex_bufs[pass_idx] = self
                    .device
                    .create_buffer(&wgpu::BufferDescriptor {
                        label: Some("dropped item batch vertices"),
                        size: self.vertex_caps[pass_idx] as u64,
                        usage: wgpu::BufferUsages::VERTEX | wgpu::BufferUsages::COPY_DST,
                        mapped_at_creation: false,
                    });
            }
            queue.write_buffer(
                &self.vertex_bufs[pass_idx],
                0,
                bytemuck::cast_slice(&self.verts),
            );
            pass_counts[pass_idx] = self.verts.len() / BOX_VERTEX_FLOATS;
        }

        let this: &'a Self = &*self;
        for pass_idx in 0..2 {
            if pass_counts[pass_idx] == 0 {
                continue;
            }
            let texture_bind = if pass_idx == 1 {
                crystal_bind_group.unwrap()
            } else {
                atlas_bind_group
            };
            shader.bind_frame_with_texture(pass, texture_bind, &this.vertex_bufs[pass_idx]);
            pass.draw(0..pass_counts[pass_idx] as u32, 0..1);
        }
    }
}
