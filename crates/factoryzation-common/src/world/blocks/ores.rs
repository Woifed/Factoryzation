use glam::Vec3;

use crate::world::atlas_config::{COAL_ORE_TEX, COPPER_ORE_TEX, IRON_ORE_TEX};
use crate::world::block::{BlockData, BlockId};

pub fn iron_data() -> BlockData {
    BlockData::new(
        BlockId::IronOre,
        "Iron Ore",
        true,
        false,
        4.0,
        Vec3::ONE,
        IRON_ORE_TEX,
        IRON_ORE_TEX,
        IRON_ORE_TEX,
        true,
        1.0,
        false,
        true,
    )
}

pub fn coal_data() -> BlockData {
    BlockData::new(
        BlockId::CoalOre,
        "Coal Ore",
        true,
        false,
        3.5,
        Vec3::ONE,
        COAL_ORE_TEX,
        COAL_ORE_TEX,
        COAL_ORE_TEX,
        true,
        1.0,
        false,
        true,
    )
}

pub fn copper_data() -> BlockData {
    BlockData::new(
        BlockId::CopperOre,
        "Copper Ore",
        true,
        false,
        3.8,
        Vec3::ONE,
        COPPER_ORE_TEX,
        COPPER_ORE_TEX,
        COPPER_ORE_TEX,
        true,
        1.0,
        false,
        true,
    )
}