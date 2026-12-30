//! Общий модуль мультиблоков.
//!
//! Мультиблок хранится в мире как одна клетка-якорь (например, нижняя
//! половина двери), все остальные части виртуальны и вычисляются из якоря.
//! Variant якоря не содержит битов частей (`part.variant_flag`); при чтении
//! виртуальной клетки эти биты выставляются, чтобы hitbox/мешер/логика
//! понимали, какая именно часть запрошена.

use glam::Vec3;

use crate::math::{AABB, Vector3Int};
use crate::world::block::{self, BlockId};
use crate::world::classifier;

pub const DOOR_AXIS_BIT: u16 = 1;
pub const DOOR_OPEN_BIT: u16 = 2;
pub const DOOR_UPPER_BIT: u16 = 4;

#[derive(Clone, Copy, Debug)]
pub struct MultiblockPart {
    /// Смещение части относительно якоря в клетках.
    pub offset: Vector3Int,
    /// Бит variant, которым помечается эта часть (у якоря 0).
    pub variant_flag: u16,
}

const DOOR_PARTS: [MultiblockPart; 2] = [
    MultiblockPart {
        offset: Vector3Int::new(0, 0, 0),
        variant_flag: 0,
    },
    MultiblockPart {
        offset: Vector3Int::new(0, 1, 0),
        variant_flag: DOOR_UPPER_BIT,
    },
];

pub const MULTIBLOCK_TYPES: [BlockId; 1] = [BlockId::Door];

pub fn is_multiblock(id: BlockId) -> bool {
    matches!(id, BlockId::Door)
}

pub fn parts(id: BlockId) -> &'static [MultiblockPart] {
    match id {
        BlockId::Door => &DOOR_PARTS,
        _ => &[],
    }
}

/// Маска всех битов частей данного типа мультиблока.
pub fn part_flag_mask(id: BlockId) -> u16 {
    let mut mask = 0;
    for part in parts(id) {
        mask |= part.variant_flag;
    }
    mask
}

/// Очищает от variant биты частей — variant, который можно хранить у якоря.
pub fn normalize_anchor_variant(id: BlockId, variant: u16) -> u16 {
    if !is_multiblock(id) {
        return variant;
    }
    variant & !part_flag_mask(id)
}

#[derive(Clone, Copy, Debug)]
pub struct VirtualPart {
    pub anchor: Vector3Int,
    pub block: BlockId,
    pub anchor_variant: u16,
    /// Variant с битом части (для hitbox/мешера).
    pub variant: u16,
}

/// Если клетка `(x, y, z)` является виртуальной частью какого-либо
/// мультиблока (сырой воксель там Air, а рядом/ниже есть якорь), возвращает
/// информацию о ней. `get_block`/`get_variant` должны читать СЫРЫЕ данные
/// чанка, чтобы не было рекурсии.
pub fn resolve_virtual(
    get_block: impl Fn(i32, i32, i32) -> BlockId,
    get_variant: impl Fn(i32, i32, i32) -> u16,
    x: i32,
    y: i32,
    z: i32,
) -> Option<VirtualPart> {
    for block_id in MULTIBLOCK_TYPES {
        for part in parts(block_id) {
            if part.offset.x == 0 && part.offset.y == 0 && part.offset.z == 0 {
                continue;
            }
            let ax = x - part.offset.x;
            let ay = y - part.offset.y;
            let az = z - part.offset.z;
            if get_block(ax, ay, az) == block_id {
                let anchor_variant =
                    normalize_anchor_variant(block_id, get_variant(ax, ay, az));
                return Some(VirtualPart {
                    anchor: Vector3Int::new(ax, ay, az),
                    block: block_id,
                    anchor_variant,
                    variant: anchor_variant | part.variant_flag,
                });
            }
        }
    }
    None
}

/// Variant для конкретной части при установке/чтении.
pub fn cell_variant(anchor_variant: u16, part: &MultiblockPart) -> u16 {
    anchor_variant | part.variant_flag
}

/// Переключение состояния мультиблока (для двери — открыть/закрыть).
pub fn toggle_variant(block: BlockId, variant: u16) -> u16 {
    match block {
        BlockId::Door => normalize_anchor_variant(block, variant) ^ DOOR_OPEN_BIT,
        _ => variant,
    }
}

/// Ориентация, вычисленная по нормали/точке клика (как у старой DoorDown).
pub fn placement_variant(
    block: BlockId,
    normal: Vector3Int,
    hit_point: Vec3,
    hit_block: Vector3Int,
) -> u16 {
    match block {
        BlockId::Door => {
            let nx = normal.x as f32;
            let nz = normal.z as f32;
            if nx > 0.5 || nx < -0.5 {
                0
            } else if nz > 0.5 || nz < -0.5 {
                1
            } else {
                let offset_x = hit_point.x - (hit_block.x as f32 + 0.5);
                let offset_z = hit_point.z - (hit_block.z as f32 + 0.5);
                if offset_x.abs() >= offset_z.abs() {
                    0
                } else {
                    1
                }
            }
        }
        _ => 0,
    }
}

/// Проверяет, что все клетки мультиблока в позиции `origin` заменяемы
/// (Air/жидкость).
pub fn all_parts_replaceable(
    block: BlockId,
    origin: Vector3Int,
    get_block: impl Fn(i32, i32, i32) -> BlockId,
) -> bool {
    for part in parts(block) {
        let x = origin.x + part.offset.x;
        let y = origin.y + part.offset.y;
        let z = origin.z + part.offset.z;
        if !classifier::is_replaceable(get_block(x, y, z)) {
            return false;
        }
    }
    true
}

/// Пересекает ли геометрия мультиблока (все части) заданный AABB.
pub fn intersects_box(
    block: BlockId,
    anchor_variant: u16,
    origin: Vector3Int,
    other: &AABB,
) -> bool {
    let hitbox = block::get_hitbox(block);
    for part in parts(block) {
        let variant = cell_variant(anchor_variant, part);
        let center = Vec3::new(
            (origin.x + part.offset.x) as f32,
            (origin.y + part.offset.y) as f32,
            (origin.z + part.offset.z) as f32,
        );
        for sub in hitbox.get_local_aabbs(variant) {
            let aabb = AABB::new(center + sub.min, center + sub.max);
            if aabb.intersects(other) {
                return true;
            }
        }
    }
    false
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::world::chunk::{BLOCK_ID_MASK, Chunk, VARIANT_BIT};
    use crate::world::BlockId;

    #[test]
    fn virtual_upper_door_resolves_to_anchor() {
        let resolve = |x: i32, y: i32, z: i32| -> Option<VirtualPart> {
            resolve_virtual(
                |bx, by, bz| {
                    if bx == 0 && by == 0 && bz == 0 {
                        BlockId::Door
                    } else {
                        BlockId::Air
                    }
                },
                |bx, by, bz| {
                    if bx == 0 && by == 0 && bz == 0 {
                        DOOR_OPEN_BIT
                    } else {
                        0
                    }
                },
                x,
                y,
                z,
            )
        };

        let upper = resolve(0, 1, 0).expect("upper half is virtual part of door");
        assert_eq!(upper.anchor, Vector3Int::new(0, 0, 0));
        assert_eq!(upper.block, BlockId::Door);
        assert_eq!(upper.anchor_variant, DOOR_OPEN_BIT);
        assert_eq!(upper.variant, DOOR_OPEN_BIT | DOOR_UPPER_BIT);
        assert!(resolve(1, 1, 0).is_none());
        assert!(resolve(0, 2, 0).is_none());
    }

    #[test]
    fn anchor_variant_masks_part_bits_and_toggle_flips_open() {
        let variant = DOOR_OPEN_BIT | DOOR_UPPER_BIT;
        assert_eq!(normalize_anchor_variant(BlockId::Door, variant), DOOR_OPEN_BIT);
        assert_eq!(toggle_variant(BlockId::Door, variant), 0);
        assert_eq!(toggle_variant(BlockId::Door, 0), DOOR_OPEN_BIT);
    }

    #[test]
    fn placement_variant_uses_normal_or_click_side() {
        let hit = Vector3Int::new(0, 0, 0);
        let center = Vec3::new(0.5, 0.5, 0.5);
        assert_eq!(
            placement_variant(BlockId::Door, Vector3Int::new(1, 0, 0), center, hit),
            0
        );
        assert_eq!(
            placement_variant(BlockId::Door, Vector3Int::new(0, 0, -1), center, hit),
            1
        );
        assert_eq!(
            placement_variant(
                BlockId::Door,
                Vector3Int::new(0, 1, 0),
                Vec3::new(0.9, 1.0, 0.5),
                hit
            ),
            0
        );
    }

    #[test]
    fn chunk_migration_drops_door_up_and_cleans_anchor_bit() {
        let mut chunk = Chunk::new(Vector3Int::new(0, 0, 0));
        let mut data = vec![0u32; Chunk::VOLUME as usize];
        let idx = |x: i32, y: i32, z: i32| -> usize {
            (x + y * Chunk::SIZE + z * Chunk::SIZE * Chunk::SIZE) as usize
        };
        // Старые raw id: DoorUp=36, DoorDown=35.
        data[idx(1, 2, 3)] = 36;
        data[idx(1, 2, 4)] = 35
            | ((DOOR_OPEN_BIT as u32) << VARIANT_BIT)
            | ((DOOR_UPPER_BIT as u32) << VARIANT_BIT);
        chunk.set_voxel_batch(&data);

        assert_eq!(chunk.get_voxel(1, 2, 3), BlockId::Air);
        assert_eq!(chunk.get_voxel(1, 2, 4), BlockId::Door);
        assert_eq!(chunk.get_variant(1, 2, 4), DOOR_OPEN_BIT);
        assert_eq!(
            chunk.get_voxel_raw(1, 2, 4) & BLOCK_ID_MASK,
            BlockId::Door.as_u16() as u32
        );
    }
}
