use std::collections::HashMap;
use std::time::{Duration, Instant};

use glam::Vec3;
use rand::Rng;

/// Кратность сдвига размеру чанка — `Chunk.Size` (см. AGENTS.md).
const CHUNK_SIZE: f32 = 32.0;

/// Хост: пер-игроковая координатная обфускация с ротацией.
/// Каждому игроку выдаётся персональный случайный сдвиг (чанк-выровненный,
/// кратен `Chunk.Size`), который ротируется раз в 5 минут.
/// Все позиции/чанки/выстрелы, отправляемые клиенту, складываются с его
/// сдвигом; приходящие от клиента пакеты — симметрично очищаются вычитанием.
///
/// КРИТИЧНО: вертикаль (Y) никогда не сдвигается — мир ограничен по высоте,
/// ненулевой Y-сдвиг выносит серверные слои за границу клиентского мира.
pub struct CoordObfuscator {
    rotation_interval: Duration,
    range_xz: f32,
    offsets: HashMap<i32, (Vec3, Instant)>,

    /// Счётчик ротаций: инкремент при каждой смене offset'а. Уходит
    /// клиенту внутри ChunkData/ServerState; клиент сравнивает со своим
    /// последним значением и по смене сбрасывает всё пространство.
    version: i32,
}

impl Default for CoordObfuscator {
    fn default() -> Self {
        Self::new()
    }
}

impl CoordObfuscator {
    pub fn new() -> Self {
        Self {
            rotation_interval: Duration::from_secs(5 * 60),
            range_xz: 10_000.0,
            offsets: HashMap::new(),
            version: 0,
        }
    }

    pub fn version(&self) -> i32 {
        self.version
    }

    /// Текущий сдвиг игрока (создаёт/ротирует при необходимости).
    pub fn get(&mut self, player_id: i32) -> Vec3 {
        let now = Instant::now();
        match self.offsets.get(&player_id) {
            Some((offset, next_rotation)) if now >= *next_rotation => {
                let offset = self.random_offset();
                self.offsets
                    .insert(player_id, (offset, now + self.rotation_interval));
                self.version += 1;
                offset
            }
            Some((offset, _)) => *offset,
            None => {
                let offset = self.random_offset();
                self.offsets
                    .insert(player_id, (offset, now + self.rotation_interval));
                offset
            }
        }
    }

    pub fn try_get(&self, player_id: i32) -> Option<Vec3> {
        self.offsets.get(&player_id).map(|(offset, _)| *offset)
    }

    pub fn remove(&mut self, player_id: i32) {
        self.offsets.remove(&player_id);
    }

    fn random_offset(&self) -> Vec3 {
        let mut rng = rand::thread_rng();
        // Сдвиг в диапазоне [-RangeXZ, +RangeXZ] по обеим горизонтальным осям.
        let x = rng.gen_range(-self.range_xz..=self.range_xz);
        let z = rng.gen_range(-self.range_xz..=self.range_xz);
        // КРИТИЧНО #1: offset кратен Chunk.Size, иначе send-сдвиг (Round для
        // чанков) и recv-сдвиг (сырой offset) разойдутся — мир «моргает».
        let ix = (x / CHUNK_SIZE).round() * CHUNK_SIZE;
        let iz = (z / CHUNK_SIZE).round() * CHUNK_SIZE;
        // КРИТИЧНО #2: Y не сдвигаем никогда (см. doc-комментарий класса).
        Vec3::new(ix, 0.0, iz)
    }
}
