use glam::Vec3;

use crate::world::atlas_config::WOOD_TEX;
use crate::world::block::{BlockData, BlockId};
use crate::world::strategies::trunk_mesh_strategy::TrunkMeshStrategy;

pub fn data() -> BlockData {
    let mut data = BlockData::new(
        BlockId::Wood,
        "Wood",
        true,
        false,
        2.0,
        Vec3::ONE,
        WOOD_TEX,
        WOOD_TEX,
        WOOD_TEX,
        true,
        1.0,
        false,
        true,
    );
    data.mesh_strategy = Some(TrunkMeshStrategy::instance());
    data
}