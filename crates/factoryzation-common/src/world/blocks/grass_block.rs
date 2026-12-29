use glam::Vec3;

use crate::world::atlas_config::{DIRT_TEX, GRASS_SIDE_TEX, GRASS_TOP_TEX};
use crate::world::block::{BlockData, BlockId};
use crate::world::strategies::grass_block_mesh_strategy::GrassBlockMeshStrategy;

const GRASS_TOP_COLOR: Vec3 = Vec3::new(1.0, 0.776, 0.451);

pub fn data() -> BlockData {
    let mut data = BlockData::new(
        BlockId::Grass,
        "Grass",
        true,
        false,
        0.9,
        GRASS_TOP_COLOR,
        GRASS_TOP_TEX,
        GRASS_SIDE_TEX,
        DIRT_TEX,
        true,
        1.0,
        false,
        true,
    );
    data.mesh_strategy = Some(GrassBlockMeshStrategy::instance());
    data
}