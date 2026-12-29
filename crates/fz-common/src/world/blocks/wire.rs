use glam::Vec3;

use crate::world::atlas_config::DUSTONE_TEX;
use crate::world::block::{BlockData, BlockId};
use crate::world::hitbox::WireHitbox;
use crate::world::strategies::wire_mesh_strategy::WireMeshStrategy;

pub fn data() -> BlockData {
    let mut data = BlockData::new(
        BlockId::Wire,
        "Wire",
        false,
        false,
        0.5,
        Vec3::new(0.8, 0.2, 0.1),
        DUSTONE_TEX,
        DUSTONE_TEX,
        DUSTONE_TEX,
        true,
        1.0,
        false,
        true,
    );
    data.hitbox = WireHitbox::instance();
    data.mesh_strategy = Some(WireMeshStrategy::instance());
    data
}