use glam::Vec3;

use factoryzation_common::math::Vector3Int;
use factoryzation_common::world::{BlockId, BlockRegistry, Chunk};

use super::VoxelWorld;

const RANDOM_TICK_INTERVAL: f32 = 0.1;

/// 24 соседа для «распространения» травы: все смещения 3×3×3 без центра и
/// без чисто вертикальных (только ±Y).
fn init_spread_neighbors() -> Vec<(i32, i32, i32)> {
    let mut list = Vec::with_capacity(24);
    for dx in -1..=1 {
        for dy in -1..=1 {
            for dz in -1..=1 {
                if dx == 0 && dy == 0 && dz == 0 {
                    continue;
                }
                if dx == 0 && (dy == 1 || dy == -1) && dz == 0 {
                    continue;
                }
                list.push((dx, dy, dz));
            }
        }
    }
    list
}

/// Детерминированный ГПСЧ для random-tick (xorshift32, сид — тикаемый счётчик).
struct Rng(u32);

impl Rng {
    fn next_range(&mut self, bound: i32) -> i32 {
        let mut x = self.0;
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        self.0 = x;
        (x % bound as u32) as i32
    }
}

/// Случайные тики блоков: рост травы на земле.
///
/// 6 обновлений на чанк сохраняем (статистический баланс роста травы).
/// Вместо 6 `get_block` подряд на одном блоке (спайк в кадре) — 1 тик на
/// чанк × 6 разных тиков (round-robin): каждый тик чанк получает 1 блок,
/// итого 6 блоков за 6 тиков (0.6 с). Спайк исчезает, частота не меняется.
/// LOD>0 чанкам тики не нужны — пропускаем.
pub struct BlockUpdateManager {
    tick_timer: f32,
    rng: Rng,
    spread_neighbors: Vec<(i32, i32, i32)>,
    valid_neighbors: Vec<(i32, i32, i32)>,
}

impl Default for BlockUpdateManager {
    fn default() -> Self {
        Self::new()
    }
}

impl BlockUpdateManager {
    pub fn new() -> Self {
        Self {
            tick_timer: 0.0,
            // Сид: время — чтобы трава росла «живо», а не одинаково.
            rng: Rng(0xC0FFEE ^ std::time::SystemTime::now()
                .duration_since(std::time::UNIX_EPOCH)
                .map(|d| d.subsec_nanos())
                .unwrap_or(1)),
            spread_neighbors: init_spread_neighbors(),
            valid_neighbors: Vec::with_capacity(24),
        }
    }

    pub fn update(
        &mut self,
        delta_time: f32,
        world: &VoxelWorld,
        player_pos: Vec3,
        simulation_distance: i32,
    ) {
        self.tick_timer += delta_time;
        if self.tick_timer < RANDOM_TICK_INTERVAL {
            return;
        }
        self.tick_timer -= RANDOM_TICK_INTERVAL;

        let player_chunk_x = (player_pos.x / Chunk::SIZE as f32).floor() as i32;
        let player_chunk_z = (player_pos.z / Chunk::SIZE as f32).floor() as i32;
        let sim_dist_sq = simulation_distance * simulation_distance;

        let loaded: Vec<Vector3Int> = world.loaded_chunk_coords();
        for coord in loaded {
            if world.get_lod(coord) > 0 {
                continue;
            }
            let dx = coord.x - player_chunk_x;
            let dz = coord.z - player_chunk_z;
            if dx * dx + dz * dz > sim_dist_sq {
                continue;
            }

            let origin_x = coord.x * Chunk::SIZE;
            let origin_y = coord.y * Chunk::SIZE;
            let origin_z = coord.z * Chunk::SIZE;

            let lx = self.rng.next_range(Chunk::SIZE);
            let ly = self.rng.next_range(Chunk::SIZE);
            let lz = self.rng.next_range(Chunk::SIZE);

            let wx = origin_x + lx;
            let wy = origin_y + ly;
            let wz = origin_z + lz;

            let block = world.get_block(wx, wy, wz);
            if block == BlockId::Grass {
                Self::tick_grass(world, &self.spread_neighbors, &mut self.valid_neighbors, &mut self.rng, wx, wy, wz);
            }
        }
    }

    #[allow(clippy::too_many_arguments)]
    fn tick_grass(
        world: &VoxelWorld,
        spread_neighbors: &[(i32, i32, i32)],
        valid_neighbors: &mut Vec<(i32, i32, i32)>,
        rng: &mut Rng,
        wx: i32,
        wy: i32,
        wz: i32,
    ) {
        let above = world.get_block(wx, wy + 1, wz);
        if BlockRegistry::is_solid(above) {
            world.set_block(wx, wy, wz, BlockId::Dirt);
            return;
        }

        valid_neighbors.clear();
        for &(dx, dy, dz) in spread_neighbors {
            let nx = wx + dx;
            let ny = wy + dy;
            let nz = wz + dz;

            if world.get_block(nx, ny, nz) != BlockId::Dirt {
                continue;
            }
            if BlockRegistry::is_solid(world.get_block(nx, ny + 1, nz)) {
                continue;
            }
            valid_neighbors.push((dx, dy, dz));
        }

        if valid_neighbors.is_empty() {
            return;
        }

        let (ndx, ndy, ndz) = valid_neighbors[rng.next_range(valid_neighbors.len() as i32) as usize];
        world.set_block(wx + ndx, wy + ndy, wz + ndz, BlockId::Grass);
    }
}
