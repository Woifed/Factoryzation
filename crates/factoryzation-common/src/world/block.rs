use std::sync::LazyLock;

use glam::Vec3;
use serde::{Deserialize, Serialize};

use crate::world::hitbox::{BlockHitbox, FullBlockHitbox};
use crate::world::mesh_strategy::MeshStrategy;

#[derive(Clone, Copy, PartialEq, Eq, Hash, Debug, Default, Serialize, Deserialize)]
#[repr(u16)]
pub enum BlockId {
    #[default]
    Air = 0,
    Dustone = 1,
    Dirt = 2,
    Grass = 3,
    Wood = 4,
    Leaves = 5,
    Sand = 6,
    Water = 7,
    IronOre = 8,
    CoalOre = 9,
    CopperOre = 10,
    FactoryBlock = 11,
    ConveyorBelt = 12,
    Assembler = 13,
    Glass = 15,
    Branch = 16,
    Sapling = 17,
    Trunk16 = 18,
    Trunk14 = 19,
    Trunk12 = 20,
    Trunk10 = 21,
    Trunk8 = 22,
    Trunk4 = 23,
    Branch8 = 24,
    Branch6 = 25,
    Branch4 = 26,
    Stair = 27,
    HorizontalPlate = 28,
    VerticalPlate = 29,
    Wire = 30,
    Root = 31,
    Root8 = 32,
    Root6 = 33,
    Root4 = 34,
    // TODO: Добавить Мультиблоки, чтобы не было DoorUp и DoorDown, а только один тип блока, Door.
    DoorDown = 35,
    DoorUp = 36,
    Frame = 37,
    Lava = 41,
    SmallRock6 = 42,
    Lantern = 43,
    Crystal = 44,
}

impl TryFrom<i32> for BlockId {
    type Error = ();

    fn try_from(value: i32) -> Result<Self, Self::Error> {
        if value < 0 || value > u16::MAX as i32 {
            return Err(());
        }
        Self::from_u16(value as u16).ok_or(())
    }
}

impl BlockId {
    pub const fn as_u16(self) -> u16 {
        self as u16
    }

    pub fn from_u16(value: u16) -> Option<Self> {
        match value {
            0 => Some(Self::Air),
            1 => Some(Self::Dustone),
            2 => Some(Self::Dirt),
            3 => Some(Self::Grass),
            4 => Some(Self::Wood),
            5 => Some(Self::Leaves),
            6 => Some(Self::Sand),
            7 => Some(Self::Water),
            8 => Some(Self::IronOre),
            9 => Some(Self::CoalOre),
            10 => Some(Self::CopperOre),
            11 => Some(Self::FactoryBlock),
            12 => Some(Self::ConveyorBelt),
            13 => Some(Self::Assembler),
            15 => Some(Self::Glass),
            16 => Some(Self::Branch),
            17 => Some(Self::Sapling),
            18 => Some(Self::Trunk16),
            19 => Some(Self::Trunk14),
            20 => Some(Self::Trunk12),
            21 => Some(Self::Trunk10),
            22 => Some(Self::Trunk8),
            23 => Some(Self::Trunk4),
            24 => Some(Self::Branch8),
            25 => Some(Self::Branch6),
            26 => Some(Self::Branch4),
            27 => Some(Self::Stair),
            28 => Some(Self::HorizontalPlate),
            29 => Some(Self::VerticalPlate),
            30 => Some(Self::Wire),
            31 => Some(Self::Root),
            32 => Some(Self::Root8),
            33 => Some(Self::Root6),
            34 => Some(Self::Root4),
            35 => Some(Self::DoorDown),
            36 => Some(Self::DoorUp),
            37 => Some(Self::Frame),
            41 => Some(Self::Lava),
            42 => Some(Self::SmallRock6),
            43 => Some(Self::Lantern),
            44 => Some(Self::Crystal),
            _ => None,
        }
    }
}
#[derive(Clone)]
pub struct BlockData {
    pub id: BlockId,
    pub name: &'static str,
    pub is_solid: bool,
    pub has_collision: bool,
    pub is_transparent: bool,
    pub is_breakable: bool,
    pub mining_time: f32,
    pub color: Vec3,
    pub top_tex: i32,
    pub side_tex: i32,
    pub bottom_tex: i32,
    pub size: f32,
    pub scale_width_only: bool,
    pub hitbox: &'static dyn BlockHitbox,
    pub mesh_strategy: Option<&'static dyn MeshStrategy>,
}

impl BlockData {
    #[allow(clippy::too_many_arguments)]
    pub fn new(
        id: BlockId,
        name: &'static str,
        is_solid: bool,
        is_transparent: bool,
        mining_time: f32,
        color: Vec3,
        top_tex: i32,
        side_tex: i32,
        bottom_tex: i32,
        is_breakable: bool,
        size: f32,
        scale_width_only: bool,
        has_collision: bool,
    ) -> Self {
        Self {
            id,
            name,
            is_solid,
            has_collision,
            is_transparent,
            is_breakable,
            mining_time,
            color,
            top_tex,
            side_tex,
            bottom_tex,
            size,
            scale_width_only,
            hitbox: FullBlockHitbox::instance(),
            mesh_strategy: None,
        }
    }
}

pub struct BlockRegistry {
    block_array: Vec<BlockData>,
    all_block_ids: Vec<BlockId>,
}

impl BlockRegistry {
    fn new() -> Self {
        let all: Vec<BlockData> = crate::world::blocks::all_blocks();
        let air = all.first().cloned();
        let mut all_block_ids: Vec<BlockId> = Vec::new();
        let mut max_id: u16 = 0;
        for data in &all {
            all_block_ids.push(data.id);
            max_id = max_id.max(data.id.as_u16());
        }

        let mut block_array: Vec<BlockData> = Vec::new();
        if let Some(air) = air {
            block_array.resize((max_id as usize) + 1, air);
        }
        for data in all {
            let idx = data.id.as_u16() as usize;
            block_array[idx] = data;
        }

        Self { block_array, all_block_ids }
    }

    pub fn get(id: BlockId) -> &'static BlockData {
        get(id)
    }
    pub fn is_solid(id: BlockId) -> bool {
        is_solid(id)
    }
    pub fn has_collision(id: BlockId) -> bool {
        has_collision(id)
    }
    pub fn is_transparent(id: BlockId) -> bool {
        is_transparent(id)
    }
    pub fn is_breakable(id: BlockId) -> bool {
        is_breakable(id)
    }
    pub fn get_mining_time(id: BlockId) -> f32 {
        get_mining_time(id)
    }
    pub fn get_color(id: BlockId) -> Vec3 {
        get_color(id)
    }
    pub fn get_size(id: BlockId) -> f32 {
        get_size(id)
    }
    pub fn get_scale_width_only(id: BlockId) -> bool {
        get_scale_width_only(id)
    }
    pub fn get_hitbox(id: BlockId) -> &'static dyn BlockHitbox {
        get_hitbox(id)
    }
    pub fn get_mesh_strategy(id: BlockId) -> Option<&'static dyn MeshStrategy> {
        get_mesh_strategy(id)
    }
    pub fn get_texture_index(id: BlockId, face: i32) -> i32 {
        get_texture_index(id, face)
    }
    pub fn get_all_block_ids() -> Vec<BlockId> {
        get_all_block_ids()
    }
}

static REGISTRY: LazyLock<BlockRegistry> = LazyLock::new(BlockRegistry::new);

fn registry() -> &'static BlockRegistry {
    &REGISTRY
}

pub fn get(id: BlockId) -> &'static BlockData {
    let reg = registry();
    let idx = id.as_u16() as usize;
    if idx < reg.block_array.len() {
        &reg.block_array[idx]
    } else {
        &reg.block_array[0]
    }
}

pub fn is_solid(id: BlockId) -> bool {
    get(id).is_solid
}

pub fn has_collision(id: BlockId) -> bool {
    get(id).has_collision
}

pub fn is_transparent(id: BlockId) -> bool {
    get(id).is_transparent
}

pub fn is_breakable(id: BlockId) -> bool {
    get(id).is_breakable
}

pub fn get_mining_time(id: BlockId) -> f32 {
    get(id).mining_time
}

pub fn get_color(id: BlockId) -> Vec3 {
    get(id).color
}

pub fn get_size(id: BlockId) -> f32 {
    get(id).size
}

pub fn get_scale_width_only(id: BlockId) -> bool {
    get(id).scale_width_only
}

pub fn get_hitbox(id: BlockId) -> &'static dyn BlockHitbox {
    get(id).hitbox
}

pub fn get_mesh_strategy(id: BlockId) -> Option<&'static dyn MeshStrategy> {
    get(id).mesh_strategy
}

pub fn get_texture_index(id: BlockId, face: i32) -> i32 {
    let block_data = get(id);
    match face {
        2 => block_data.top_tex,
        3 => block_data.bottom_tex,
        _ => block_data.side_tex,
    }
}

pub fn get_all_block_ids() -> Vec<BlockId> {
    registry().all_block_ids.clone()
}
