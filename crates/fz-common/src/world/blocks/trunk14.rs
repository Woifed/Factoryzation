use glam::Vec3;

use crate::world::atlas_config::WOOD_TEX;
use crate::world::block::{BlockData, BlockId};
use crate::world::hitbox::CenteredColumnHitbox;
use crate::world::strategies::trunk_mesh_strategy::TrunkMeshStrategy;

pub fn data() -> BlockData {
    let mut data = BlockData::new(
        BlockId::Trunk14,
        "Trunk 14px",
        false,
        false,
        2.0,
        Vec3::ONE,
        WOOD_TEX,
        WOOD_TEX,
        WOOD_TEX,
        true,
        0.875,
        true,
        true,
    );
    data.hitbox = CenteredColumnHitbox::new(0.875, 1.0);
    data.mesh_strategy = Some(TrunkMeshStrategy::instance());
    data
}