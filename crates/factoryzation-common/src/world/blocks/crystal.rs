use glam::Vec3;

use crate::world::block::{BlockData, BlockId};
use crate::world::hitbox::CrystalHitbox;
use crate::world::strategies::crystal_mesh_strategy::CrystalMeshStrategy;

pub fn data() -> BlockData {
    let mut data = BlockData::new(
        BlockId::Crystal,
        "Crystal",
        false,
        true,
        0.45,
        Vec3::ONE,
        0,
        0,
        0,
        true,
        1.0,
        false,
        false,
    );
    data.hitbox = CrystalHitbox::instance();
    data.mesh_strategy = Some(CrystalMeshStrategy::instance());
    data
}