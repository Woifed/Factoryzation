use glam::Vec3;

use crate::world::atlas_config::LEAVES_TEX;
use crate::world::block::{BlockData, BlockId};

pub fn data() -> BlockData {
    BlockData::new(
        BlockId::Leaves,
        "Leaves",
        false,
        true,
        0.3,
        Vec3::ONE,
        LEAVES_TEX,
        LEAVES_TEX,
        LEAVES_TEX,
        true,
        1.0,
        false,
        true,
    )
}