use glam::Vec3;

use crate::world::atlas_config::DUSTONE_TEX;
use crate::world::block::{BlockData, BlockId};

pub fn data() -> BlockData {
    BlockData::new(
        BlockId::FactoryBlock,
        "Factory Block",
        true,
        false,
        5.0,
        Vec3::new(0.6, 0.6, 0.65),
        DUSTONE_TEX,
        DUSTONE_TEX,
        DUSTONE_TEX,
        true,
        1.0,
        false,
        true,
    )
}