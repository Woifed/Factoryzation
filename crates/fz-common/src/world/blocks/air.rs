use glam::Vec3;

use crate::world::block::{BlockData, BlockId};

pub fn data() -> BlockData {
    BlockData::new(
        BlockId::Air,
        "Air",
        false,
        true,
        0.0,
        Vec3::ZERO,
        0,
        0,
        0,
        true,
        1.0,
        false,
        false,
    )
}