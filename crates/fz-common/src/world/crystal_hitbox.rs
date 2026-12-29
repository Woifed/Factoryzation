use super::hitbox::BlockHitbox;
use crate::math::types::AABB;
use glam::Vec3;

/// Хитбокс кристалла: небольшой бокс в центре ячейки. Ориентация крепления
/// (вариант) на форму не влияет — прицел одинаково «цепляется» со всех сторон.
pub struct CrystalHitbox;

const WIREFRAME: [Vec3; 24] = [
    Vec3::new(0.3, 0.3, 0.3),
    Vec3::new(0.7, 0.3, 0.3),
    Vec3::new(0.7, 0.3, 0.3),
    Vec3::new(0.7, 0.7, 0.3),
    Vec3::new(0.7, 0.7, 0.3),
    Vec3::new(0.3, 0.7, 0.3),
    Vec3::new(0.3, 0.7, 0.3),
    Vec3::new(0.3, 0.3, 0.3),
    Vec3::new(0.3, 0.3, 0.7),
    Vec3::new(0.7, 0.3, 0.7),
    Vec3::new(0.7, 0.3, 0.7),
    Vec3::new(0.7, 0.7, 0.7),
    Vec3::new(0.7, 0.7, 0.7),
    Vec3::new(0.3, 0.7, 0.7),
    Vec3::new(0.3, 0.7, 0.7),
    Vec3::new(0.3, 0.3, 0.7),
    Vec3::new(0.3, 0.3, 0.3),
    Vec3::new(0.3, 0.3, 0.7),
    Vec3::new(0.7, 0.3, 0.3),
    Vec3::new(0.7, 0.3, 0.7),
    Vec3::new(0.7, 0.7, 0.3),
    Vec3::new(0.7, 0.7, 0.7),
    Vec3::new(0.3, 0.7, 0.3),
    Vec3::new(0.3, 0.7, 0.7),
];

impl BlockHitbox for CrystalHitbox {
    fn get_local_aabbs(&self, _variant: u16) -> Vec<AABB> {
        vec![AABB::new(
            Vec3::new(0.3, 0.3, 0.3),
            Vec3::new(0.7, 0.7, 0.7),
        )]
    }

    fn get_wireframe_vertices(&self, _variant: u16) -> Vec<Vec3> {
        WIREFRAME.to_vec()
    }
}