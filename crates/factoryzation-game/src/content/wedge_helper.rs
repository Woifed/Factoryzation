use glam::Vec3;

use factoryzation_common::math::Vector3Int;

use super::stair_helper::StairHelper;

/// Определение ориентации клина при установке (аналог `StairHelper`,
/// но без автоподключения к соседним ступенькам/клиньям).
pub struct WedgeHelper;

impl WedgeHelper {
    /// Базовое направление (0..3) по вектору взгляда:
    /// 0 — высокая сторона +Z, 1 — -Z, 2 — -X, 3 — +X.
    /// Высокая сторона оказывается с противоположной от игрока стороны.
    pub fn determine_wedge_direction(forward: Vec3) -> u16 {
        let mut flat = Vec3::new(forward.x, 0.0, forward.z);
        if flat.length_squared() < 1e-8 {
            flat = Vec3::Z;
        }
        flat = flat.normalize();

        let base_dir: u16 = if flat.x.abs() >= flat.z.abs() {
            if flat.x > 0.0 {
                2
            } else {
                3
            }
        } else if flat.z > 0.0 {
            1
        } else {
            0
        };
        StairHelper::opposite_dir(base_dir)
    }

    pub fn determine_wedge_upside_down(
        hit_normal: Vector3Int,
        hit_point: Vec3,
        hit_block: Vector3Int,
    ) -> bool {
        StairHelper::determine_stair_upside_down(hit_normal, hit_point, hit_block)
    }
}
