use glam::Vec3;

use crate::world::atlas_config::DIRT_TEX;
use crate::world::block::{BlockData, BlockId};

pub fn data() -> BlockData {
    BlockData::new(
        BlockId::Dirt,
        "Dirt",
        true,
        false,
        0.75,
        Vec3::ONE,
        DIRT_TEX,
        DIRT_TEX,
        DIRT_TEX,
        true,
        1.0,
        false,
        true,
    )
}