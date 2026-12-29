use std::collections::HashSet;
use std::sync::atomic::Ordering;

use glam::{Vec2, Vec3};

use factoryzation_common::math::Vector3Int;
use factoryzation_common::world::Chunk;

use super::voxel_world_blocks::NEIGHBOR_OFFSETS;
use super::{
    PendingJob, VoxelWorld, MAX_CHUNK_Y, MAX_LOD_TRANSITIONS_PER_FRAME, MIN_CHUNK_Y,
};

const GEN_QUEUE_LIMIT: usize = 512;

struct ColumnResult {
    any_missing: bool,
    blocked: bool,
}

impl VoxelWorld {
    /// Принудительный сброс «всё загружено, можно пропускать» курсоров.
    /// Нужен хосту мультиплеера: когда клиент респавнится в новом месте, мир
    /// хоста мог ещё не иметь там чанков (его gen-стриминг крутился вокруг
    /// старой позиции). Без сброса `fully_loaded_r` стриминг считал бы кольца
    /// «уже полными» и не стал бы генерировать их в новой точке — клиент
    /// проваливался в вечную «чёрную дыру».
    pub fn reset_streaming_cursors(&self) {
        self.fully_loaded_r.store(-1, Ordering::Relaxed);
        self.force_lod_recalc.store(true, Ordering::Relaxed);
    }

    pub(crate) fn lod_for_distance(&self, dist_sq: i32) -> i32 {
        let sim = self.effective_simulation_distance();
        let sim_sq = sim * sim;
        if dist_sq <= sim_sq {
            return 0;
        }
        let total = sim + self.lod_distance();
        let total_sq = total * total;
        let d = dist_sq - sim_sq;
        let span = total_sq - sim_sq;
        if span <= 0 {
            return 0;
        }
        if d <= span / 2 {
            return 1;
        }
        2
    }

    /// Входит ли чанк в активное окно стриминга вокруг текущего чанка игрока
    /// (горизонтальный диск + вертикальные ±2 слоя). Используется, чтобы
    /// фоновые задания не догружали чанки, которые игрок уже не видит.
    pub(crate) fn is_coord_in_stream_window(&self, coord: Vector3Int) -> bool {
        let cursor = *self.gen_cursor_center.lock().unwrap();
        let radius = self.effective_simulation_distance() + self.lod_distance();
        let dx = coord.x - cursor.x;
        let dz = coord.z - cursor.z;
        if dx * dx + dz * dz > radius * radius {
            return false;
        }
        let min_y = MIN_CHUNK_Y.max(cursor.y - 2);
        let max_y = MAX_CHUNK_Y.min(cursor.y + 2);
        coord.y >= min_y && coord.y <= max_y
    }

    pub fn update_chunks_around_player(&self, player_pos: Vec3) {
        self.update_chunks_around_player_with_look(player_pos, Vec3::ZERO);
    }

    pub fn update_chunks_around_player_with_look(&self, player_pos: Vec3, look_dir: Vec3) {
        let player_chunk = Vector3Int::new(
            (player_pos.x.floor() as i32).div_euclid(Chunk::SIZE),
            (player_pos.y.floor() as i32).div_euclid(Chunk::SIZE),
            (player_pos.z.floor() as i32).div_euclid(Chunk::SIZE),
        );

        let moved_chunk = {
            let mut center = self.gen_cursor_center.lock().unwrap();
            if *center != player_chunk {
                *center = player_chunk;
                true
            } else {
                false
            }
        };

        let mut look_flat = Vec2::new(look_dir.x, look_dir.z);
        let look_len = look_flat.length();
        if look_len > 1e-4 {
            look_flat /= look_len;
        } else {
            look_flat = Vec2::ZERO;
        }
        *self.look_dir_flat.lock().unwrap() = look_flat;

        if moved_chunk {
            self.fully_loaded_r.store(-1, Ordering::Relaxed);
            // Игрок ушёл в другой чанк: старые дальние задания генерации
            // выкидываем, чтобы воркеры не тратили время на чанки вне нового
            // окна стриминга. Очередь заново наполнится ближайшими чанками
            // ниже в этом же кадре.
            let drained: Vec<PendingJob> = {
                let mut queue = self.gen_queue.lock().unwrap();
                std::mem::take(&mut *queue)
            };
            if !drained.is_empty() {
                let mut set = self.gen_queue_set.lock().unwrap();
                for job in &drained {
                    set.remove(&job.coord);
                }
                drop(set);
                // Снятые с очереди LOD-апгрейды должны быть заново
                // запланированы update_chunk_lod ниже в этом же кадре.
                let mut pending = self.pending_lod_zero.lock().unwrap();
                for job in drained {
                    pending.remove(&job.coord);
                }
            }
        }

        // Зона, которая в принципе может быть заполнена: на хосте/в одиночной
        // мир генерирует её сам, на клиенте — сервер шлёт по своему радиусу.
        let max_r = self.effective_simulation_distance() + self.lod_distance();

        // Когда все Евклид-кольца вокруг уже загружены и игрок не
        // перемещался — НЕ запускаем генерацию вообще. Без этого функция
        // каждый кадр доливала бы координаты, пока очередь не заполнится,
        // создавая бесконечную «догонялку»: gen-воркеры крутятся на пределе,
        // хотя вокруг всё уже сгенерировано (80% CPU).
        if !moved_chunk && self.fully_loaded_r.load(Ordering::Relaxed) >= max_r {
            // Чанки, ожидающие апгрейда с LOD > 0 на LOD 0, продолжаем
            // обрабатывать даже без смены чанка — иначе они застрянут
            // навсегда. НО ограничиваем вызов одним кадром после наполнения
            // очереди (иначе O(r²·Y) каждый кадр бесплатно).
            let pending_count = self.pending_lod_zero.lock().unwrap().len();
            if pending_count > 0 && !self.lod_upgrade_drain_frame.load(Ordering::Relaxed) {
                self.update_chunk_lod(player_chunk);
                self.lod_upgrade_drain_frame.store(true, Ordering::Relaxed);
            } else if pending_count == 0 {
                self.lod_upgrade_drain_frame.store(false, Ordering::Relaxed);
            }
            self.requeue_dirty_chunks();
            return;
        }

        self.ensure_ring_cache(max_r);

        // Центральная колонка (ox=0, oz=0) не входит ни в одно кольцо
        // (ensure_ring_cache пропускает (0,0)), поэтому генерируем её отдельно.
        self.process_chunk_column(player_chunk, 0, 0);

        let rings = self.ring_cache.lock().unwrap();
        let Some((_, rings)) = rings.as_ref() else {
            return;
        };

        let mut fully_loaded_r = self.fully_loaded_r.load(Ordering::Relaxed);
        let mut stop_scan = false;

        for r in 1..=max_r {
            if stop_scan {
                break;
            }
            let ring_coords = match rings.get(r as usize) {
                Some(c) if !c.is_empty() => c,
                _ => continue,
            };

            // Если всё Евклид-кольцо уже загружено, пропускаем вызовы
            // process_chunk_column целиком.
            if r <= fully_loaded_r {
                continue;
            }

            // Кольца заранее отсортированы по dist_sq (см. ensure_ring_cache),
            // поэтому обход идёт от ближайших чанков к дальним. Очередь
            // генерации при этом глобальная приоритетная — воркеры всегда
            // берут ближайшее задание, даже если игрок двигается.
            let mut ring_complete = true;
            for &(ox, oz) in ring_coords {
                let result = self.process_chunk_column(player_chunk, ox, oz);
                if result.any_missing {
                    ring_complete = false;
                }
                if result.blocked {
                    stop_scan = true;
                    break;
                }
            }

            if ring_complete && r == fully_loaded_r + 1 {
                fully_loaded_r = r;
            }

            // Очередь заполнена — дальние кольца в этом кадре не нужны:
            // следующая порция ближайших будет добавлена, как только воркеры
            // освободят место.
            if stop_scan || self.gen_queue_len() >= GEN_QUEUE_LIMIT {
                break;
            }
        }
        self.fully_loaded_r.store(fully_loaded_r, Ordering::Relaxed);

        // LOD и выгрузка зависят только от позиции чанка игрока, поэтому их
        // достаточно пересчитывать только при смене чанка, а не каждый кадр.
        if moved_chunk || self.force_lod_recalc.swap(false, Ordering::Relaxed) {
            self.update_chunk_lod(player_chunk);
            self.unload_distant_chunks(player_chunk);
        }

        // Доставляем чанки, пропущенные из-за backpressure очереди мешей.
        self.requeue_dirty_chunks();
    }

    fn process_chunk_column(&self, player_chunk: Vector3Int, ox: i32, oz: i32) -> ColumnResult {
        let min_y = MIN_CHUNK_Y.max(player_chunk.y - 2);
        let max_y = MAX_CHUNK_Y.min(player_chunk.y + 2);
        let mut result = ColumnResult {
            any_missing: false,
            blocked: false,
        };
        let dist_sq = ox * ox + oz * oz;
        let mut lod_level = self.lod_for_distance(dist_sq);
        lod_level = lod_level.min(self.max_lod_level());
        // Ближайшие по вертикали чанки ставим первыми, чтобы при упоре в
        // лимит очереди центр колонки не ждал дальних слоёв.
        let mut ys: Vec<i32> = (min_y..=max_y).collect();
        ys.sort_by_key(|&y| ((y - player_chunk.y).abs(), y));
        for y in ys {
            let coord = Vector3Int::new(player_chunk.x + ox, y, player_chunk.z + oz);
            let missing = {
                let chunks = self.chunks.lock().unwrap();
                !chunks.contains_key(&coord)
            } || self.is_expected_chunk(coord);
            if !missing {
                continue;
            }
            result.any_missing = true;

            let client = self.is_client_authoritative();
            if !client {
                let already_queued = self.gen_queue_set.lock().unwrap().contains(&coord);
                if !already_queued && self.gen_queue_len() >= GEN_QUEUE_LIMIT {
                    result.blocked = true;
                    break;
                }
            }
            self.enqueue_generation(coord, lod_level);
        }
        result
    }

    fn ensure_ring_cache(&self, max_r: i32) {
        {
            let cache = self.ring_cache.lock().unwrap();
            if let Some((cached_max, _)) = cache.as_ref() {
                if *cached_max == max_r {
                    return;
                }
            }
        }

        let max_r_sq = max_r * max_r;
        let mut rings: Vec<Vec<(i32, i32)>> = vec![Vec::new(); (max_r + 1) as usize];

        for oz in -max_r..=max_r {
            for ox in -max_r..=max_r {
                if ox == 0 && oz == 0 {
                    continue;
                }
                let dist_sq = ox * ox + oz * oz;
                if dist_sq > max_r_sq {
                    continue;
                }
                let mut r = (dist_sq as f32).sqrt() as i32;
                if r > max_r {
                    r = max_r;
                }
                rings[r as usize].push((ox, oz));
            }
        }

        // Внутри кольца — строго от ближайших к дальним (и стабильно по
        // координатам). Благодаря этому скан заполняет приоритетную очередь
        // в порядке неубывания расстояния и может остановиться на границе
        // бюджета, не пропуская ближние чанки.
        for ring in rings.iter_mut() {
            ring.sort_by_key(|&(ox, oz)| (ox * ox + oz * oz, ox, oz));
        }

        *self.ring_cache.lock().unwrap() = Some((max_r, rings));
    }

    fn update_chunk_lod(&self, player_chunk: Vector3Int) {
        let min_y = MIN_CHUNK_Y.max(player_chunk.y - 2);
        let max_y = MAX_CHUNK_Y.min(player_chunk.y + 2);
        let lod_radius = self.effective_simulation_distance() + self.lod_distance();

        let mut transitions: Vec<(Vector3Int, i32)> = Vec::new();

        for x in -lod_radius..=lod_radius {
            for y in min_y..=max_y {
                for z in -lod_radius..=lod_radius {
                    if x * x + z * z > lod_radius * lod_radius {
                        continue;
                    }

                    let coord =
                        Vector3Int::new(player_chunk.x + x, y, player_chunk.z + z);

                    let current_lod = self.get_lod(coord);

                    let dist_sq = x * x + z * z;
                    let mut desired_lod = self.lod_for_distance(dist_sq);
                    desired_lod = desired_lod.min(self.max_lod_level());

                    if current_lod == desired_lod {
                        continue;
                    }

                    if desired_lod == 0 && self.pending_lod_zero.lock().unwrap().contains(&coord) {
                        continue;
                    }

                    if current_lod == 0 && desired_lod > 0 {
                        self.chunk_lod.lock().unwrap().insert(coord, desired_lod);
                        let existing = {
                            let mut chunks = self.chunks.lock().unwrap();
                            chunks.get_mut(&coord).map(|existing| {
                                // LOD меняется без изменения вокселей — хост
                                // не слал бы повтор из-за того же
                                // data_version, поэтому форсируем инкремент
                                // в ХРАНИЛИЩЕ (не в клоне), чтобы меш-воркер
                                // принял новую версию.
                                existing.bump_data_version();
                                existing.is_dirty = true;
                                existing.clone()
                            })
                        };
                        if let Some(existing) = existing {
                            self.enqueue_mesh(&existing);
                        }
                        continue;
                    }

                    if current_lod > 0
                        && desired_lod == 0
                        && !self.pending_lod_zero.lock().unwrap().contains(&coord)
                    {
                        transitions.push((coord, dist_sq));
                    } else if current_lod == 0
                        && desired_lod == 0
                        && self.is_client_authoritative()
                        && !self.chunks.lock().unwrap().contains_key(&coord)
                    {
                        // Клиент и слот в радиусе сервера, но данных ещё нет —
                        // это не «пусто сгенерировано», а «нет в кэше + ещё не
                        // пришло». Ставим в очередь кэш-подъёма на будущее.
                        self.expected_server_chunks.lock().unwrap().insert(coord);
                    } else if current_lod > 0 && desired_lod > 0 && current_lod != desired_lod {
                        self.chunk_lod.lock().unwrap().insert(coord, desired_lod);
                        // Клиент: синтезируем чанк из кэша заново с новым
                        // step — воксельные данные LOD-чанка устарели, просто
                        // перемешировать старые блоки с другим шагом мало
                        // (получатся дыры).
                        if self.is_client_authoritative() {
                            if let Some(this) = self.this_weak.upgrade() {
                                std::thread::spawn(move || {
                                    this.build_client_lod_chunk(coord, desired_lod);
                                });
                            }
                        } else {
                            let existing = {
                                let mut chunks = self.chunks.lock().unwrap();
                                chunks.get_mut(&coord).map(|existing| {
                                    existing.is_dirty = true;
                                    existing.clone()
                                })
                            };
                            if let Some(existing) = existing {
                                self.enqueue_mesh(&existing);
                            }
                        }
                    }
                }
            }
        }

        if transitions.len() > 1 {
            transitions.sort_by_key(|t| t.1);
        }

        let mut processed = 0;
        for (coord, _) in transitions.iter() {
            if processed >= MAX_LOD_TRANSITIONS_PER_FRAME {
                break;
            }
            if self.pending_lod_zero.lock().unwrap().contains(coord) {
                continue;
            }

            if self.is_client_authoritative() {
                // На клиенте сервер сам присылает LOD0, когда игрок подойдёт.
                // Кэш используется ТОЛЬКО для LOD>0 (`build_client_lod_chunk`),
                // здесь просто помечаем «ожидаем сервер» — идти дальше некуда.
                self.expected_server_chunks.lock().unwrap().insert(*coord);
                continue;
            }

            self.pending_lod_zero.lock().unwrap().insert(*coord);
            self.enqueue_generation(*coord, 0);
            processed += 1;
            self.lod_upgrade_drain_frame.store(false, Ordering::Relaxed);
        }
    }

    pub(crate) fn enqueue_generation(&self, coord: Vector3Int, lod_level: i32) {
        {
            let chunks = self.chunks.lock().unwrap();
            if chunks.contains_key(&coord) && !self.pending_lod_zero.lock().unwrap().contains(&coord)
            {
                return;
            }
        }
        if !self.gen_queue_set.lock().unwrap().insert(coord) {
            return;
        }

        if let Some(profiler) = &self.profiler {
            profiler.add_gen_enqueue(1);
        }

        if self.is_client_authoritative() {
            // Клиент не генерирует и ничего не запрашивает: сервер сам
            // решает, что прислать. Чанк помечаем как «ожидающий», чтобы
            // `process_chunk_column` мог его переспросить при необходимости.
            self.expected_server_chunks.lock().unwrap().insert(coord);
            if lod_level > 0 {
                self.gen_queue_set.lock().unwrap().remove(&coord);
                // Кэш-декод чанка — на фоне, чтобы не дёргать синхронный
                // I/O с главного потока. Запускаем один раз на координату:
                // иначе каждый кадр порождал бы новый поток на тот же чанк.
                let should_spawn = self.client_lod_requested.lock().unwrap().insert(coord);
                if should_spawn {
                    if let Some(this) = self.this_weak.upgrade() {
                        std::thread::spawn(move || {
                            this.build_client_lod_chunk(coord, lod_level);
                        });
                    } else {
                        self.client_lod_requested.lock().unwrap().remove(&coord);
                    }
                }
            }
            return;
        }

        let job = PendingJob {
            coord,
            lod_level,
            seq: self.next_queue_seq(),
        };
        self.gen_queue.lock().unwrap().push(job);
        self.gen_queue_cv.notify_one();
    }

    pub fn remesh_neighbors(&self, coord: Vector3Int) {
        // Соседи, которым нужен ремеш, помечаются dirty и ставятся в очередь
        // через `enqueue_mesh` (с единым лимитом/дедупом).
        for offset in NEIGHBOR_OFFSETS.iter() {
            let neighbor = Vector3Int::new(coord.x + offset.x, coord.y + offset.y, coord.z + offset.z);
            let chunk = {
                let mut chunks = self.chunks.lock().unwrap();
                match chunks.get_mut(&neighbor) {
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

    fn unload_distant_chunks(&self, player_chunk: Vector3Int) {
        let unload_distance = self.effective_simulation_distance() + self.lod_distance() + 2;
        let unload_dist_sq = unload_distance * unload_distance;

        let mut unload_buffer: Vec<Vector3Int> = Vec::new();
        {
            let chunks = self.chunks.lock().unwrap();
            for key in chunks.keys() {
                let dx = key.x - player_chunk.x;
                let dz = key.z - player_chunk.z;
                if dx * dx + dz * dz > unload_dist_sq {
                    unload_buffer.push(*key);
                    continue;
                }

                // Выгружаем чанки вне вертикальных границ мира (под «дном» или
                // выше максимальной высоты) — они пустые и не нужны.
                if key.y < MIN_CHUNK_Y || key.y > MAX_CHUNK_Y {
                    unload_buffer.push(*key);
                }
            }
        }
        let unloaded: HashSet<Vector3Int> = unload_buffer.iter().copied().collect();

        for key in unload_buffer {
            let removed = self.chunks.lock().unwrap().remove(&key).is_some();
            if !removed {
                continue;
            }
            self.chunk_meshes.lock().unwrap().remove(&key);
            self.updated_meshes.lock().unwrap().remove(&key);
            self.mesh_queue_set.lock().unwrap().remove(&key);
            self.dirty_pending.lock().unwrap().remove(&key);
            self.gen_queue_set.lock().unwrap().remove(&key);
            self.chunk_lod.lock().unwrap().remove(&key);
            self.pending_lod_zero.lock().unwrap().remove(&key);
            self.expected_server_chunks.lock().unwrap().remove(&key);
            self.client_lod_requested.lock().unwrap().remove(&key);

            let handlers = self.on_chunk_unloaded.lock().unwrap();
            for h in handlers.iter() {
                h(key);
            }
        }

        if !unloaded.is_empty() {
            // Убираем из очередей задания на уже выгруженные чанки, иначе
            // они занимают лимит очереди и тратят время воркеров впустую.
            self.mesh_queue
                .lock()
                .unwrap()
                .retain(|job| !unloaded.contains(&job.coord));
            self.gen_queue
                .lock()
                .unwrap()
                .retain(|job| !unloaded.contains(&job.coord));
        }
    }
}
