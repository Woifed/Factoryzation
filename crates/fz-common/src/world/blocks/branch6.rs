use glam::Vec3;

use crate::world::atlas_config::WOOD_TEX;
use crate::world::block::{BlockData, BlockId};
use crate::world::hitbox::BranchHitbox;
use crate::world::strategies::branch_mesh_strategy::BranchMeshStrategy;

pub fn data() -> BlockData {
    let mut data = BlockData::new(
        BlockId::Branch6,
        "Branch 6px",
        false,
        false,
        2.0,
        Vec3::ONE,
        WOOD_TEX,
        WOOD_TEX,
        WOOD_TEX,
        true,
        0.3,
        true,
        true,
    );
    data.hitbox = BranchHitbox::instance();
    data.mesh_strategy = Some(BranchMeshStrategy::instance());
    data
}