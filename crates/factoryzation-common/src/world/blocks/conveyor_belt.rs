use glam::Vec3;

use crate::world::atlas_config::DIRT_TEX;
use crate::world::block::{BlockData, BlockId};

pub fn data() -> BlockData {
    BlockData::new(
        BlockId::ConveyorBelt,
        "Conveyor Belt",
        true,
        false,
        2.5,
        Vec3::new(0.4, 0.4, 0.1),
        DIRT_TEX,
        DIRT_TEX,
        DIRT_TEX,
        true,
        1.0,
        false,
        true,
    )
}