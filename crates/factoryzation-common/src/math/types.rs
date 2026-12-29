use glam::Vec3;

#[repr(u8)]
#[derive(Clone, Copy, PartialEq, Eq, Hash, Debug)]
pub enum ArmorType {
    None = 0,
    Parkour = 1,
    Combat = 2,
    Mining = 3,
}

#[derive(Clone, Copy, PartialEq, Debug)]
pub struct AABB {
    pub min: Vec3,
    pub max: Vec3,
}

impl AABB {
    pub const fn new(min: Vec3, max: Vec3) -> Self {
        Self { min, max }
    }

    pub fn intersects(&self, other: &Self) -> bool {
        self.min.x < other.max.x
            && self.max.x > other.min.x
            && self.min.y < other.max.y
            && self.max.y > other.min.y
            && self.min.z < other.max.z
            && self.max.z > other.min.z
    }

    pub fn raycast(
        &self,
        origin: Vec3,
        direction: Vec3,
        max_distance: f32,
    ) -> Option<(f32, Vec3)> {
        let inv_dir_x = if direction.x != 0.0 { 1.0 / direction.x } else { f32::INFINITY };
        let inv_dir_y = if direction.y != 0.0 { 1.0 / direction.y } else { f32::INFINITY };
        let inv_dir_z = if direction.z != 0.0 { 1.0 / direction.z } else { f32::INFINITY };

        let mut t_near_x = (self.min.x - origin.x) * inv_dir_x;
        let mut t_far_x = (self.max.x - origin.x) * inv_dir_x;
        if t_near_x > t_far_x {
            std::mem::swap(&mut t_near_x, &mut t_far_x);
        }

        let mut t_near_y = (self.min.y - origin.y) * inv_dir_y;
        let mut t_far_y = (self.max.y - origin.y) * inv_dir_y;
        if t_near_y > t_far_y {
            std::mem::swap(&mut t_near_y, &mut t_far_y);
        }

        let mut t_near_z = (self.min.z - origin.z) * inv_dir_z;
        let mut t_far_z = (self.max.z - origin.z) * inv_dir_z;
        if t_near_z > t_far_z {
            std::mem::swap(&mut t_near_z, &mut t_far_z);
        }

        let t_entry = t_near_x.max(t_near_y).max(t_near_z);
        let t_exit = t_far_x.min(t_far_y).min(t_far_z);

        if t_entry > t_exit || t_exit < 0.0 {
            return None;
        }

        let t = if t_entry >= 0.0 { t_entry } else { t_exit };
        if t > max_distance {
            return None;
        }

        let eps = 0.0001f32;
        let mut nx = 0.0f32;
        let mut ny = 0.0f32;
        let mut nz = 0.0f32;
        if (t - t_near_x).abs() < eps {
            nx = if direction.x > 0.0 { -1.0 } else { 1.0 };
        } else if (t - t_near_y).abs() < eps {
            ny = if direction.y > 0.0 { -1.0 } else { 1.0 };
        } else {
            nz = if direction.z > 0.0 { -1.0 } else { 1.0 };
        }

        Some((t, Vec3::new(nx, ny, nz)))
    }
}

/// C# `AABB`/`Aabb` — два имени одного типа (в переносе встречаются оба).
pub type Aabb = AABB;

#[derive(Clone, Copy, PartialEq, Debug)]
pub struct Ray {
    pub origin: Vec3,
    pub direction: Vec3,
    pub max_distance: f32,
}

impl Ray {
    pub fn new(origin: Vec3, direction: Vec3, max_distance: f32) -> Self {
        Self { origin, direction: Vec3::normalize(direction), max_distance }
    }
}