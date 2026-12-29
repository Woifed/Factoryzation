pub mod air;
pub mod assembler;
pub mod branch;
pub mod branch4;
pub mod branch6;
pub mod branch8;
pub mod conveyor_belt;
pub mod crystal;
pub mod dirt;
pub mod door_down;
pub mod door_up;
pub mod dustone;
pub mod factory_block;
pub mod frame;
pub mod glass;
pub mod grass_block;
pub mod horizontal_plate;
pub mod lantern;
pub mod lava;
pub mod leaves;
pub mod ores;
pub mod root;
pub mod root4;
pub mod root6;
pub mod root8;
pub mod sapling;
pub mod sand;
pub mod small_rock6;
pub mod stair;
pub mod trunk10;
pub mod trunk12;
pub mod trunk14;
pub mod trunk16;
pub mod trunk4;
pub mod trunk8;
pub mod vertical_plate;
pub mod water;
pub mod wire;
pub mod wood;

use crate::world::block::BlockData;

/// Явный реестр всех определений блоков. Новый блок обязан быть добавлен
/// сюда — явный список контролирует полноту лучше, чем рефлексивное
/// сканирование сборок, которое молча пропускало бы определения.
pub fn all_blocks() -> Vec<BlockData> {
    vec![
        air::data(),
        dustone::data(),
        dirt::data(),
        grass_block::data(),
        wood::data(),
        leaves::data(),
        sand::data(),
        water::data(),
        ores::iron_data(),
        ores::coal_data(),
        ores::copper_data(),
        factory_block::data(),
        conveyor_belt::data(),
        assembler::data(),
        glass::data(),
        branch::data(),
        sapling::data(),
        trunk16::data(),
        trunk14::data(),
        trunk12::data(),
        trunk10::data(),
        trunk8::data(),
        trunk4::data(),
        branch8::data(),
        branch6::data(),
        branch4::data(),
        stair::data(),
        horizontal_plate::data(),
        vertical_plate::data(),
        wire::data(),
        root::data(),
        root8::data(),
        root6::data(),
        root4::data(),
        door_down::data(),
        door_up::data(),
        frame::data(),
        lava::data(),
        small_rock6::data(),
        lantern::data(),
        crystal::data(),
    ]
}