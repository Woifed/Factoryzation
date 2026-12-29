use std::sync::atomic::{AtomicI32, Ordering};

/// Ordered list of texture file paths that make up the atlas. The index of
/// each entry is its tile index in the atlas, so block definitions can refer
/// to textures by name instead of hard-coded numbers.
pub const TEXTURE_PATHS: [&str; 17] = [
    "Textures/dustone.png",
    "Textures/dirt.png",
    "Textures/wood.png",
    "Textures/grassblocktop.png",
    "Textures/grassblockside.png",
    "Textures/leaves.png",
    "Textures/logtop.png",
    "Textures/sand.png",
    "Textures/doordown.png",
    "Textures/doorup.png",
    "Textures/planks.png",
    "Textures/frame.png",
    "Textures/coalore.png",
    "Textures/copperore.png",
    "Textures/ironore.png",
    "Textures/glass.png",
    "Textures/grassblocksidelayer.png",
];

/// Names of procedurally generated textures appended after the file-based
/// ones. Their tile index is `TEXTURE_PATHS.len()` + offset.
pub const GENERATED_TEXTURE_NAMES: [&str; 2] = ["water", "lava"];

static COLUMNS: AtomicI32 = AtomicI32::new(3);
static ROWS: AtomicI32 = AtomicI32::new(4);

pub fn columns() -> i32 {
    COLUMNS.load(Ordering::Relaxed)
}

pub fn rows() -> i32 {
    ROWS.load(Ordering::Relaxed)
}

pub fn configure(columns: i32, rows: i32) {
    COLUMNS.store(columns, Ordering::Relaxed);
    ROWS.store(rows, Ordering::Relaxed);
}

pub const DUSTONE_TEX: i32 = 0;
pub const DIRT_TEX: i32 = 1;
pub const WOOD_TEX: i32 = 2;
pub const GRASS_TOP_TEX: i32 = 3;
pub const GRASS_SIDE_TEX: i32 = 4;
pub const LEAVES_TEX: i32 = 5;
pub const LOG_TOP_TEX: i32 = 6;
pub const SAND_TEX: i32 = 7;
pub const DOOR_DOWN_TEX: i32 = 8;
pub const DOOR_UP_TEX: i32 = 9;
pub const PLANKS_TEX: i32 = 10;
pub const FRAME_TEX: i32 = 11;
pub const COAL_ORE_TEX: i32 = 12;
pub const COPPER_ORE_TEX: i32 = 13;
pub const IRON_ORE_TEX: i32 = 14;
pub const GLASS_TEX: i32 = 15;
pub const GRASS_SIDE_LAYER_TEX: i32 = 16;

pub const WATER_TEX: i32 = TEXTURE_PATHS.len() as i32 + 0;
pub const LAVA_TEX: i32 = TEXTURE_PATHS.len() as i32 + 1;

/// C#: статический класс `AtlasConfig` — обёртка над константами/функциями
/// выше (размеры атласа живут в атомиках и переиспользуются всеми блоками).
pub struct AtlasConfig;

impl AtlasConfig {
    /// Пути тайлов в порядке их индекса в атласе (для `TextureAtlas::load`).
    pub fn texture_paths() -> Vec<String> {
        TEXTURE_PATHS.iter().map(|s| (*s).to_string()).collect()
    }

    pub fn columns() -> i32 {
        columns()
    }

    pub fn rows() -> i32 {
        rows()
    }

    pub fn configure(columns: i32, rows: i32) {
        configure(columns, rows);
    }
}