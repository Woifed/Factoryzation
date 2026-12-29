use glam::Vec3;

use crate::world::atlas_config::DUSTONE_TEX;
use crate::world::block::{BlockData, BlockId};

pub fn data() -> BlockData {
    BlockData::new(
        BlockId::Dustone,
        "Dustone",
        true,
        false,
        3.0,
        Vec3::ONE,
        DUSTONE_TEX,
        DUSTONE_TEX,
        DUSTONE_TEX,
        true,
        1.0,
        false,
        true,
    )
}