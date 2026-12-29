use std::fmt;
use std::ops::{Add, Mul, Sub};

use glam::Vec3;

pub const DEG2RAD: f32 = std::f32::consts::PI / 180.0;
pub const RAD2DEG: f32 = 180.0 / std::f32::consts::PI;

pub fn clamp(value: f32, min: f32, max: f32) -> f32 {
    min.max(max.min(value))
}

pub fn lerp(a: f32, b: f32, t: f32) -> f32 {
    a + (b - a) * clamp(t, 0.0, 1.0)
}

pub fn lerp_vec(a: Vec3, b: Vec3, t: f32) -> Vec3 {
    a.lerp(b, clamp(t, 0.0, 1.0))
}

pub fn to_chunk_coords(world_pos: Vec3, chunk_size: i32) -> Vector3Int {
    Vector3Int {
        x: (world_pos.x / chunk_size as f32).floor() as i32,
        y: (world_pos.y / chunk_size as f32).floor() as i32,
        z: (world_pos.z / chunk_size as f32).floor() as i32,
    }
}

#[derive(Clone, Copy, PartialEq, Eq, Hash, Debug, Default)]
pub struct Vector3Int {
    pub x: i32,
    pub y: i32,
    pub z: i32,
}

impl Vector3Int {
    pub const ZERO: Self = Self { x: 0, y: 0, z: 0 };
    pub const ONE: Self = Self { x: 1, y: 1, z: 1 };
    pub const UNIT_X: Self = Self { x: 1, y: 0, z: 0 };
    pub const UNIT_Y: Self = Self { x: 0, y: 1, z: 0 };
    pub const UNIT_Z: Self = Self { x: 0, y: 0, z: 1 };

    pub const fn new(x: i32, y: i32, z: i32) -> Self {
        Self { x, y, z }
    }

    pub fn from_position(pos: Vec3, chunk_size: i32) -> Self {
        to_chunk_coords(pos, chunk_size)
    }
}

impl Add<Vector3Int> for Vec3 {
    type Output = Vec3;

    fn add(self, rhs: Vector3Int) -> Self::Output {
        Vec3::new(
            self.x + rhs.x as f32,
            self.y + rhs.y as f32,
            self.z + rhs.z as f32,
        )
    }
}

impl Add for Vector3Int {
    type Output = Self;

    fn add(self, rhs: Self) -> Self {
        Self { x: self.x + rhs.x, y: self.y + rhs.y, z: self.z + rhs.z }
    }
}

impl Sub for Vector3Int {
    type Output = Self;

    fn sub(self, rhs: Self) -> Self {
        Self { x: self.x - rhs.x, y: self.y - rhs.y, z: self.z - rhs.z }
    }
}

impl Mul<i32> for Vector3Int {
    type Output = Self;

    fn mul(self, s: i32) -> Self {
        Self { x: self.x * s, y: self.y * s, z: self.z * s }
    }
}

impl Add<Vec3> for Vector3Int {
    type Output = Vec3;

    fn add(self, rhs: Vec3) -> Self::Output {
        Vec3 { x: self.x as f32 + rhs.x, y: self.y as f32 + rhs.y, z: self.z as f32 + rhs.z }
    }
}

impl fmt::Display for Vector3Int {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(f, "({}, {}, {})", self.x, self.y, self.z)
    }
}

/// C#: статический класс `MathHelper` (свободные функции выше — тот же код).
pub struct MathHelper;

impl MathHelper {
    pub fn clamp(value: f32, min: f32, max: f32) -> f32 {
        clamp(value, min, max)
    }

    pub fn lerp(a: f32, b: f32, t: f32) -> f32 {
        lerp(a, b, t)
    }

    pub fn lerp_vec(a: Vec3, b: Vec3, t: f32) -> Vec3 {
        lerp_vec(a, b, t)
    }

    pub fn to_chunk_coords(world_pos: Vec3, chunk_size: i32) -> Vector3Int {
        to_chunk_coords(world_pos, chunk_size)
    }
}