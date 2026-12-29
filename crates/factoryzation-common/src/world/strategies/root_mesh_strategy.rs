use glam::Vec3;

use crate::world::block;
use crate::world::block::BlockId;
use crate::world::chunk_mesher;
use crate::world::classifier;
use crate::world::mesh_builder;
use crate::world::mesh_strategy::MeshContext;
use crate::world::mesh_strategy::MeshStrategy;

/// Корень: центральное тело плюс мостики к соседям, как у веток.
pub struct RootMeshStrategy;

static ROOT_MESH_STRATEGY: RootMeshStrategy = RootMeshStrategy;

impl RootMeshStrategy {
    pub fn instance() -> &'static Self {
        &ROOT_MESH_STRATEGY
    }
}

impl MeshStrategy for RootMeshStrategy {
    fn is_solid_neighbor(&self, id: BlockId) -> bool {
        id != BlockId::Air
            && block::is_solid(id)
            && !classifier::is_branch_or_root(id)
    }

    fn generate_mesh(&self, ctx: MeshContext) {
        let block_size = block::get_size(ctx.block_id);
        let conn = mesh_builder::get_branch_connections(ctx.get_world_block, ctx.wx, ctx.wy, ctx.wz);

        let mut offset_x = 0.5 - block_size * 0.5;
        let mut offset_z = 0.5 - block_size * 0.5;

        if conn[0] {
            offset_x = 0.0;
        } else if conn[1] {
            offset_x = 1.0 - block_size;
        }
        if conn[4] {
            offset_z = 0.0;
        } else if conn[5] {
            offset_z = 1.0 - block_size;
        }

        if conn[3] {
            let below = ctx.get_world_block(ctx.wx, ctx.wy - 1, ctx.wz);
            if classifier::is_root(below) {
                let below_size = block::get_size(below);
                let below_hw = below_size * 0.5;
                let mut below_offset_x = 0.5 - below_hw;
                let mut below_offset_z = 0.5 - below_hw;

                let below_conn: [bool; 6] = [
                    classifier::is_root_like(ctx.get_world_block(ctx.wx + 1, ctx.wy - 1, ctx.wz)),
                    classifier::is_root_like(ctx.get_world_block(ctx.wx - 1, ctx.wy - 1, ctx.wz)),
                    classifier::is_root_like(ctx.get_world_block(ctx.wx, ctx.wy, ctx.wz)),
                    classifier::is_root_like(ctx.get_world_block(ctx.wx, ctx.wy - 2, ctx.wz)),
                    classifier::is_root_like(ctx.get_world_block(ctx.wx, ctx.wy - 1, ctx.wz + 1)),
                    classifier::is_root_like(ctx.get_world_block(ctx.wx, ctx.wy - 1, ctx.wz - 1)),
                ];

                if below_conn[0] {
                    below_offset_x = 0.0;
                } else if below_conn[1] {
                    below_offset_x = 1.0 - below_size;
                }
                if below_conn[4] {
                    below_offset_z = 0.0;
                } else if below_conn[5] {
                    below_offset_z = 1.0 - below_size;
                }

                offset_x = below_offset_x;
                offset_z = below_offset_z;
            }
        }

        let (extra_off_x, extra_off_z) = chunk_mesher::get_branch_offset(ctx.wx, ctx.wy, ctx.wz, block_size);
        let mut cx = offset_x + extra_off_x;
        let mut cz = offset_z + extra_off_z;
        cx = cx.clamp(0.0, 1.0 - block_size);
        cz = cz.clamp(0.0, 1.0 - block_size);

        let center_origin = Vec3::new(cx, 0.0, cz);
        let center_size = Vec3::new(block_size, block_size, block_size);
        let verts = ctx.verts;
        let inds = ctx.inds;
        let center_faces = self.compute_visible_faces(
            ctx.get_world_block, ctx.wx, ctx.wy, ctx.wz, center_origin, center_size,
        );
        if center_faces != mesh_builder::Faces::NONE {
            mesh_builder::add_box_culled(
                verts,
                inds,
                ctx.world_pos + center_origin,
                center_size,
                ctx.world_pos,
                ctx.color,
                ctx.ao,
                &ctx.uv_rects,
                center_faces,
            );
        }

        let bridges: [(Vec3, Vec3, bool); 6] = [
            (Vec3::new(cx + block_size, 0.0, cz), Vec3::new(1.0 - cx - block_size, block_size, block_size), conn[0]),
            (Vec3::new(0.0, 0.0, cz), Vec3::new(cx, block_size, block_size), conn[1]),
            (Vec3::new(cx, block_size, cz), Vec3::new(block_size, 1.0 - block_size, block_size), conn[2]),
            (Vec3::new(cx, 0.0, cz), Vec3::new(block_size, 0.0, block_size), conn[3]),
            (Vec3::new(cx, 0.0, cz + block_size), Vec3::new(block_size, block_size, 1.0 - cz - block_size), conn[4]),
            (Vec3::new(cx, 0.0, 0.0), Vec3::new(block_size, block_size, cz), conn[5]),
        ];

        for (origin, size, active) in bridges {
            if !active {
                continue;
            }
            let faces = self.compute_visible_faces(
                ctx.get_world_block, ctx.wx, ctx.wy, ctx.wz, origin, size,
            );
            if faces != mesh_builder::Faces::NONE {
                mesh_builder::add_box_culled(
                    verts,
                    inds,
                    ctx.world_pos + origin,
                    size,
                    ctx.world_pos,
                    ctx.color,
                    ctx.ao,
                    &ctx.uv_rects,
                    faces,
                );
            }
        }
    }
}