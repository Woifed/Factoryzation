use glam::Vec3;

use crate::world::atlas_config::DUSTONE_TEX;
use crate::world::block::{BlockData, BlockId};
use crate::world::hitbox::RockHitbox;
use crate::world::strategies::rock_mesh_strategy::RockMeshStrategy;

pub fn data() -> BlockData {
    let mut data = BlockData::new(
        BlockId::SmallRock6,
        "Small Rock 6px",
        false,
        false,
        2.0,
        Vec3::ONE,
        DUSTONE_TEX,
        DUSTONE_TEX,
        DUSTONE_TEX,
        true,
        0.3,
        true,
        true,
    );
    data.hitbox = RockHitbox::instance();
    data.mesh_strategy = Some(RockMeshStrategy::instance());
    data
}