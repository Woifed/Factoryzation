use crate::world::block::{self, BlockId};

pub fn is_branch(id: BlockId) -> bool {
    id == BlockId::Branch || id == BlockId::Branch8 || id == BlockId::Branch6 || id == BlockId::Branch4
}

pub fn is_root(id: BlockId) -> bool {
    id == BlockId::Root || id == BlockId::Root8 || id == BlockId::Root6 || id == BlockId::Root4
}

pub fn is_rock(id: BlockId) -> bool {
    id == BlockId::SmallRock6
}

pub fn is_trunk(id: BlockId) -> bool {
    id == BlockId::Trunk16
        || id == BlockId::Trunk14
        || id == BlockId::Trunk12
        || id == BlockId::Trunk10
        || id == BlockId::Trunk8
        || id == BlockId::Trunk4
        || id == BlockId::Wood
}

pub fn is_branch_or_root(id: BlockId) -> bool {
    is_branch(id) || is_root(id)
}

pub fn is_trunk_or_branch(id: BlockId) -> bool {
    is_branch(id) || is_trunk(id)
}

pub fn is_trunk_or_root(id: BlockId) -> bool {
    is_root(id) || is_trunk(id)
}

pub fn is_branch_like(id: BlockId) -> bool {
    is_branch(id) || is_trunk(id)
}

pub fn is_root_like(id: BlockId) -> bool {
    is_root(id) || is_trunk(id)
}

pub fn is_tree_wood(id: BlockId) -> bool {
    is_branch_or_root(id) || is_trunk(id)
}

// TODO: Добавить Мультиблоки, чтобы не было DoorUp и DoorDown, а только один тип блока, Door.
pub fn is_door(id: BlockId) -> bool {
    id == BlockId::DoorDown || id == BlockId::DoorUp
}

pub fn is_fluid(id: BlockId) -> bool {
    id == BlockId::Water || id == BlockId::Lava
}

pub fn is_replaceable(id: BlockId) -> bool {
    id == BlockId::Air || is_fluid(id)
}

pub fn is_cover_target(id: BlockId) -> bool {
    id == BlockId::Stair || id == BlockId::HorizontalPlate || id == BlockId::VerticalPlate
}

pub fn is_cover_material(id: BlockId) -> bool {
    if id == BlockId::Air
        || id == BlockId::Water
        || id == BlockId::Sapling
        || id == BlockId::Wire
        || id == BlockId::Frame
    {
        return false;
    }
    if is_door(id) || is_branch_or_root(id) || is_trunk(id) {
        return false;
    }
    if id == BlockId::ConveyorBelt || id == BlockId::Assembler {
        return false;
    }
    if is_cover_target(id) {
        return false;
    }
    block::is_solid(id)
}

/// A block is transparent for meshing purposes when it is air or flagged
/// transparent in its definition. Drives face-culling decisions.
pub fn is_transparent(id: BlockId) -> bool {
    id == BlockId::Air || block::is_transparent(id)
}

/// Size (in block units, 0..1) that a neighbor block occupies along the
/// axis perpendicular to the given face. Used to decide whether the
/// neighbor fully covers this block's face.
pub fn get_axis_size(id: BlockId, face: i32) -> f32 {    if id == BlockId::HorizontalPlate {
        return if face == 2 || face == 3 { 0.5 } else { 1.0 };
    }
    if id == BlockId::VerticalPlate {
        return if face == 0 || face == 1 { 0.5 } else { 1.0 };
    }
    block::get_size(id)
}

/// Whether a solid neighbor block fills the plane perpendicular to the
/// given face, so this block's face against it can be culled.
pub fn neighbor_fills_perpendicular(neighbor: BlockId, face: i32) -> bool {
    if neighbor == BlockId::Stair {
        return false;
    }
    if neighbor == BlockId::HorizontalPlate {
        return face == 2 || face == 3;
    }
    if neighbor == BlockId::VerticalPlate {
        return face == 0 || face == 1;
    }
    if neighbor == BlockId::Wire {
        return false;
    }
    if is_branch_or_root(neighbor) {
        return false;
    }
    if is_door(neighbor) {
        return false;
    }
    if block::get_size(neighbor) >= 1.0 {
        return true;
    }
    if block::get_scale_width_only(neighbor) {
        return face == 2 || face == 3;
    }
    false
}

/// C#: статический класс `BlockClassifier` — обёртка над свободными
/// функциями выше (те же правила, что и в оригинале).
pub struct BlockClassifier;

impl BlockClassifier {
    pub fn is_branch(id: BlockId) -> bool {
        is_branch(id)
    }
    pub fn is_root(id: BlockId) -> bool {
        is_root(id)
    }
    pub fn is_rock(id: BlockId) -> bool {
        is_rock(id)
    }
    pub fn is_trunk(id: BlockId) -> bool {
        is_trunk(id)
    }
    pub fn is_branch_or_root(id: BlockId) -> bool {
        is_branch_or_root(id)
    }
    pub fn is_trunk_or_branch(id: BlockId) -> bool {
        is_trunk_or_branch(id)
    }
    pub fn is_trunk_or_root(id: BlockId) -> bool {
        is_trunk_or_root(id)
    }
    pub fn is_branch_like(id: BlockId) -> bool {
        is_branch_like(id)
    }
    pub fn is_root_like(id: BlockId) -> bool {
        is_root_like(id)
    }
    pub fn is_tree_wood(id: BlockId) -> bool {
        is_tree_wood(id)
    }
    pub fn is_door(id: BlockId) -> bool {
        is_door(id)
    }
    pub fn is_fluid(id: BlockId) -> bool {
        is_fluid(id)
    }
    pub fn is_replaceable(id: BlockId) -> bool {
        is_replaceable(id)
    }
    pub fn is_cover_target(id: BlockId) -> bool {
        is_cover_target(id)
    }
    pub fn is_cover_material(id: BlockId) -> bool {
        is_cover_material(id)
    }
    pub fn is_transparent(id: BlockId) -> bool {
        is_transparent(id)
    }
    pub fn get_axis_size(id: BlockId, face: i32) -> f32 {
        get_axis_size(id, face)
    }
    pub fn neighbor_fills_perpendicular(neighbor: BlockId, face: i32) -> bool {
        neighbor_fills_perpendicular(neighbor, face)
    }
}