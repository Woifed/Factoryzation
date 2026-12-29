use glam::Vec3;

use crate::world::atlas_config::LEAVES_TEX;
use crate::world::block::{BlockData, BlockId};

pub fn data() -> BlockData {
    BlockData::new(
        BlockId::Sapling,
        "Sapling",
        false,
        true,
        0.1,
        Vec3::new(0.4, 0.6, 0.2),
        LEAVES_TEX,
        LEAVES_TEX,
        LEAVES_TEX,
        false,
        0.15,
        false,
        true,
    )
}