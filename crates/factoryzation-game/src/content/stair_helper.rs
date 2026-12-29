use glam::Vec3;

use factoryzation_common::math::Vector3Int;
use factoryzation_common::world::{BlockId, StairDirection};

use crate::world::VoxelWorld;

/// Аналог `StairHelper` из C#: определение ориентации ступеньки при установке.
pub struct StairHelper;

impl StairHelper {
    pub fn determine_stair_upside_down(
        hit_normal: Vector3Int,
        hit_point: Vec3,
        hit_block: Vector3Int,
    ) -> bool {
        if hit_normal.y as f32 > 0.5 {
            return false;
        }
        if (hit_normal.y as f32) < -0.5 {
            return true;
        }
        let fractional_y = hit_point.y - hit_block.y as f32;
        fractional_y > 0.5
    }

    #[allow(clippy::too_many_arguments)]
    pub fn determine_stair_direction(
        world: &VoxelWorld,
        px: i32,
        py: i32,
        pz: i32,
        forward: Vec3,
        upside_down: bool,
    ) -> u16 {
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
        let base_dir = Self::opposite_dir(base_dir);
        let tuple = Self::ascend_vector(base_dir);

        // (dx, dz, индекс направления) соседей по порядку.
        let neighbor_offsets: [(i32, i32, i32); 4] =
            [(0, -1, 0), (1, 0, 1), (0, 1, 2), (-1, 0, 3)];
        let mut neighbor_dirs = [-1i32; 4];
        for (i, &(dx, dz, _)) in neighbor_offsets.iter().enumerate() {
            let wx = px + dx;
            let wz = pz + dz;
            if world.get_block(wx, py, wz) != BlockId::Stair {
                continue;
            }
            let variant = world.get_variant(wx, py, wz);
            if (((variant & 0x10) != 0) == upside_down) {
                let variant_dir = (variant & 0xF) as i32;
                if variant_dir <= 3 {
                    neighbor_dirs[i] = variant_dir;
                }
            }
        }

        let connections: [(usize, usize); 4] = [(0, 1), (1, 2), (2, 3), (3, 0)];
        for &(i, j) in connections.iter() {
            let dir_a = neighbor_dirs[i];
            let dir_b = neighbor_dirs[j];
            if dir_a >= 0 && dir_b >= 0 && ((dir_a <= 1) != (dir_b <= 1)) {
                let offset_x = neighbor_offsets[i].0 + neighbor_offsets[j].0;
                let offset_z = neighbor_offsets[i].1 + neighbor_offsets[j].1;
                let ascend_a = Self::ascend_vector(dir_a as u16);
                let ascend_b = Self::ascend_vector(dir_b as u16);
                let is_flipped = (ascend_a.0 + ascend_b.0) * offset_x
                    + (ascend_a.1 + ascend_b.1) * offset_z
                    < 0;
                let stair_direction: StairDirection = if offset_x < 0 && offset_z < 0 {
                    StairDirection::NorthWest
                } else if offset_x > 0 && offset_z < 0 {
                    StairDirection::NorthEast
                } else if offset_x >= 0 || offset_z <= 0 {
                    StairDirection::SouthEast
                } else {
                    StairDirection::SouthWest
                };
                return if is_flipped {
                    stair_direction as u16
                } else {
                    stair_direction as u16 + 4
                };
            }
        }

        for k in 0..2 {
            let ascend_x = if k != 0 { tuple.0 } else { -tuple.0 };
            let rotated_offset_x = ascend_x;
            let rotated_offset_z = if k == 0 { -tuple.1 } else { tuple.1 };
            let rotated_world_x = px + rotated_offset_x;
            let rotated_world_z = pz + rotated_offset_z;
            if world.get_block(rotated_world_x, py, rotated_world_z) != BlockId::Stair {
                continue;
            }
            let neighbor_variant = world.get_variant(rotated_world_x, py, rotated_world_z);
            if ((neighbor_variant & 0x10) != 0) != upside_down {
                continue;
            }
            let neighbor_dir = (neighbor_variant & 0xF) as u16;
            if neighbor_dir <= 3
                && Self::is_perpendicular(base_dir, neighbor_dir)
                && Self::is_corner_connection_valid(
                    world, px, py, pz, base_dir, upside_down, neighbor_dir,
                )
            {
                let a = if k == 0 {
                    Self::opposite_dir(base_dir)
                } else {
                    base_dir
                };
                let b = if k == 0 {
                    Self::opposite_dir(neighbor_dir)
                } else {
                    neighbor_dir
                };
                let corner_direction = Self::combine_corner(a, b);
                let mut result_dir = corner_direction as u16;
                if k == 1 {
                    result_dir += 4;
                }
                return result_dir;
            }
        }
        base_dir
    }

    pub fn ascend_vector(dir: u16) -> (i32, i32) {
        match dir {
            0 => (0, -1),
            1 => (0, 1),
            2 => (1, 0),
            3 => (-1, 0),
            _ => (0, 0),
        }
    }

    pub fn is_perpendicular(a: u16, b: u16) -> bool {
        let is_first_pair = a <= 1;
        let is_second_pair = b <= 1;
        is_first_pair != is_second_pair
    }

    pub fn opposite_dir(dir: u16) -> u16 {
        match dir {
            0 => 1,
            1 => 0,
            2 => 3,
            3 => 2,
            _ => dir,
        }
    }

    pub fn combine_corner(a: u16, b: u16) -> StairDirection {
        let has_north = a == 0 || b == 0;
        let has_east = a == 1 || b == 1;
        let has_south = a == 2 || b == 2;
        let has_west = a == 3 || b == 3;
        if has_north && has_south {
            return StairDirection::NorthEast;
        }
        if has_north && has_west {
            return StairDirection::NorthWest;
        }
        if has_east && has_south {
            return StairDirection::SouthEast;
        }
        if has_east && has_west {
            return StairDirection::SouthWest;
        }
        // enum cast: (StairDirection)a
        match a {
            0 => StairDirection::NorthWest,
            1 => StairDirection::NorthEast,
            2 => StairDirection::SouthEast,
            _ => StairDirection::SouthWest,
        }
    }

    #[allow(clippy::too_many_arguments)]
    pub fn is_corner_connection_valid(
        world: &VoxelWorld,
        px: i32,
        py: i32,
        pz: i32,
        base_dir: u16,
        upside_down: bool,
        neighbor_dir: u16,
    ) -> bool {
        let tuple = Self::ascend_vector(neighbor_dir);
        let wx = px - tuple.0;
        let wz = pz - tuple.1;
        if world.get_block(wx, py, wz) != BlockId::Stair {
            return true;
        }
        let variant = world.get_variant(wx, py, wz);
        if ((variant & 0x10) != 0) != upside_down {
            return true;
        }
        let variant_dir = (variant & 0xF) as u16;
        variant_dir != base_dir
    }
}
