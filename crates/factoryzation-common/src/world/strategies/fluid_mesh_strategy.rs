use crate::world::block::{self, BlockId};
use crate::world::chunk_mesher;
use crate::world::classifier;
use crate::world::mesh_strategy::default_should_skip_neighbor_face;
use crate::world::mesh_strategy::MeshStrategy;

use crate::world::GetWorldBlock;

/// Жидкостный блок (вода/лава): однослойный, AO по глубине, UV пены.
pub struct FluidMeshStrategy;

static FLUID_MESH_STRATEGY: FluidMeshStrategy = FluidMeshStrategy;

impl FluidMeshStrategy {
    pub fn instance() -> &'static Self {
        &FLUID_MESH_STRATEGY
    }
}

impl MeshStrategy for FluidMeshStrategy {
    fn get_render_size(
        &self,
        block_id: BlockId,
        _get_world_block: GetWorldBlock,
        _wx: i32,
        _wy: i32,
        _wz: i32,
    ) -> (f32, f32, f32) {
        let block_size = block::get_size(block_id);
        (1.0, block_size, 1.0)
    }

    fn get_render_offset(&self, _size_x: f32, _size_y: f32, _size_z: f32) -> (f32, f32, f32) {
        (0.0, 0.0, 0.0)
    }

    fn should_skip_neighbor_face(
        &self,
        neighbor: BlockId,
        face: i32,
        current_axis_size: f32,
        neighbor_axis_size: f32,
        fills_perpendicular: bool,
        size_x: f32,
        size_y: f32,
        size_z: f32,
    ) -> bool {
        if classifier::is_fluid(neighbor) {
            return true;
        }
        default_should_skip_neighbor_face(
            neighbor,
            face,
            current_axis_size,
            neighbor_axis_size,
            fills_perpendicular,
            size_x,
            size_y,
            size_z,
        )
    }

    fn get_vertex_ao(
        &self,
        get_world_block: GetWorldBlock,
        wx: i32,
        wy: i32,
        wz: i32,
        _face: i32,
        _vertex: i32,
        _block_id: BlockId,
    ) -> f32 {
        chunk_mesher::compute_fluid_depth(get_world_block, wx, wy, wz)
    }

    fn get_vertex_uv(
        &self,
        _block_id: BlockId,
        face: i32,
        vertex: i32,
        _u_min: f32,
        _u_max: f32,
        _v_min: f32,
        _v_max: f32,
        _size_x: f32,
        _size_y: f32,
        get_world_block: GetWorldBlock,
        wx: i32,
        wy: i32,
        wz: i32,
    ) -> (f32, f32) {
        if face == 2 {
            let (u, v) = chunk_mesher::compute_fluid_top_face_edge_uv(get_world_block, wx, wy, wz, vertex);
            return (u, v);
        }

        // Side faces use a zeroed UV so the foam shader (which multiplies by
        // fragUV^2) produces no foam here.
        (0.0, 0.0)
    }
}