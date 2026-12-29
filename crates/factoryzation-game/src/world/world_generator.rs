use factoryzation_common::math::Vector3Int;
use factoryzation_common::world::{BlockId, Chunk};

use super::cave_generator::CaveGenerator;
use super::noise::octave_noise;
use super::ore_generator::OreGenerator;

/// Детерминированный ГПСЧ (xorshift64*) — замена `System.Random` для
/// раскладки деревьев: одинаковый сид + координаты чанка = одинаковые деревья.
struct Rng(u64);

impl Rng {
    fn new(seed: i64) -> Self {
        // Ненулевое состояние обязательно.
        Self((seed as u64).wrapping_mul(0x9E3779B97F4A7C15) | 1)
    }

    /// Следующее значение в `[0, bound)` (bound > 0).
    fn next_range(&mut self, bound: i32) -> i32 {
        let mut x = self.0;
        x ^= x >> 12;
        x ^= x << 25;
        x ^= x >> 27;
        self.0 = x;
        let value = x.wrapping_mul(0x2545F4914F6CDD1D);
        ((value >> 33) % bound as u64) as i32
    }
}

#[derive(Clone, Debug, PartialEq)]
pub struct WorldGeneratorSettings {
    pub seed: i32,
    pub terrain_frequency: f64,
    pub terrain_height: f64,
    pub sea_level: i32,
    pub octaves: i32,
    pub persistence: f64,
    pub lacunarity: f64,
    pub cave_scale: f64,
}

impl Default for WorldGeneratorSettings {
    fn default() -> Self {
        Self {
            seed: 42,
            terrain_frequency: 0.005,
            terrain_height: 64.0,
            sea_level: 32,
            octaves: 6,
            persistence: 0.5,
            lacunarity: 2.0,
            cave_scale: 1.0,
        }
    }
}

pub struct WorldGenerator {
    seed: i32,
    terrain_frequency: f64,
    terrain_height: f64,
    sea_level: i32,
    octaves: i32,
    persistence: f64,
    lacunarity: f64,

    cave_generator: CaveGenerator,
    ore_generator: OreGenerator,

    pub settings: WorldGeneratorSettings,
}

impl WorldGenerator {
    pub fn with_seed(seed: i32) -> Self {
        Self::new(WorldGeneratorSettings {
            seed,
            ..Default::default()
        })
    }

    pub fn new(settings: WorldGeneratorSettings) -> Self {
        let seed = settings.seed;
        let cave_generator = CaveGenerator::new(seed, settings.sea_level, settings.cave_scale as f32);
        let ore_generator = OreGenerator::new(seed);
        Self {
            seed,
            terrain_frequency: settings.terrain_frequency,
            terrain_height: settings.terrain_height,
            sea_level: settings.sea_level,
            octaves: settings.octaves,
            persistence: settings.persistence,
            lacunarity: settings.lacunarity,
            cave_generator,
            ore_generator,
            settings,
        }
    }

    pub fn get_surface_height(&self, x: i32, z: i32) -> i32 {
        let nx = (x as f64 + self.seed as f64) * self.terrain_frequency;
        let nz = (z as f64 + self.seed as f64) * self.terrain_frequency;

        let height = octave_noise(nx, 0.0, nz, self.octaves, self.persistence, self.lacunarity);
        let height = (height + 1.0) * 0.5;

        (height * self.terrain_height) as i32 + 8
    }

    /// Генерация чанка: ландшафт (камень/земля/трава) + вода на уровне моря.
    /// `saplings` — точки будущих деревьев в мировых координатах.
    pub fn generate_chunk(&self, coord: Vector3Int) -> (Chunk, Vec<(i32, i32, i32)>) {
        let mut chunk = Chunk::new(coord);

        // Фаза 1: ландшафт + камень.
        for z in 0..Chunk::SIZE {
            for x in 0..Chunk::SIZE {
                let world_x = coord.x * Chunk::SIZE + x;
                let world_z = coord.z * Chunk::SIZE + z;

                let surface_height = self.get_surface_height(world_x, world_z);
                let depth_jitter = self.cave_generator.get_depth_jitter(world_x, world_z);

                for y in 0..Chunk::SIZE {
                    let world_y = coord.y * Chunk::SIZE + y;
                    let mut block = self.generate_base_block(world_x, world_y, world_z, surface_height);

                    if block == BlockId::Dustone {
                        if self
                            .cave_generator
                            .is_cave_carved(world_x, world_y, world_z, surface_height, depth_jitter)
                        {
                            block = BlockId::Air;
                        } else {
                            block = self.ore_generator.get_ore(world_x, world_y, world_z);
                        }
                    }

                    chunk.set_voxel(x, y, z, block);
                }
            }
        }

        let saplings = self.generate_trees(&mut chunk, coord);

        chunk.recalculate_empty();
        chunk.is_dirty = true;
        (chunk, saplings)
    }

    fn generate_base_block(&self, x: i32, y: i32, z: i32, surface_height: i32) -> BlockId {
        // Временные параллельные стены для теста wall-run.
        if (0..100).contains(&z) && (1..=120).contains(&y) {
            if x == 0 {
                return BlockId::Dustone;
            }
            if x == 4 {
                return BlockId::Dustone;
            }
        }

        if y > surface_height {
            if y <= self.sea_level {
                return BlockId::Water;
            }
            return BlockId::Air;
        }

        if y == surface_height {
            if surface_height <= self.sea_level + 1 {
                return BlockId::Sand;
            }
            return BlockId::Grass;
        }

        if y > surface_height - 4 {
            if surface_height <= self.sea_level + 1 {
                return BlockId::Sand;
            }
            return BlockId::Dirt;
        }

        if y <= 2 {
            return BlockId::Dustone;
        }

        if y <= -64 {
            return BlockId::Air;
        }

        BlockId::Dustone
    }

    /// Упрощённая генерация чанка для удалённых LOD-уровней: ландшафт по
    /// хайтмапу без пещер и руд, но С деревьями. Каждая супер-ячейка
    /// (step³) заполняется одним блоком.
    pub fn generate_lod_chunk(&self, coord: Vector3Int, lod_level: i32) -> (Chunk, Vec<(i32, i32, i32)>) {
        let step = 1 << lod_level;
        let mut chunk = Chunk::new(coord);

        let mut cz = 0;
        while cz < Chunk::SIZE {
            let mut cy = 0;
            while cy < Chunk::SIZE {
                let mut cx = 0;
                while cx < Chunk::SIZE {
                    let world_x = coord.x * Chunk::SIZE + cx + step / 2;
                    let world_y = coord.y * Chunk::SIZE + cy + step / 2;
                    let world_z = coord.z * Chunk::SIZE + cz + step / 2;

                    let surface_height = self.get_surface_height(world_x, world_z);
                    let block = self.generate_base_block(world_x, world_y, world_z, surface_height);

                    let mut lz = 0;
                    while lz < step && cz + lz < Chunk::SIZE {
                        let mut ly = 0;
                        while ly < step && cy + ly < Chunk::SIZE {
                            let mut lx = 0;
                            while lx < step && cx + lx < Chunk::SIZE {
                                chunk.set_voxel(cx + lx, cy + ly, cz + lz, block);
                                lx += 1;
                            }
                            ly += 1;
                        }
                        lz += 1;
                    }

                    cx += step;
                }
                cy += step;
            }
            cz += step;
        }

        let saplings = self.generate_trees(&mut chunk, coord);

        chunk.recalculate_empty();
        chunk.is_dirty = true;
        (chunk, saplings)
    }

    pub fn generate_trees(
        &self,
        chunk: &mut Chunk,
        chunk_coord: Vector3Int,
    ) -> Vec<(i32, i32, i32)> {
        let mut saplings = Vec::new();
        let mut tree_rng = Rng::new(
            self.seed as i64
                + chunk_coord.x as i64 * 1000
                + chunk_coord.z as i64,
        );

        let tree_count = tree_rng.next_range(4);

        for _ in 0..tree_count {
            let tx = 2 + tree_rng.next_range(Chunk::SIZE - 4);
            let tz = 2 + tree_rng.next_range(Chunk::SIZE - 4);
            let world_x = chunk_coord.x * Chunk::SIZE + tx;
            let world_z = chunk_coord.z * Chunk::SIZE + tz;

            let surface_height = self.get_surface_height(world_x, world_z);

            if surface_height <= self.sea_level + 2 {
                continue;
            }
            if surface_height >= chunk_coord.y * Chunk::SIZE + Chunk::SIZE {
                continue;
            }
            if surface_height < chunk_coord.y * Chunk::SIZE {
                continue;
            }

            let local_y = surface_height - chunk_coord.y * Chunk::SIZE;
            if local_y < 1 || local_y >= Chunk::SIZE - 15 {
                continue;
            }

            if chunk.get_voxel(tx, local_y, tz) != BlockId::Grass {
                continue;
            }

            chunk.set_voxel(tx, local_y + 1, tz, BlockId::Sapling);
            saplings.push((world_x, local_y + 1 + chunk_coord.y * Chunk::SIZE, world_z));
        }
        saplings
    }
}
