use glam::Vec3;

use crate::world::atlas_config::DUSTONE_TEX;
use crate::world::block::{BlockData, BlockId};

pub fn data() -> BlockData {
    BlockData::new(
        BlockId::Assembler,
        "Assembler",
        true,
        false,
        8.0,
        Vec3::new(0.5, 0.5, 0.7),
        DUSTONE_TEX,
        DUSTONE_TEX,
        DUSTONE_TEX,
        true,
        1.0,
        false,
        true,
    )
}