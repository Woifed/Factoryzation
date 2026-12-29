use glam::Vec3;

use crate::world::atlas_config::FRAME_TEX;
use crate::world::block::{BlockData, BlockId};
use crate::world::hitbox::VerticalPlateHitbox;
use crate::world::mesh_builder::PlateAxis;
use crate::world::strategies::plate_mesh_strategy::PlateMeshStrategy;

pub fn data() -> BlockData {
    let mut data = BlockData::new(
        BlockId::VerticalPlate,
        "Vert. Plate",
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
    data.hitbox = VerticalPlateHitbox::instance();
    data.mesh_strategy = Some(PlateMeshStrategy::new(PlateAxis::VerticalX, 0.5));
    data
}