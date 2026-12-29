use std::sync::atomic::Ordering;
use std::sync::Arc;
use std::time::Instant;

use glam::Vec3;

use factoryzation_common::math::Vector3Int;
use factoryzation_common::world::{BlockId, Chunk};

use super::voxel_world_blocks::NEIGHBOR_OFFSETS;
use super::voxel_world_meshing::chunk_has_solid_face;
use super::{VoxelWorld, MIN_CHUNK_Y, MAX_CHUNK_Y};

impl VoxelWorld {
    /// Задание gen-воркера: сгенерировать/поднять чанк и поставить его на меш.
    pub(crate) fn process_gen_job(&self, coord: Vector3Int, _queued_lod: i32) {
        self.gen_queue_set.lock().unwrap().remove(&coord);

        let is_lod_upgrade = self.pending_lod_zero.lock().unwrap().contains(&coord);
        let exists_in_chunks = self.chunks.lock().unwrap().contains_key(&coord);

        if exists_in_chunks && !is_lod_upgrade {
            // Уже загружен (например, запрос параллельно). Выкидываем
            // дубликат, чтобы backpressure-счётчик оставался честным.
            if let Some(profiler) = &self.profiler {
                profiler.add_gen_duplicate();
            }
            return;
        }

        // Задание могло пролежать в очереди, пока игрок ушёл в другой чанк:
        // не генерируем чанки вне текущего окна стриминга (игрок их не
        // видит, а генерация стоит CPU) и не держим устаревший LOD.
        let cursor = *self.gen_cursor_center.lock().unwrap();
        let dx = coord.x - cursor.x;
        let dz = coord.z - cursor.z;
        if !self.is_coord_in_stream_window(coord) {
            if is_lod_upgrade {
                self.pending_lod_zero.lock().unwrap().remove(&coord);
            }
            return;
        }
        let desired_lod = self
            .lod_for_distance(dx * dx + dz * dz)
            .min(self.max_lod_level());
        let lod_level = if is_lod_upgrade {
            if desired_lod > 0 {
                // Игрок уже отошёл — полный LOD0 больше не нужен.
                self.pending_lod_zero.lock().unwrap().remove(&coord);
                return;
            }
            0
        } else {
            desired_lod
        };

        let generator = match &self.generator {
            Some(g) => g,
            None => return,
        };

        let start = Instant::now();
        let saved = self.saved_chunk_data.lock().unwrap().remove(&coord);
        let from_saved = saved.is_some();

        let (mut chunk, saplings) = if let Some(voxel_data) = saved {
            let mut chunk = Chunk::new(coord);
            chunk.set_voxel_batch(&voxel_data);
            (chunk, Vec::new())
        } else if is_lod_upgrade || lod_level <= 0 {
            generator.generate_chunk(coord)
        } else {
            generator.generate_lod_chunk(coord, lod_level)
        };

        if let Some(profiler) = &self.profiler {
            profiler.add_background("Gen", start.elapsed().as_secs_f64() * 1000.0);
            profiler.add_gen_total();
        }

        // Пока чанк генерировался, игрок мог уйти в другой чанк. Не
        // вставляем результат вне актуального окна стриминга — иначе
        // в мире копятся загруженные, но невидимые чанки.
        if !self.is_coord_in_stream_window(coord) {
            if is_lod_upgrade {
                self.pending_lod_zero.lock().unwrap().remove(&coord);
            }
            if from_saved {
                self.saved_chunk_data
                    .lock()
                    .unwrap()
                    .insert(coord, chunk.get_voxel_data().to_vec());
            }
            return;
        }

        if is_lod_upgrade {
            self.pending_lod_zero.lock().unwrap().remove(&coord);
        }

        self.grow_world_trees(&mut chunk, coord, &saplings);

        {
            let mut chunks = self.chunks.lock().unwrap();
            chunks.insert(coord, chunk.clone());
        }
        {
            let mut lod = self.chunk_lod.lock().unwrap();
            if is_lod_upgrade {
                lod.remove(&coord);
            } else if lod_level > 0 {
                lod.insert(coord, lod_level);
            } else {
                lod.remove(&coord);
            }
        }
        self.enqueue_mesh(&chunk);

        // Раньше каждый сгенерированный чанк помечал ВСЕХ 6 соседей dirty —
        // это давало каскад до 1024 dirty за одну генерацию. Мешер смотрит
        // на соседа только через блоки на грани, поэтому помечаем лишь тех
        // соседей, у которых эта грань реально может измениться (в новом
        // чанке есть не-Air блоки вдоль этой грани ИЛИ чанк вообще пуст —
        // LOD-апгрейд может полностью сменить профиль грани).
        let is_empty = chunk.is_empty();
        for (i, offset) in NEIGHBOR_OFFSETS.iter().enumerate() {
            let neighbor = Vector3Int::new(coord.x + offset.x, coord.y + offset.y, coord.z + offset.z);
            if self.pending_lod_zero.lock().unwrap().contains(&neighbor) {
                continue;
            }
            if is_lod_upgrade {
                if self.chunk_lod.lock().unwrap().get(&neighbor).copied().unwrap_or(0) > 0 {
                    continue;
                }
                if is_empty {
                    continue;
                }
            } else if !is_empty && !chunk_has_solid_face(&chunk, i) {
                continue;
            }

            let n_chunk = {
                let mut chunks = self.chunks.lock().unwrap();
                match chunks.get_mut(&neighbor) {
                    Some(n) if !n.is_dirty => {
                        n.is_dirty = true;
                        Some(n.clone())
                    }
                    _ => None,
                }
            };
            if let Some(n_chunk) = n_chunk {
                self.enqueue_mesh(&n_chunk);
            }
        }

        self.mark_meshes_updated();
        self.last_gen_progress_tick
            .store(Instant::now().elapsed().as_millis() as i32, Ordering::Relaxed);
    }

    /// Растит деревья в только что сгенерированном чанке по точкам саженцев
    /// из генератора (либо сканируя чанк на блоки Sapling).
    pub(crate) fn grow_world_trees(
        &self,
        chunk: &mut Chunk,
        coord: Vector3Int,
        saplings: &[(i32, i32, i32)],
    ) {
        let tree_growth = self.tree_growth.lock().unwrap();

        if !saplings.is_empty() {
            for &(wx, wy, wz) in saplings {
                let lx = wx - coord.x * Chunk::SIZE;
                let ly = wy - coord.y * Chunk::SIZE;
                let lz = wz - coord.z * Chunk::SIZE;
                if chunk.get_voxel(lx, ly, lz) == BlockId::Sapling {
                    chunk.set_voxel(lx, ly, lz, BlockId::Air);
                    tree_growth.instant_grow_tree(wx, wy, wz, chunk);
                }
            }
            return;
        }

        let origin_x = coord.x * Chunk::SIZE;
        let origin_y = coord.y * Chunk::SIZE;
        let origin_z = coord.z * Chunk::SIZE;

        for z in 0..Chunk::SIZE {
            for y in 0..Chunk::SIZE {
                for x in 0..Chunk::SIZE {
                    if chunk.get_voxel(x, y, z) == BlockId::Sapling {
                        chunk.set_voxel(x, y, z, BlockId::Air);
                        tree_growth.instant_grow_tree(origin_x + x, origin_y + y, origin_z + z, chunk);
                    }
                }
            }
        }
    }

    pub fn update_tree_growth(&self, delta_time: f32, player_pos: Vec3) {
        let dirty_coords: Vec<Vector3Int> = {
            let mut tree_growth = self.tree_growth.lock().unwrap();
            if !tree_growth.has_pending_growth() {
                return;
            }

            let mut get = |x: i32, y: i32, z: i32| self.get_block(x, y, z);
            let mut set = |x: i32, y: i32, z: i32, b: BlockId| self.set_block(x, y, z, b);

            let changed = tree_growth.update(
                delta_time,
                &mut get,
                &mut set,
                player_pos,
                self.simulation_distance(),
            );
            if !changed {
                return;
            }
            tree_growth.get_dirty_chunks().iter().copied().collect()
        };

        for coord in dirty_coords {
            let chunk = {
                let mut chunks = self.chunks.lock().unwrap();
                match chunks.get_mut(&coord) {
                    Some(c) => {
                        c.is_dirty = true;
                        c.clone()
                    }
                    None => continue,
                }
            };
            self.enqueue_mesh(&chunk);
        }
    }

    /// Только хост/одиночная. На клиенте генератор отсутствует — метод
    /// вернёт 0 (клиентская точка спавна приходит с сервера через Respawn).
    pub fn get_surface_height(&self, x: i32, z: i32) -> i32 {
        self.generator
            .as_ref()
            .map(|g| g.get_surface_height(x, z))
            .unwrap_or(0)
    }

    /// Генерирует до `count` чанков (колонки X/Z по квадрату вокруг
    /// `center_chunk`, все Y в `[MinChunkY..MaxChunkY]`) в собственном пуле
    /// потоков — параллельно с обычной стриминг-генерацией, не забивая её
    /// канал. Безопасно вызывать с главного потока; повторный вызов во время
    /// работы игнорируется. Останавливается через
    /// [`stop_pregeneration`](Self::stop_pregeneration).
    pub fn start_pregeneration(&self, count: i32, center_chunk: Vector3Int) {
        if self.is_pregenerating() {
            return;
        }

        let mut coords: Vec<Vector3Int> = Vec::with_capacity((count * 6).min(1 << 20) as usize);
        let mut r = 0;
        while (coords.len() as i32) < count && r <= 2048 {
            if r == 0 {
                self.collect_pregen_column(&mut coords, center_chunk, 0, 0, count);
                r += 1;
                continue;
            }
            // Квадратное кольцо радиуса r: чанки генерируются от центра наружу.
            let mut x = -r;
            while x <= r && (coords.len() as i32) < count {
                self.collect_pregen_column(&mut coords, center_chunk, x, -r, count);
                x += 1;
            }
            let mut z = -r + 1;
            while z <= r && (coords.len() as i32) < count {
                self.collect_pregen_column(&mut coords, center_chunk, r, z, count);
                z += 1;
            }
            let mut x = r - 1;
            while x >= -r && (coords.len() as i32) < count {
                self.collect_pregen_column(&mut coords, center_chunk, x, r, count);
                x -= 1;
            }
            let mut z = r - 1;
            while z >= -r + 1 && (coords.len() as i32) < count {
                self.collect_pregen_column(&mut coords, center_chunk, -r, z, count);
                z -= 1;
            }
            r += 1;
        }

        if coords.is_empty() {
            return;
        }

        let Some(this) = self.this_weak.upgrade() else {
            return;
        };
        self.pregen_total.store(coords.len() as i32, Ordering::Relaxed);
        self.pregen_done.store(0, Ordering::Relaxed);
        self.pregen_cancel.store(false, Ordering::Relaxed);
        self.pregen_running.store(true, Ordering::Relaxed);

        let gen_thread_count = this.gen_threads.lock().unwrap().len().max(1);
        std::thread::Builder::new()
            .name("PregenWorker".to_string())
            .spawn(move || {
                // Параллельно с обычной стриминг-генерацией: свой пул потоков.
                std::thread::scope(|scope| {
                    let chunk_size = coords.len().div_ceil(gen_thread_count).max(1);
                    for part in coords.chunks(chunk_size) {
                        let this = Arc::clone(&this);
                        let part = part.to_vec();
                        scope.spawn(move || {
                            for coord in part {
                                if this.pregen_cancel.load(Ordering::Relaxed) {
                                    return;
                                }
                                this.pregenerate_single_chunk(coord);
                                this.pregen_done.fetch_add(1, Ordering::Relaxed);
                            }
                        });
                    }
                });
                this.pregen_running.store(false, Ordering::Relaxed);
            })
            .ok();
    }

    pub fn stop_pregeneration(&self) {
        self.pregen_cancel.store(true, Ordering::Relaxed);
    }

    /// Синхронно генерирует чанки вокруг указанной позиции (в блоках).
    /// Только хост/одиночная — на клиенте генератора нет, вызов no-op.
    /// Используется перед спавном игрока, чтобы `get_block` возвращал
    /// реальные блоки, а не Air из-за незагруженных чанков. Радиус задаётся
    /// в чанках (по умолчанию 2 — достаточно для спавна).
    pub fn preload_chunks_around(&self, block_x: i32, block_z: i32, chunk_radius: i32) {
        if self.generator.is_none() {
            return;
        }
        let cx = block_x.div_euclid(Chunk::SIZE);
        let cz = block_z.div_euclid(Chunk::SIZE);

        for ox in -chunk_radius..=chunk_radius {
            for oz in -chunk_radius..=chunk_radius {
                let coord_x = cx + ox;
                let coord_z = cz + oz;
                for y in MIN_CHUNK_Y..=MAX_CHUNK_Y {
                    let coord = Vector3Int::new(coord_x, y, coord_z);
                    if self.chunks.lock().unwrap().contains_key(&coord) {
                        continue;
                    }
                    if self.pending_lod_zero.lock().unwrap().contains(&coord) {
                        continue;
                    }

                    let generator = self.generator.as_ref().unwrap();
                    let saved = self.saved_chunk_data.lock().unwrap().remove(&coord);
                    let (mut chunk, saplings) = if let Some(voxel_data) = saved {
                        let mut chunk = Chunk::new(coord);
                        chunk.set_voxel_batch(&voxel_data);
                        (chunk, Vec::new())
                    } else {
                        generator.generate_chunk(coord)
                    };

                    self.grow_world_trees(&mut chunk, coord, &saplings);
                    {
                        let mut chunks = self.chunks.lock().unwrap();
                        chunks.insert(coord, chunk.clone());
                    }
                    self.chunk_lod.lock().unwrap().remove(&coord);
                    self.enqueue_mesh(&chunk);
                }
            }
        }
    }

    fn collect_pregen_column(
        &self,
        coords: &mut Vec<Vector3Int>,
        center: Vector3Int,
        ox: i32,
        oz: i32,
        limit: i32,
    ) {
        for y in MIN_CHUNK_Y..=MAX_CHUNK_Y {
            if coords.len() as i32 >= limit {
                return;
            }
            let coord = Vector3Int::new(center.x + ox, y, center.z + oz);
            if self.chunks.lock().unwrap().contains_key(&coord) {
                continue;
            }
            if self.pending_lod_zero.lock().unwrap().contains(&coord) {
                continue;
            }
            if coords.contains(&coord) {
                continue;
            }
            coords.push(coord);
        }
    }

    /// Зеркало логики gen-воркера (generate_chunk + деревья + регистрация),
    /// но без канала: предгенерация имеет свой приоритетный поток-пул.
    fn pregenerate_single_chunk(&self, coord: Vector3Int) {
        if self.pending_lod_zero.lock().unwrap().contains(&coord) {
            return;
        }
        if self.chunks.lock().unwrap().contains_key(&coord) {
            return;
        }

        let generator = match &self.generator {
            Some(g) => g,
            None => return,
        };
        let saved = self.saved_chunk_data.lock().unwrap().remove(&coord);
        let (mut chunk, saplings) = if let Some(voxel_data) = saved {
            let mut chunk = Chunk::new(coord);
            chunk.set_voxel_batch(&voxel_data);
            (chunk, Vec::new())
        } else {
            generator.generate_chunk(coord)
        };

        self.grow_world_trees(&mut chunk, coord, &saplings);
        {
            let mut chunks = self.chunks.lock().unwrap();
            chunks.insert(coord, chunk.clone());
        }
        self.chunk_lod.lock().unwrap().remove(&coord);
        self.enqueue_mesh(&chunk);
    }
}

/// Эквивалент проверки списка накопленных координат предгенерации.
#[allow(dead_code)]
fn self_contains(coords: &[Vector3Int], coord: Vector3Int) -> bool {
    coords.contains(&coord)
}
