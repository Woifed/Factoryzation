use glam::Vec3;

use crate::world::atlas_config::GLASS_TEX;
use crate::world::block::{BlockData, BlockId};
use crate::world::strategies::glass_mesh_strategy::GlassMeshStrategy;

pub fn data() -> BlockData {
    let mut data = BlockData::new(
        BlockId::Glass,
        "Glass",
        false,
        true,
        0.5,
        Vec3::ONE,
        GLASS_TEX,
        GLASS_TEX,
        GLASS_TEX,
        true,
        1.0,
        false,
        true,
    );
    data.mesh_strategy = Some(GlassMeshStrategy::instance());
    data
}