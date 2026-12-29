use glam::Vec3;

use crate::world::block;
use crate::world::block::BlockId;
use crate::world::chunk_mesher;
use crate::world::classifier;
use crate::world::mesh_builder;
use crate::world::mesh_strategy::MeshContext;
use crate::world::mesh_strategy::MeshStrategy;

/// Ветка: центральное тело плюс мостики к соседним веткам/корням.
pub struct BranchMeshStrategy;

static BRANCH_MESH_STRATEGY: BranchMeshStrategy = BranchMeshStrategy;

impl BranchMeshStrategy {
    pub fn instance() -> &'static Self {
        &BRANCH_MESH_STRATEGY
    }
}

impl MeshStrategy for BranchMeshStrategy {
    fn is_solid_neighbor(&self, id: BlockId) -> bool {
        id != BlockId::Air
            && block::is_solid(id)
            && !classifier::is_branch_or_root(id)
    }

    fn generate_mesh(&self, ctx: MeshContext) {
        let block_size = block::get_size(ctx.block_id);
        let conn = mesh_builder::get_branch_connections(ctx.get_world_block, ctx.wx, ctx.wy, ctx.wz);
        let (offset_x, offset_z) = chunk_mesher::get_branch_offset(ctx.wx, ctx.wy, ctx.wz, block_size);

        let hw = block_size * 0.5;
        let cx = 0.5 - hw + offset_x;
        let cz = 0.5 - hw + offset_z;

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
            (Vec3::new(cx, 0.0, cz), Vec3::new(block_size, 0.5 - hw, block_size), conn[3]),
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