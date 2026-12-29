use glam::Vec3;

use crate::world::atlas_config::WOOD_TEX;
use crate::world::block::{BlockData, BlockId};
use crate::world::hitbox::RootHitbox;
use crate::world::strategies::root_mesh_strategy::RootMeshStrategy;

pub fn data() -> BlockData {
    let mut data = BlockData::new(
        BlockId::Root4,
        "Root 4px",
        false,
        false,
        2.0,
        Vec3::ONE,
        WOOD_TEX,
        WOOD_TEX,
        WOOD_TEX,
        true,
        0.2,
        true,
        true,
    );
    data.hitbox = RootHitbox::instance();
    data.mesh_strategy = Some(RootMeshStrategy::instance());
    data
}