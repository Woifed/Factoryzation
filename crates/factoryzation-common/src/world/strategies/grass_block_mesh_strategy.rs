use glam::Vec2;
use glam::Vec3;

use crate::world::atlas_config;
use crate::world::chunk_mesher;
use crate::world::classifier;
use crate::world::mesh_builder;
use crate::world::mesh_strategy::MeshContext;
use crate::world::mesh_strategy::MeshStrategy;
use crate::world::vertex::Vertex;

/// Меш блока травы: земля (низ), grassblockside (бока), grassblocktop (верх).
/// Боковые лица через UV2 смешивают оверлей grassblocksidelayer во фрагментном шейдере.
pub struct GrassBlockMeshStrategy;

static GRASS_BLOCK_MESH_STRATEGY: GrassBlockMeshStrategy = GrassBlockMeshStrategy;

impl GrassBlockMeshStrategy {
    pub fn instance() -> &'static Self {
        &GRASS_BLOCK_MESH_STRATEGY
    }
}

impl MeshStrategy for GrassBlockMeshStrategy {
    fn generate_mesh(&self, ctx: MeshContext) {
        let (size_x, size_y, size_z) =
            self.get_render_size(ctx.block_id, ctx.get_world_block, ctx.wx, ctx.wy, ctx.wz);
        let (offset_x, offset_y, offset_z) = self.get_render_offset(size_x, size_y, size_z);

        let layer_rect = mesh_builder::get_uv_rect(atlas_config::GRASS_SIDE_LAYER_TEX);

        for face in 0..6 {
            let (nx, ny, nz) = chunk_mesher::NEIGHBOR_OFFSETS[face as usize];
            let neighbor = ctx.get_world_block(ctx.wx + nx, ctx.wy + ny, ctx.wz + nz);

            let current_axis_size = match face {
                0 | 1 => size_x,
                2 | 3 => size_y,
                _ => size_z,
            };
            let neighbor_axis_size = classifier::get_axis_size(neighbor, face);
            let fills_perpendicular = if face == 0 || face == 1 {
                size_y >= 1.0 && size_z >= 1.0
            } else if face == 2 || face == 3 {
                size_x >= 1.0 && size_z >= 1.0
            } else {
                size_x >= 1.0 && size_y >= 1.0
            };

            if self.should_skip_neighbor_face(
                neighbor,
                face,
                current_axis_size,
                neighbor_axis_size,
                fills_perpendicular,
                size_x,
                size_y,
                size_z,
            ) {
                continue;
            }

            let face_verts = chunk_mesher::FACE_VERTICES[face as usize];
            let normal = chunk_mesher::FACE_NORMALS[face as usize];
            let rect = ctx.uv_rects[face as usize];

            let is_top = face == 2;
            let is_bottom = face == 3;
            let is_side = !is_top && !is_bottom;

            let base_index = ctx.verts.len() as u32;
            for v in 0..4 {
                let v_ao = self.get_vertex_ao(
                    ctx.get_world_block, ctx.wx, ctx.wy, ctx.wz, face, v, ctx.block_id,
                );
                let (uv_u, uv_v) = self.get_vertex_uv(
                    ctx.block_id,
                    face,
                    v,
                    rect.x,
                    rect.z,
                    rect.y,
                    rect.w,
                    size_x,
                    size_y,
                    ctx.get_world_block,
                    ctx.wx,
                    ctx.wy,
                    ctx.wz,
                );

                let scaled_vert = Vec3::new(
                    offset_x + face_verts[v as usize].x * size_x,
                    offset_y + face_verts[v as usize].y * size_y,
                    offset_z + face_verts[v as usize].z * size_z,
                );

                let mut uv2 = Vec2::ZERO;
                if is_side {
                    let (lu, lv) = self.get_vertex_uv(
                        ctx.block_id,
                        face,
                        v,
                        layer_rect.x,
                        layer_rect.z,
                        layer_rect.y,
                        layer_rect.w,
                        size_x,
                        size_y,
                        ctx.get_world_block,
                        ctx.wx,
                        ctx.wy,
                        ctx.wz,
                    );
                    uv2 = Vec2::new(lu, lv);
                }

                let face_color = if is_bottom { Vec3::ONE } else { ctx.color };
                ctx.verts.push(Vertex::new_with_uv2(
                    ctx.world_pos + scaled_vert,
                    normal,
                    face_color,
                    v_ao,
                    Vec2::new(uv_u, uv_v),
                    uv2,
                ));
            }

            ctx.inds.push(base_index);
            ctx.inds.push(base_index + 1);
            ctx.inds.push(base_index + 3);
            ctx.inds.push(base_index + 1);
            ctx.inds.push(base_index + 2);
            ctx.inds.push(base_index + 3);
        }
    }
}