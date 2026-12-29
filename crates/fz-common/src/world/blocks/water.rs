use glam::Vec3;

use crate::world::atlas_config::WATER_TEX;
use crate::world::block::{BlockData, BlockId};
use crate::world::strategies::fluid_mesh_strategy::FluidMeshStrategy;

pub fn data() -> BlockData {
    let mut data = BlockData::new(
        BlockId::Water,
        "Water",
        false,
        true,
        0.0,
        Vec3::new(0.2, 0.4, 0.9),
        WATER_TEX,
        WATER_TEX,
        WATER_TEX,
        false,
        0.9,
        false,
        false,
    );
    data.mesh_strategy = Some(FluidMeshStrategy::instance());
    data
}