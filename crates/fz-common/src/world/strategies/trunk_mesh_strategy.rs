use crate::world::block;
use crate::world::chunk_mesher;
use crate::world::mesh_builder;
use crate::world::mesh_strategy::MeshContext;
use crate::world::mesh_strategy::MeshStrategy;

/// Ствол/деревo: вертикальная колонна, соединяющаяся с соседними стволами/ветками/корнями.
pub struct TrunkMeshStrategy;

static TRUNK_MESH_STRATEGY: TrunkMeshStrategy = TrunkMeshStrategy;

impl TrunkMeshStrategy {
    pub fn instance() -> &'static Self {
        &TRUNK_MESH_STRATEGY
    }
}

impl MeshStrategy for TrunkMeshStrategy {
    fn generate_mesh(&self, ctx: MeshContext) {
        let block_size = block::get_size(ctx.block_id);
        let tex_idx = block::get_texture_index(ctx.block_id, 0);
        let uv_rect = mesh_builder::get_uv_rect(tex_idx);

        let conn = mesh_builder::get_branch_connections(ctx.get_world_block, ctx.wx, ctx.wy, ctx.wz);
        let (off_x, off_z) = chunk_mesher::get_branch_offset(ctx.wx, ctx.wy, ctx.wz, block_size);
        mesh_builder::trunk_branch(
            ctx.verts, ctx.inds, ctx.world_pos, &conn, block_size, ctx.color, ctx.ao, uv_rect, off_x, off_z,
        );
    }
}