use glam::Vec3;

use crate::world::atlas_config::GLASS_TEX;
use crate::world::block::{BlockData, BlockId};
use crate::world::hitbox::LanternHitbox;

pub fn data() -> BlockData {
    let mut data = BlockData::new(
        BlockId::Lantern,
        "Lantern",
        false,
        true,
        0.2,
        Vec3::ONE,
        GLASS_TEX,
        GLASS_TEX,
        GLASS_TEX,
        true,
        0.5,
        false,
        false,
    );
    data.hitbox = LanternHitbox::instance();
    data
}