use glam::Vec3;

use crate::world::atlas_config::LAVA_TEX;
use crate::world::block::{BlockData, BlockId};
use crate::world::strategies::fluid_mesh_strategy::FluidMeshStrategy;

pub fn data() -> BlockData {
    let mut data = BlockData::new(
        BlockId::Lava,
        "Lava",
        false,
        true,
        0.0,
        Vec3::new(0.9, 0.35, 0.05),
        LAVA_TEX,
        LAVA_TEX,
        LAVA_TEX,
        false,
        0.9,
        false,
        false,
    );
    data.mesh_strategy = Some(FluidMeshStrategy::instance());
    data
}