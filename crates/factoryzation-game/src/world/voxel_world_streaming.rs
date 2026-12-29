use std::sync::atomic::Ordering;

use glam::{Vec2, Vec3};

use factoryzation_common::math::Vector3Int;
use factoryzation_common::world::Chunk;

use super::voxel_world_blocks::NEIGHBOR_OFFSETS;
use super::{VoxelWorld, MAX_CHUNK_Y, MAX_LOD_TRANSITIONS_PER_FRAME, MIN_CHUNK_Y};

const GEN_QUEUE_LIMIT: usize = 512;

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

    fn lod_for_distance(&self, dist_sq: i32) -> i32 {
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

    pub fn update_chunks_around_player(&self, player_pos: Vec3) {
        self.update_chunks_around_player_with_look(player_pos, Vec3::ZERO);
    }

    pub fn update_chunks_around_player_with_look(&self, player_pos: Vec3, look_dir: Vec3) {
        let player_chunk = Vector3Int::new(
            (player_pos.x.floor() as i32).div_euclid(Chunk::SIZE),
            (player_pos.y.floor() as i32).div_euclid(Chunk::SIZE),
            (player_pos.z.floor() as i32).div_euclid(Chunk::SIZE),
        );

        let moved_chunk = *self.gen_cursor_center.lock().unwrap() != player_chunk;
        if moved_chunk {
            *self.gen_cursor_center.lock().unwrap() = player_chunk;
            self.fully_loaded_r.store(-1, Ordering::Relaxed);
        }

        let mut look_flat = Vec2::new(look_dir.x, look_dir.z);
        let look_len = look_flat.length();
        if look_len > 1e-4 {
            look_flat /= look_len;
        }
        let has_look = look_len > 1e-4;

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

        let fully_loaded_r = self.fully_loaded_r.load(Ordering::Relaxed);
        let mut fully_loaded_r = fully_loaded_r;

        for r in 1..=max_r {
            let ring_coords = match rings.get(r as usize) {
                Some(c) if !c.is_empty() => c,
                _ => continue,
            };

            // Если всё Евклид-кольцо уже загружено, пропускаем построение/
            // сортировку и вызовы process_chunk_column целиком — это убирает
            // почти всю работу, когда мир вокруг загружен.
            if r <= fully_loaded_r {
                if r == fully_loaded_r + 1 {
                    fully_loaded_r = r;
                }
                continue;
            }

            let mut ring: Vec<(i32, i32, f32)> = ring_coords
                .iter()
                .map(|&(ox, oz)| {
                    let look_bonus = if has_look {
                        (ox as f32 * look_flat.x + oz as f32 * look_flat.y) * 0.5
                    } else {
                        0.0
                    };
                    (ox, oz, -(r as f32) + look_bonus)
                })
                .collect();
            // Сортировка по убыванию приоритета (ближайшие/перед взглядом —
            // первые).
            ring.sort_by(|a, b| b.2.partial_cmp(&a.2).unwrap_or(std::cmp::Ordering::Equal));

            // Важно: Евклид-кольцо обрабатывается ЦЕЛИКОМ (все направления
            // радиуса r), иначе при заполнении очереди в неё попадут только
            // чанки из начала отсортированного списка (перед взглядом), а
            // позади образуется стабильная «дыра», которая никогда не
            // сгенерируется.
            let mut ring_touched = false;
            for &(ox, oz, _) in &ring {
                if self.process_chunk_column(player_chunk, ox, oz) {
                    ring_touched = true;
                }
            }

            // Если кольцо целиком уже было загружено — запоминаем, что все
            // кольца <= r загружены.
            if !ring_touched && r == fully_loaded_r + 1 {
                fully_loaded_r = r;
            }

            // Лимит проверяем ПОСЛЕ полного кольца: так все направления
            // радиуса r попадают в очередь, и позади не образуется «дыра».
            if self.gen_queue_set.lock().unwrap().len() >= GEN_QUEUE_LIMIT {
                break;
            }
        }
        drop(rings);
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

    /// Возвращает true, если что-то было поставлено в очередь генерации.
    fn process_chunk_column(&self, player_chunk: Vector3Int, ox: i32, oz: i32) -> bool {
        let min_y = MIN_CHUNK_Y.max(player_chunk.y - 2);
        let max_y = MAX_CHUNK_Y.min(player_chunk.y + 2);
        let mut added_any = false;
        let dist_sq = ox * ox + oz * oz;
        let mut lod_level = self.lod_for_distance(dist_sq);
        lod_level = lod_level.min(self.max_lod_level());
        for y in min_y..=max_y {
            let coord = Vector3Int::new(player_chunk.x + ox, y, player_chunk.z + oz);
            let missing = {
                let chunks = self.chunks.lock().unwrap();
                !chunks.contains_key(&coord)
            } || self.is_expected_chunk(coord);
            if missing {
                self.enqueue_generation(coord, lod_level);
                added_any = true;
            }
        }
        added_any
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

    fn enqueue_generation(&self, coord: Vector3Int, lod_level: i32) {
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
                // I/O с главного потока. Когда (и если) придёт настоящий
                // чанк от сервера — `apply_server_chunk` просто перезапишет
                // слот.
                if let Some(this) = self.this_weak.upgrade() {
                    std::thread::spawn(move || {
                        this.build_client_lod_chunk(coord, lod_level);
                    });
                }
            }
            return;
        }

        if self.gen_tx.send((coord, lod_level)).is_ok() {
            self.gen_channel_len.fetch_add(1, Ordering::Relaxed);
        }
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

        for key in unload_buffer {
            let removed = self.chunks.lock().unwrap().remove(&key).is_some();
            if !removed {
                continue;
            }
            self.chunk_meshes.lock().unwrap().remove(&key);
            self.mesh_queue_set.lock().unwrap().remove(&key);
            self.dirty_pending.lock().unwrap().remove(&key);
            self.gen_queue_set.lock().unwrap().remove(&key);
            self.chunk_lod.lock().unwrap().remove(&key);
            self.pending_lod_zero.lock().unwrap().remove(&key);
            self.expected_server_chunks.lock().unwrap().remove(&key);

            let handlers = self.on_chunk_unloaded.lock().unwrap();
            for h in handlers.iter() {
                h(key);
            }
        }
    }
}
