use super::hitbox::BlockHitbox;
use crate::math::types::AABB;
use glam::Vec3;

pub struct LanternHitbox;

const WIREFRAME: [Vec3; 24] = [
    Vec3::new(0.25, 0.0, 0.25),
    Vec3::new(0.75, 0.0, 0.25),
    Vec3::new(0.75, 0.0, 0.25),
    Vec3::new(0.75, 0.5, 0.25),
    Vec3::new(0.75, 0.5, 0.25),
    Vec3::new(0.25, 0.5, 0.25),
    Vec3::new(0.25, 0.5, 0.25),
    Vec3::new(0.25, 0.0, 0.25),
    Vec3::new(0.25, 0.0, 0.75),
    Vec3::new(0.75, 0.0, 0.75),
    Vec3::new(0.75, 0.0, 0.75),
    Vec3::new(0.75, 0.5, 0.75),
    Vec3::new(0.75, 0.5, 0.75),
    Vec3::new(0.25, 0.5, 0.75),
    Vec3::new(0.25, 0.5, 0.75),
    Vec3::new(0.25, 0.0, 0.75),
    Vec3::new(0.25, 0.0, 0.25),
    Vec3::new(0.25, 0.0, 0.75),
    Vec3::new(0.75, 0.0, 0.25),
    Vec3::new(0.75, 0.0, 0.75),
    Vec3::new(0.75, 0.5, 0.25),
    Vec3::new(0.75, 0.5, 0.75),
    Vec3::new(0.25, 0.5, 0.25),
    Vec3::new(0.25, 0.5, 0.75),
];

impl BlockHitbox for LanternHitbox {
    fn get_local_aabbs(&self, _variant: u16) -> Vec<AABB> {
        vec![AABB::new(
            Vec3::new(0.25, 0.0, 0.25),
            Vec3::new(0.75, 0.5, 0.75),
        )]
    }

    fn get_wireframe_vertices(&self, _variant: u16) -> Vec<Vec3> {
        WIREFRAME.to_vec()
    }
}