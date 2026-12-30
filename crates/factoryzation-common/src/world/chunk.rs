use glam::Vec3;

use crate::math::math_helper::Vector3Int;
use crate::world::block::BlockId;

pub const SIZE: i32 = 32;
pub const VOLUME: i32 = SIZE * SIZE * SIZE;

pub const BLOCK_ID_MASK: u32 = 0x0000_00FF;
pub const VARIANT_BIT: i32 = 8;
pub const VARIANT_MASK: u32 = 0x0000_FF00;
pub const MATERIAL_BIT: i32 = 16;
pub const MATERIAL_MASK: u32 = 0x00FF_0000;

#[derive(Clone)]
pub struct Chunk {
    pub chunk_coord: Vector3Int,
    pub world_origin: Vec3,
    pub is_dirty: bool,
    pub is_modified: bool,
    pub data_version: i32,
    voxels: Vec<u32>,
    non_air_count: i32,
}

impl Chunk {
    pub const SIZE: i32 = SIZE;
    pub const VOLUME: i32 = VOLUME;

    pub fn new(coord: Vector3Int) -> Self {
        Self {
            chunk_coord: coord,
            world_origin: Vec3::new(
                (coord.x * SIZE) as f32,
                (coord.y * SIZE) as f32,
                (coord.z * SIZE) as f32,
            ),
            is_dirty: true,
            is_modified: false,
            data_version: 0,
            voxels: vec![0; VOLUME as usize],
            non_air_count: 0,
        }
    }

    pub fn is_empty(&self) -> bool {
        self.non_air_count == 0
    }

    pub fn bump_data_version(&mut self) {
        self.data_version += 1;
    }

    fn index(x: i32, y: i32, z: i32) -> usize {
        (x + y * SIZE + z * SIZE * SIZE) as usize
    }

    fn in_bounds(x: i32, y: i32, z: i32) -> bool {
        (x as u32) < SIZE as u32 && (y as u32) < SIZE as u32 && (z as u32) < SIZE as u32
    }

    pub fn get_voxel(&self, x: i32, y: i32, z: i32) -> BlockId {
        if !Self::in_bounds(x, y, z) {
            return BlockId::Air;
        }
        BlockId::from_u16((self.voxels[Self::index(x, y, z)] & BLOCK_ID_MASK) as u16)
            .unwrap_or(BlockId::Air)
    }

    pub fn get_variant(&self, x: i32, y: i32, z: i32) -> u16 {
        if !Self::in_bounds(x, y, z) {
            return 0;
        }
        ((self.voxels[Self::index(x, y, z)] & VARIANT_MASK) >> VARIANT_BIT) as u16
    }

    pub fn get_material(&self, x: i32, y: i32, z: i32) -> BlockId {
        if !Self::in_bounds(x, y, z) {
            return BlockId::Air;
        }
        BlockId::from_u16(
            ((self.voxels[Self::index(x, y, z)] & MATERIAL_MASK) >> MATERIAL_BIT) as u16,
        )
        .unwrap_or(BlockId::Air)
    }

    pub fn set_voxel_with_variant(&mut self, x: i32, y: i32, z: i32, block: BlockId, variant: u16) {
        if !Self::in_bounds(x, y, z) {
            return;
        }
        let idx = Self::index(x, y, z);
        let old =
            BlockId::from_u16((self.voxels[idx] & BLOCK_ID_MASK) as u16).unwrap_or(BlockId::Air);
        self.voxels[idx] = block.as_u16() as u32 | ((variant as u32) << VARIANT_BIT);
        self.is_dirty = true;
        self.data_version += 1;

        if old == BlockId::Air && block != BlockId::Air {
            self.non_air_count += 1;
        } else if old != BlockId::Air && block == BlockId::Air {
            self.non_air_count -= 1;
        }
    }

    pub fn set_voxel(&mut self, x: i32, y: i32, z: i32, block: BlockId) {
        if !Self::in_bounds(x, y, z) {
            return;
        }
        let idx = Self::index(x, y, z);
        let old =
            BlockId::from_u16((self.voxels[idx] & BLOCK_ID_MASK) as u16).unwrap_or(BlockId::Air);
        self.voxels[idx] = block.as_u16() as u32;
        self.is_dirty = true;
        self.data_version += 1;

        if old == BlockId::Air && block != BlockId::Air {
            self.non_air_count += 1;
        } else if old != BlockId::Air && block == BlockId::Air {
            self.non_air_count -= 1;
        }
    }

    pub fn set_material(&mut self, x: i32, y: i32, z: i32, material: BlockId) {
        let idx = Self::index(x, y, z);
        let mut current = self.voxels[idx];
        current &= !MATERIAL_MASK;
        current |= ((material.as_u16() as u32) << MATERIAL_BIT) & MATERIAL_MASK;
        self.voxels[idx] = current;
        self.is_dirty = true;
        self.data_version += 1;
    }

    pub fn get_voxel_raw(&self, x: i32, y: i32, z: i32) -> u32 {
        if !Self::in_bounds(x, y, z) {
            return 0;
        }
        self.voxels[Self::index(x, y, z)]
    }

    pub fn set_voxel_batch(&mut self, voxel_data: &[u32]) {
        if voxel_data.len() != VOLUME as usize {
            return;
        }
        // Миграция старых сохранений: DoorUp (raw id 36) больше не существует
        // (верхняя половина двери теперь виртуальная от якоря Door=35).
        for (dst, &raw) in self.voxels.iter_mut().zip(voxel_data.iter()) {
            let id = raw & BLOCK_ID_MASK;
            if id == 36 {
                *dst = 0;
            } else if id == 35 {
                // Очищаем бит верхней части, если он случайно попал в variant.
                *dst = raw & !((crate::world::multiblock::DOOR_UPPER_BIT as u32) << VARIANT_BIT);
            } else {
                *dst = raw;
            }
        }
        self.is_dirty = true;
        self.data_version += 1;
        self.recalculate_non_air_count();
    }

    pub fn get_voxel_data(&self) -> &[u32] {
        &self.voxels
    }

    pub fn try_get_single_value(&self) -> Option<u32> {
        let single_value = self.voxels[0];
        for i in 1..VOLUME as usize {
            if self.voxels[i] != single_value {
                return None;
            }
        }
        Some(single_value)
    }

    pub fn fill_with_single_value(&mut self, value: u32) {
        self.voxels.iter_mut().for_each(|v| *v = value);
        self.is_dirty = true;
        self.data_version += 1;
        self.non_air_count = if value != 0 { VOLUME } else { 0 };
    }

    pub fn recalculate_empty(&mut self) {
        self.recalculate_non_air_count();
    }

    fn recalculate_non_air_count(&mut self) {
        let mut non_air_count = 0;
        for i in 0..VOLUME as usize {
            if self.voxels[i] != 0 {
                non_air_count += 1;
            }
        }
        self.non_air_count = non_air_count;
    }

    pub fn local_to_world_index(local_x: i32, local_y: i32, local_z: i32) -> usize {
        Self::index(local_x, local_y, local_z)
    }

    pub fn downsample_to_lod(&mut self, lod_level: i32) {
        if lod_level <= 0 {
            return;
        }
        let step = 1 << lod_level;
        let mut candidates = [0u32; 64];
        let mut result = vec![0u32; VOLUME as usize];
        for cz in (0..SIZE).step_by(step as usize) {
            for cy in (0..SIZE).step_by(step as usize) {
                for cx in (0..SIZE).step_by(step as usize) {
                    let mut count = 0;
                    let mut lz = 0;
                    while lz < step && cz + lz < SIZE {
                        let mut ly = 0;
                        while ly < step && cy + ly < SIZE {
                            let mut lx = 0;
                            while lx < step && cx + lx < SIZE {
                                candidates[count as usize] =
                                    self.get_voxel_raw(cx + lx, cy + ly, cz + lz);
                                count += 1;
                                lx += 1;
                            }
                            ly += 1;
                        }
                        lz += 1;
                    }

                    let mut maj = 0u32;
                    let mut maj_count = 0;
                    for i in 0..count {
                        if maj_count == 0 {
                            maj = candidates[i as usize];
                            maj_count = 1;
                        } else if candidates[i as usize] == maj {
                            maj_count += 1;
                        } else {
                            maj_count -= 1;
                        }
                    }

                    let mut lz = 0;
                    while lz < step && cz + lz < SIZE {
                        let mut ly = 0;
                        while ly < step && cy + ly < SIZE {
                            let mut lx = 0;
                            while lx < step && cx + lx < SIZE {
                                result[Self::index(cx + lx, cy + ly, cz + lz)] = maj;
                                lx += 1;
                            }
                            ly += 1;
                        }
                        lz += 1;
                    }
                }
            }
        }
        self.voxels = result;
        self.is_dirty = true;
        self.data_version += 1;
        self.recalculate_non_air_count();
    }
}
