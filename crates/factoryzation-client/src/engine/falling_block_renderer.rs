use std::sync::Arc;

use glam::{Mat4, Quat, Vec3};

use factoryzation_common::world::{BlockClassifier, BlockRegistry};

use crate::engine::mesh_builder::{append_box_verts, append_box_verts_tiled, bake_model_matrix};

use super::world_shader::WorldShader;

/// Падающий блок: общий тип с игровой логикой (`FallingTreeManager`),
/// рендер читает только block/position/rotation/connections.
pub type FallingBlockRender = factoryzation_game::world::FallingBlock;

/// Рендер падающих блоков (аналог `FallingBlockRenderer` из C#): каждый
/// кадр заново запекает кубы (с поворотом от кватерниона) в общий
/// вершинный буфер и рисует одним draw через world-шейдер.
pub struct FallingBlockRenderer {
    device: Arc<wgpu::Device>,
    vertex_buf: wgpu::Buffer,
    vertex_capacity: usize,
    verts: Vec<f32>,
}

impl FallingBlockRenderer {
    pub fn new(device: &Arc<wgpu::Device>, queue: &wgpu::Queue) -> Self {
        let vertex_buf = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("falling block vertices"),
            size: 1,
            usage: wgpu::BufferUsages::VERTEX | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        let _ = queue;
        Self {
            device: Arc::clone(device),
            vertex_buf,
            vertex_capacity: 0,
            verts: Vec::with_capacity(1024),
        }
    }

    #[allow(clippy::too_many_arguments)]
    pub fn render<'a>(
        &'a mut self,
        queue: &wgpu::Queue,
        pass: &mut wgpu::RenderPass<'a>,
        shader: &'a WorldShader,
        atlas_columns: i32,
        atlas_rows: i32,
        view: Mat4,
        projection: Mat4,
        light_dir: Vec3,
        atmosphere_color: Vec3,
        atmosphere_distance: f32,
        camera_pos: Vec3,
        time: f32,
        blocks: &[FallingBlockRender],
        ambient: f32,
        diffuse: f32,
        rain_blur: f32,
        point_light_count: usize,
        point_light_pos: &[f32],
        point_light_radius: &[f32],
        point_light_color: &[f32],
    ) {
        if blocks.is_empty() {
            return;
        }

        // Все uniform'ы world-шейдера — одна запись перед pass'ом.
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

        self.verts.clear();

        for fb in blocks {
            let data = BlockRegistry::get(fb.block);

            let (top_tex, side_tex, bottom_tex) = (data.top_tex, data.side_tex, data.bottom_tex);
            let cols = atlas_columns as f32;
            let rows = atlas_rows as f32;

            let uv_rect = |tex: i32| -> [f32; 4] {
                let u_min = (tex % atlas_columns) as f32 / cols;
                let u_max = (tex % atlas_columns + 1) as f32 / cols;
                let v_min = (tex / atlas_columns) as f32 / rows;
                let v_max = (tex / atlas_columns + 1) as f32 / rows;
                [u_min, v_min, u_max, v_max]
            };
            let [top_u_min, top_v_min, top_u_max, top_v_max] = uv_rect(top_tex);
            let [side_u_min, side_v_min, side_u_max, side_v_max] = uv_rect(side_tex);
            let [bot_u_min, bot_v_min, bot_u_max, bot_v_max] = uv_rect(bottom_tex);

            // C#: rot * translation (row-vector) → обратный glam-порядок.
            let rot = Mat4::from_quat(fb.rotation);
            let translation = Mat4::from_translation(fb.position - Vec3::splat(0.5));
            let model = translation * rot;

            let sz = data.size;
            let o = (1.0 - sz) / 2.0;
            let is_trunk = BlockClassifier::is_trunk(fb.block);
            let (y_bot, y_top) = if is_trunk {
                (0.0, 1.0)
            } else {
                (o, o + sz)
            };

            let start_count = self.verts.len();

            if is_trunk && fb.connections.is_some() {
                let conn = fb.connections.as_ref().unwrap();
                let hw = sz * 0.5;
                let cx = 0.5 - hw;
                let cz = 0.5 - hw;

                append_box_verts_tiled(
                    &mut self.verts,
                    cx,
                    0.0,
                    cz,
                    sz,
                    1.0,
                    sz,
                    side_u_min,
                    side_v_min,
                    side_u_max,
                    side_v_max,
                );

                if conn[0] {
                    append_box_verts_tiled(
                        &mut self.verts,
                        cx + sz,
                        0.0,
                        cz,
                        1.0 - cx - sz,
                        sz,
                        sz,
                        side_u_min,
                        side_v_min,
                        side_u_max,
                        side_v_max,
                    );
                }
                if conn[1] {
                    append_box_verts_tiled(
                        &mut self.verts,
                        0.0,
                        0.0,
                        cz,
                        cx,
                        sz,
                        sz,
                        side_u_min,
                        side_v_min,
                        side_u_max,
                        side_v_max,
                    );
                }
                if conn[2] {
                    append_box_verts_tiled(
                        &mut self.verts,
                        cx,
                        0.5 + hw,
                        cz,
                        sz,
                        0.5 - hw,
                        sz,
                        side_u_min,
                        side_v_min,
                        side_u_max,
                        side_v_max,
                    );
                }
                if conn[3] {
                    append_box_verts_tiled(
                        &mut self.verts,
                        cx,
                        0.0,
                        cz,
                        sz,
                        0.5 - hw,
                        sz,
                        side_u_min,
                        side_v_min,
                        side_u_max,
                        side_v_max,
                    );
                }
                if conn[4] {
                    append_box_verts_tiled(
                        &mut self.verts,
                        cx,
                        0.0,
                        cz + sz,
                        sz,
                        sz,
                        1.0 - cz - sz,
                        side_u_min,
                        side_v_min,
                        side_u_max,
                        side_v_max,
                    );
                }
                if conn[5] {
                    append_box_verts_tiled(
                        &mut self.verts,
                        cx,
                        0.0,
                        0.0,
                        sz,
                        sz,
                        cz,
                        side_u_min,
                        side_v_min,
                        side_u_max,
                        side_v_max,
                    );
                }
            } else if BlockClassifier::is_branch(fb.block) && fb.connections.is_some() {
                let conn = fb.connections.as_ref().unwrap();
                let hw = sz * 0.5;
                let cx = 0.5 - hw;
                let cz = 0.5 - hw;

                append_box_verts_tiled(
                    &mut self.verts,
                    cx,
                    0.0,
                    cz,
                    sz,
                    sz,
                    sz,
                    side_u_min,
                    side_v_min,
                    side_u_max,
                    side_v_max,
                );

                if conn[0] {
                    append_box_verts_tiled(
                        &mut self.verts,
                        cx + sz,
                        0.0,
                        cz,
                        1.0 - cx - sz,
                        sz,
                        sz,
                        side_u_min,
                        side_v_min,
                        side_u_max,
                        side_v_max,
                    );
                }
                if conn[1] {
                    append_box_verts_tiled(
                        &mut self.verts,
                        0.0,
                        0.0,
                        cz,
                        cx,
                        sz,
                        sz,
                        side_u_min,
                        side_v_min,
                        side_u_max,
                        side_v_max,
                    );
                }
                if conn[2] {
                    append_box_verts_tiled(
                        &mut self.verts,
                        cx,
                        sz,
                        cz,
                        sz,
                        1.0 - sz,
                        sz,
                        side_u_min,
                        side_v_min,
                        side_u_max,
                        side_v_max,
                    );
                }
                if conn[3] {
                    append_box_verts_tiled(
                        &mut self.verts,
                        cx,
                        0.0,
                        cz,
                        sz,
                        0.5 - hw,
                        sz,
                        side_u_min,
                        side_v_min,
                        side_u_max,
                        side_v_max,
                    );
                }
                if conn[4] {
                    append_box_verts_tiled(
                        &mut self.verts,
                        cx,
                        0.0,
                        cz + sz,
                        sz,
                        sz,
                        1.0 - cz - sz,
                        side_u_min,
                        side_v_min,
                        side_u_max,
                        side_v_max,
                    );
                }
                if conn[5] {
                    append_box_verts_tiled(
                        &mut self.verts,
                        cx,
                        0.0,
                        0.0,
                        sz,
                        sz,
                        cz,
                        side_u_min,
                        side_v_min,
                        side_u_max,
                        side_v_max,
                    );
                }
            } else {
                append_box_verts(
                    &mut self.verts,
                    o,
                    y_bot,
                    o,
                    sz,
                    y_top - y_bot,
                    sz,
                    top_u_min,
                    top_v_min,
                    top_u_max,
                    top_v_max,
                    side_u_min,
                    side_v_min,
                    side_u_max,
                    side_v_max,
                    bot_u_min,
                    bot_v_min,
                    bot_u_max,
                    bot_v_max,
                );
            }

            bake_model_matrix(&mut self.verts, start_count, model);
        }

        if self.verts.is_empty() {
            return;
        }

        let needed = std::mem::size_of_val(self.verts.as_slice());
        if needed > self.vertex_capacity {
            self.vertex_capacity = needed.next_power_of_two();
            self.vertex_buf = self
                .device
                .create_buffer(&wgpu::BufferDescriptor {
                    label: Some("falling block vertices"),
                    size: self.vertex_capacity as u64,
                    usage: wgpu::BufferUsages::VERTEX | wgpu::BufferUsages::COPY_DST,
                    mapped_at_creation: false,
                });
        }
        queue.write_buffer(&self.vertex_buf, 0, bytemuck::cast_slice(&self.verts));

        // C#: DrawArrays(Triangles, 0, verts/12) — по12 f32 на вершину.
        let this: &'a Self = &*self;
        shader.bind_frame(pass, &this.vertex_buf);
        pass.draw(0..(this.verts.len() / crate::engine::mesh_builder::BOX_VERTEX_FLOATS) as u32, 0..1);
    }
}
