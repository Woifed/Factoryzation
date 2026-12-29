use glam::Vec3;

use crate::world::block;
use crate::world::block::BlockId;
use crate::world::chunk_mesher;
use crate::world::classifier;
use crate::world::mesh_builder;
use crate::world::mesh_strategy::MeshContext;
use crate::world::mesh_strategy::MeshStrategy;

/// Камень: один сгруппированный.box со случайным офсетом/размером.
pub struct RockMeshStrategy;

static ROCK_MESH_STRATEGY: RockMeshStrategy = RockMeshStrategy;

impl RockMeshStrategy {
    pub fn instance() -> &'static Self {
        &ROCK_MESH_STRATEGY
    }
}

impl MeshStrategy for RockMeshStrategy {
    fn is_solid_neighbor(&self, id: BlockId) -> bool {
        id != BlockId::Air && block::is_solid(id) && !classifier::is_rock(id)
    }

    fn generate_mesh(&self, ctx: MeshContext) {
        let block_size = block::get_size(ctx.block_id);

        let (offset_x, offset_z, size_x, size_y, size_z) =
            chunk_mesher::get_rock_offset(ctx.wx, ctx.wy, ctx.wz, block_size);
        let cx = (0.5 - size_x * 0.5 + offset_x).clamp(0.0, 1.0 - size_x);
        let cz = (0.5 - size_z * 0.5 + offset_z).clamp(0.0, 1.0 - size_z);

        let origin = Vec3::new(cx, 0.0, cz);
        let size = Vec3::new(size_x, size_y, size_z);
        let faces = self.compute_visible_faces(
            ctx.get_world_block, ctx.wx, ctx.wy, ctx.wz, origin, size,
        );
        if faces != mesh_builder::Faces::NONE {
            mesh_builder::add_box_culled(
                ctx.verts,
                ctx.inds,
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