use glam::Vec3;

use crate::world::atlas_config::FRAME_TEX;
use crate::world::block::{BlockData, BlockId};
use crate::world::hitbox::WedgeHitbox;
use crate::world::strategies::wedge_mesh_strategy::WedgeMeshStrategy;

pub fn data() -> BlockData {
    let mut data = BlockData::new(
        BlockId::Wedge,
        "Wedge",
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
    data.hitbox = WedgeHitbox::instance();
    data.mesh_strategy = Some(WedgeMeshStrategy::instance());
    data
}
