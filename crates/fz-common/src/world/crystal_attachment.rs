use super::block::BlockId;
use crate::math::math_helper::Vector3Int;

/// Связь «кристалл ↔ опора». Кристалл хранит вариант 0..5 — направление
/// нормали грани, на которую его поставили (от опоры к кристаллу).
/// Значит опора кристалла — сосед в ПРОТИВОПОЛОЖНОМ направлении.
pub struct CrystalAttachment;

impl CrystalAttachment {
    /// Направление ОТ кристалла К его опоре для варианта.
    pub fn support_direction(variant: u16) -> Vector3Int {
        match variant {
            0 => Vector3Int { x: 0, y: -1, z: 0 }, // стоял на полу: опора снизу
            1 => Vector3Int { x: 0, y: 1, z: 0 }, // под потолком: опора сверху
            2 => Vector3Int { x: -1, y: 0, z: 0 },
            3 => Vector3Int { x: 1, y: 0, z: 0 },
            4 => Vector3Int { x: 0, y: 0, z: -1 },
            5 => Vector3Int { x: 0, y: 0, z: 1 },
            _ => Vector3Int { x: 0, y: -1, z: 0 },
        }
    }

    /// Все кристаллы, прикреплённые К УДАЛЯЕМОМУ блоку (его соседи, чья
    /// опора — этот блок). Порядок не важен; цепочки «кристалл на кристалле»
    /// раскрываются повторными вызовами после удаления найденных.
    pub fn find_supported_crystals(
        x: i32,
        y: i32,
        z: i32,
        get_block: &dyn Fn(i32, i32, i32) -> BlockId,
        get_variant: &dyn Fn(i32, i32, i32) -> u16,
    ) -> Vec<Vector3Int> {
        let dirs = [
            (1, 0, 0),
            (-1, 0, 0),
            (0, 1, 0),
            (0, -1, 0),
            (0, 0, 1),
            (0, 0, -1),
        ];
        let mut result = Vec::new();
        for (dx, dy, dz) in dirs {
            let nx = x + dx;
            let ny = y + dy;
            let nz = z + dz;
            if get_block(nx, ny, nz) != BlockId::Crystal {
                continue;
            }
            let support = Self::support_direction(get_variant(nx, ny, nz));
            if support.x == -dx && support.y == -dy && support.z == -dz {
                result.push(Vector3Int {
                    x: nx,
                    y: ny,
                    z: nz,
                });
            }
        }
        result
    }
}