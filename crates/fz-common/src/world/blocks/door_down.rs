use glam::Vec3;

use crate::world::atlas_config::DOOR_DOWN_TEX;
use crate::world::block::{BlockData, BlockId};
use crate::world::hitbox::DoorHitbox;
use crate::world::strategies::door_mesh_strategy::DoorMeshStrategy;

pub fn data() -> BlockData {
    let mut data = BlockData::new(
        BlockId::DoorDown,
        "Door Down",
        false,
        true,
        1.5,
        Vec3::ONE,
        DOOR_DOWN_TEX,
        DOOR_DOWN_TEX,
        DOOR_DOWN_TEX,
        true,
        1.0,
        false,
        true,
    );
    data.hitbox = DoorHitbox::instance();
    data.mesh_strategy = Some(DoorMeshStrategy::instance());
    data
}