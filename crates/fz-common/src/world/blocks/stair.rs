use glam::Vec3;

use crate::world::atlas_config::FRAME_TEX;
use crate::world::block::{BlockData, BlockId};
use crate::world::hitbox::StairHitbox;
use crate::world::strategies::stair_mesh_strategy::StairMeshStrategy;

pub fn data() -> BlockData {
    let mut data = BlockData::new(
        BlockId::Stair,
        "Stair",
        false,
        false,
        1.5,
        Vec3::ONE,
        FRAME_TEX,
        FRAME_TEX,
        FRAME_TEX,
        true,
        1.0,
        false,
        true,
    );
    data.hitbox = StairHitbox::instance();
    data.mesh_strategy = Some(StairMeshStrategy::instance());
    data
}