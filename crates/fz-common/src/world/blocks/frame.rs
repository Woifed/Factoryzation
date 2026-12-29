use glam::Vec3;

use crate::world::atlas_config::FRAME_TEX;
use crate::world::block::{BlockData, BlockId};
use crate::world::strategies::frame_mesh_strategy::FrameMeshStrategy;

pub fn data() -> BlockData {
    let mut data = BlockData::new(
        BlockId::Frame,
        "Frame",
        true,
        true,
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
    data.mesh_strategy = Some(FrameMeshStrategy::instance());
    data
}