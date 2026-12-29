use glam::Vec3;

use crate::world::atlas_config::FRAME_TEX;
use crate::world::block::{BlockData, BlockId};
use crate::world::hitbox::HorizontalPlateHitbox;
use crate::world::mesh_builder::PlateAxis;
use crate::world::strategies::plate_mesh_strategy::PlateMeshStrategy;

pub fn data() -> BlockData {
    let mut data = BlockData::new(
        BlockId::HorizontalPlate,
        "Horiz. Plate",
        false,
        false,
        1.0,
        Vec3::ONE,
        FRAME_TEX,
        FRAME_TEX,
        FRAME_TEX,
        true,
        1.0,
        false,
        true,
    );
    data.hitbox = HorizontalPlateHitbox::instance();
    data.mesh_strategy = Some(PlateMeshStrategy::new(PlateAxis::Horizontal, 0.5));
    data
}