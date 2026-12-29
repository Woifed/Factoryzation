use glam::Vec3;

use crate::world::atlas_config::SAND_TEX;
use crate::world::block::{BlockData, BlockId};

pub fn data() -> BlockData {
    BlockData::new(
        BlockId::Sand,
        "Sand",
        true,
        false,
        0.5,
        Vec3::ONE,
        SAND_TEX,
        SAND_TEX,
        SAND_TEX,
        true,
        1.0,
        false,
        true,
    )
}