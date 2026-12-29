use factoryzation_common::world::BlockId;

use super::noise::simplex3d;

const WORLD_BOTTOM: i32 = -64;

/// Параметры одной рудной жлы.
#[derive(Clone, Copy)]
struct OreVein {
    block: BlockId,
    cell_size: i32,
    min_y: i32,
    max_y: i32,
    seed_offset: i32,
    core_radius: f64,
    outer_radius: f64,
    threshold: f64,
    noise_freq: f64,
    vein_chance: f64,
}

/// Генератор рудных жил на основе сетки центров.
///
/// Алгоритм:
/// 1. Мир разбит на ячейки фиксированного размера (`cell_size`).
/// 2. Каждая ячейка детерминированно содержит центр жилы с вероятностью
///    `vein_chance` (хеш координат ячейки + сид).
/// 3. Вокруг центра формируется жила: `core_radius` — гарантированное ядро
///    из руды, `outer_radius` — область с шумовой модуляцией.
/// 4. Гарантия: одиночных блоков руды быть не может (~19 блоков минимум).
/// 5. Детерминированность: один и тот же сид + позиция = одинаковый результат.
pub struct OreGenerator {
    seed: i32,
    veins: [OreVein; 3],
}

impl OreGenerator {
    pub fn new(seed: i32) -> Self {
        Self {
            seed,
            veins: [
                // Уголь — часто, крупные жилы ближе к поверхности.
                OreVein {
                    block: BlockId::CoalOre,
                    cell_size: 12,
                    min_y: WORLD_BOTTOM,
                    max_y: 96,
                    seed_offset: 1300,
                    core_radius: 1.5,
                    outer_radius: 8.0,
                    threshold: 0.55,
                    noise_freq: 0.12,
                    vein_chance: 0.15,
                },
                // Медь — средне, средние жилы.
                OreVein {
                    block: BlockId::CopperOre,
                    cell_size: 16,
                    min_y: WORLD_BOTTOM,
                    max_y: 64,
                    seed_offset: 5700,
                    core_radius: 1.5,
                    outer_radius: 7.0,
                    threshold: 0.56,
                    noise_freq: 0.13,
                    vein_chance: 0.10,
                },
                // Железо — реже, мелкие жилы на глубине.
                OreVein {
                    block: BlockId::IronOre,
                    cell_size: 20,
                    min_y: WORLD_BOTTOM,
                    max_y: 48,
                    seed_offset: 9100,
                    core_radius: 1.5,
                    outer_radius: 6.0,
                    threshold: 0.58,
                    noise_freq: 0.14,
                    vein_chance: 0.07,
                },
            ],
        }
    }

    /// Тип руды для данного каменного блока, либо `Dustone`.
    pub fn get_ore(&self, x: i32, y: i32, z: i32) -> BlockId {
        for vein in &self.veins {
            if y < vein.min_y || y > vein.max_y {
                continue;
            }

            let cell_x = floor_div(x, vein.cell_size);
            let cell_y = floor_div(y, vein.cell_size);
            let cell_z = floor_div(z, vein.cell_size);
            let cell_radius = (vein.outer_radius / vein.cell_size as f64).ceil() as i32;

            for cx_off in -cell_radius..=cell_radius {
                for cy_off in -cell_radius..=cell_radius {
                    for cz_off in -cell_radius..=cell_radius {
                        let cx = cell_x + cx_off;
                        let cy = cell_y + cy_off;
                        let cz = cell_z + cz_off;

                        let hseed = self.seed.wrapping_add(vein.seed_offset);

                        if cell_chance(cx, cy, cz, hseed) > vein.vein_chance {
                            continue;
                        }

                        let (off_x, off_y, off_z) = cell_offset(cx, cy, cz, hseed.wrapping_add(9999));

                        let center_x = cx as f64 * vein.cell_size as f64 + off_x * vein.cell_size as f64;
                        let center_y = cy as f64 * vein.cell_size as f64 + off_y * vein.cell_size as f64;
                        let center_z = cz as f64 * vein.cell_size as f64 + off_z * vein.cell_size as f64;

                        let diff_x = x as f64 - center_x;
                        let diff_y = y as f64 - center_y;
                        let diff_z = z as f64 - center_z;
                        let dist_sq = diff_x * diff_x + diff_y * diff_y + diff_z * diff_z;

                        // Ядро жилы — всегда руда.
                        if dist_sq < vein.core_radius * vein.core_radius {
                            return vein.block;
                        }

                        let outer_radius_sq = vein.outer_radius * vein.outer_radius;
                        if dist_sq >= outer_radius_sq {
                            continue;
                        }

                        // Внешняя область: falloff по расстоянию + шум для
                        // естественной формы.
                        let dist = dist_sq.sqrt();
                        let falloff =
                            1.0 - (dist - vein.core_radius) / (vein.outer_radius - vein.core_radius);

                        let nx = (x as f64 + self.seed as f64 + vein.seed_offset as f64) * vein.noise_freq;
                        let ny = (y as f64 + vein.seed_offset as f64) * vein.noise_freq;
                        let nz = (z as f64 + self.seed as f64 + vein.seed_offset as f64) * vein.noise_freq;
                        let noise = (simplex3d(nx, ny, nz) + 1.0) * 0.5;

                        if falloff * 0.6 + noise * 0.4 > vein.threshold {
                            return vein.block;
                        }
                    }
                }
            }
        }

        BlockId::Dustone
    }
}

fn floor_div(a: i32, b: i32) -> i32 {
    if a >= 0 {
        a / b
    } else {
        -1 + (a + 1) / b
    }
}

/// Хеш координат ячейки (murmur-подобный, как в C# с unchecked-оверфлоу).
fn cell_hash(x: i32, y: i32, z: i32, seed: i32) -> i32 {
    let mut h = seed;
    h ^= x.wrapping_mul(374761393);
    h ^= y.wrapping_mul(668265263);
    h ^= z.wrapping_mul(2147483647);
    h = (h ^ (h >> 16)).wrapping_mul(0x45d9f3b);
    h = (h ^ (h >> 16)).wrapping_mul(0x45d9f3b);
    h ^ (h >> 16)
}

fn cell_chance(x: i32, y: i32, z: i32, seed: i32) -> f64 {
    (cell_hash(x, y, z, seed) & 0x7FFFFFFF) as f64 / i32::MAX as f64
}

/// Случайный сдвиг центра жилы внутри ячейки: (ox, oy, oz) ∈ [0,1)³.
fn cell_offset(cx: i32, cy: i32, cz: i32, seed: i32) -> (f64, f64, f64) {
    let mut h = seed;
    h ^= (cx as u32).wrapping_mul(2654435761) as i32;
    h ^= (cy as u32).wrapping_mul(2246822519) as i32;
    h ^= (cz as u32).wrapping_mul(3266489917) as i32;
    h = (h ^ (h >> 13)).wrapping_mul(1274126177);
    h ^= h >> 16;
    let ox = (h & 0xFFFF) as f64 / 65536.0;

    let mut h = seed.wrapping_add(9999);
    h ^= cx.wrapping_mul(16807);
    h ^= cy.wrapping_mul(48271);
    h ^= cz.wrapping_mul(69621);
    h = (h ^ (h >> 13)).wrapping_mul(1103515245);
    h ^= h >> 16;
    let oy = (h & 0xFFFF) as f64 / 65536.0;

    let mut h = seed.wrapping_add(19937);
    h ^= cx.wrapping_mul(214013);
    h ^= cy.wrapping_mul(2531011);
    h ^= cz.wrapping_mul(1560077);
    h = (h ^ (h >> 13)).wrapping_mul(214013);
    h ^= h >> 16;
    let oz = (h & 0xFFFF) as f64 / 65536.0;

    (ox, oy, oz)
}
