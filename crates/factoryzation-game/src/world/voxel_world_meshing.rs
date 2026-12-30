use std::collections::HashSet;
use std::time::Instant;

use factoryzation_common::math::Vector3Int;
use factoryzation_common::world::{multiblock, BlockId, Chunk, ChunkMesher};

use super::voxel_world_blocks::NEIGHBOR_OFFSETS;
use super::{
    priority_score_for, ChunkMeshData, MAX_REQUEUES_PER_FRAME, MESH_QUEUE_LIMIT, PendingJob,
    VoxelWorld,
};

impl VoxelWorld {
    /// Воркер построения мешей: вынимает ближайший к игроку чанк из очереди
    /// и строит геометрию.
    ///
    /// В C# очередь хранит ссылку на тот же объект `Chunk`, что и `_chunks`,
    /// поэтому воркер видит свежие данные и сбрасывает `IsDirty` прямо в
    /// хранилище. В Rust очередь несёт клон, поэтому:
    /// 1) снимок всегда берётся из актуального `chunks`, а не из сообщения;
    /// 2) `is_dirty` сбрасывается у сохранённого чанка;
    /// 3) результат публикуется, только если версия чанка не изменилась во
    ///    время построения меша (иначе более новый воркер уже поставил
    ///    свежий меш, а устаревший не должен его затирать).
    pub(crate) fn process_mesh_job(&self, coord: Vector3Int) {
        self.mesh_queue_set.lock().unwrap().remove(&coord);

        let chunk = {
            let mut chunks = self.chunks.lock().unwrap();
            match chunks.get_mut(&coord) {
                Some(stored) => {
                    stored.is_dirty = false;
                    stored.clone()
                }
                None => return,
            }
        };

        if chunk.is_empty() {
            if !self.publish_mesh_if_current(&coord, chunk.data_version, None) {
                return;
            }
        } else {
            let start = Instant::now();
            let mesh = self.generate_chunk_mesh(&chunk);
            if let Some(profiler) = &self.profiler {
                profiler.add_background("Mesh", start.elapsed().as_secs_f64() * 1000.0);
            }
            if !self.publish_mesh_if_current(&coord, chunk.data_version, Some(mesh)) {
                return;
            }
        }
        self.mark_meshes_updated();
    }

    /// Публикует готовый меш (или его отсутствие для пустого чанка), только
    /// если в хранилище всё ещё лежит та же версия чанка.
    fn publish_mesh_if_current(
        &self,
        coord: &Vector3Int,
        version: i32,
        mesh: Option<ChunkMeshData>,
    ) -> bool {
        {
            let chunks = self.chunks.lock().unwrap();
            let Some(current) = chunks.get(coord) else {
                return false;
            };
            if current.data_version != version {
                return false;
            }
        }

        let mut meshes = self.chunk_meshes.lock().unwrap();
        let mesh = match mesh {
            None => {
                meshes.remove(coord);
                let lod = self.get_lod(*coord);
                ChunkMeshData {
                    vertices: Vec::new(),
                    indices: Vec::new(),
                    vertex_count: 0,
                    index_count: 0,
                    lod_level: lod,
                }
            }
            Some(mesh) => {
                meshes.insert(*coord, mesh.clone());
                mesh
            }
        };
        drop(meshes);
        // Храним только последнюю версию меша на координату: старые
        // результаты, не попавшие на GPU, не должны тратить upload-бюджет
        // и тем более перерисовывать чанк устаревшей геометрией.
        self.updated_meshes
            .lock()
            .unwrap()
            .insert(*coord, (version, mesh));
        true
    }

    /// Лимит защищает только размер `mesh_queue_set` (дедуп-множества), но
    /// НЕ должен блокировать запись в канал: иначе чанк оказывается в
    /// множестве, но не в канале, и меш-воркер его никогда не заберёт
    /// («призрачный» pending, из-за которого меш-воркеры простаивают).
    /// Поэтому при превышении лимита чанк НЕ добавляем в множество, а кладём
    /// в `dirty_pending` — он остаётся dirty и будет доставлен
    /// [`requeue_dirty_chunks`](Self::requeue_dirty_chunks), когда очередь спадёт.
    pub(crate) fn enqueue_mesh(&self, chunk: &Chunk) {
        let coord = chunk.chunk_coord;
        let job = PendingJob {
            coord,
            lod_level: 0,
            seq: self.next_queue_seq(),
        };
        let (center, look) = self.priority_context();
        let mut evicted = None;
        let mut rejected = false;
        {
            let mut queue = self.mesh_queue.lock().unwrap();
            let mut set = self.mesh_queue_set.lock().unwrap();
            if set.contains(&coord) {
                return;
            }
            if queue.len() >= MESH_QUEUE_LIMIT {
                // Очередь переполнена: если новый чанк ближе к игроку, чем
                // самый дальний ждущий, вытесняем дальний. Иначе кладём новый
                // в dirty_pending (он останется dirty и будет доставлен позже).
                let new_score = priority_score_for(coord, center, look);
                let worst = queue
                    .iter()
                    .enumerate()
                    .max_by_key(|(_, job)| {
                        (priority_score_for(job.coord, center, look), job.seq)
                    })
                    .map(|(i, job)| (i, *job, priority_score_for(job.coord, center, look)));
                if let Some((worst_idx, worst_job, worst_score)) = worst {
                    if new_score < worst_score {
                        queue.swap_remove(worst_idx);
                        set.remove(&worst_job.coord);
                        set.insert(coord);
                        queue.push(job);
                        evicted = Some(worst_job.coord);
                    } else {
                        rejected = true;
                    }
                } else {
                    rejected = true;
                }
            } else if set.insert(coord) {
                queue.push(job);
            }
        }
        if let Some(evicted_coord) = evicted {
            // Вытесненный чанк мог быть ещё не отмечен dirty (свежая
            // генерация) — помечаем, чтобы requeue_dirty_chunks его поднял.
            let marked = {
                let mut chunks = self.chunks.lock().unwrap();
                match chunks.get_mut(&evicted_coord) {
                    Some(c) => {
                        c.is_dirty = true;
                        true
                    }
                    None => false,
                }
            };
            if marked {
                self.dirty_pending.lock().unwrap().insert(evicted_coord);
            }
            self.mesh_queue_cv.notify_one();
        } else if rejected {
            self.dirty_pending.lock().unwrap().insert(coord);
        } else {
            self.mesh_queue_cv.notify_one();
        }
    }

    /// Доставляет пропущенные из-за backpressure dirty-чанки без полного
    /// перебора `chunks` каждый кадр. Лимит на число requeue за кадр — иначе
    /// при массовой пометке dirty (новый чанк → 6 соседей) один кадр пытался
    /// влить сотни мешей, и upload мешей спайкил.
    pub fn requeue_dirty_chunks(&self) {
        if self.mesh_queue_set.lock().unwrap().len() >= MESH_QUEUE_LIMIT {
            return;
        }

        let mut to_requeue: Vec<Vector3Int> = {
            let pending = self.dirty_pending.lock().unwrap();
            pending.iter().copied().collect()
        };
        if to_requeue.is_empty() {
            return;
        }

        // Dirty-чанки доставляем ближайшими к игроку первыми, а не в
        // произвольном HashSet-порядке.
        let (center, look) = self.priority_context();
        to_requeue.sort_by_key(|&c| (priority_score_for(c, center, look), c.x, c.y, c.z));
        to_requeue.truncate(MAX_REQUEUES_PER_FRAME);

        for coord in to_requeue {
            let is_dirty = {
                let chunks = self.chunks.lock().unwrap();
                chunks.get(&coord).is_some_and(|c| c.is_dirty)
            };
            if !is_dirty {
                self.dirty_pending.lock().unwrap().remove(&coord);
                continue;
            }

            let inserted = {
                let mut set = self.mesh_queue_set.lock().unwrap();
                if set.contains(&coord) {
                    self.dirty_pending.lock().unwrap().remove(&coord);
                    continue;
                }
                if set.len() >= MESH_QUEUE_LIMIT {
                    break;
                }
                set.insert(coord)
            };
            if inserted {
                self.dirty_pending.lock().unwrap().remove(&coord);
                let job = PendingJob {
                    coord,
                    lod_level: 0,
                    seq: self.next_queue_seq(),
                };
                self.mesh_queue.lock().unwrap().push(job);
                self.mesh_queue_cv.notify_one();
            }
        }
    }

    pub(crate) fn chunk_coord_from_world(wx: i32, wy: i32, wz: i32) -> Vector3Int {
        Vector3Int::new(
            wx.div_euclid(Chunk::SIZE),
            wy.div_euclid(Chunk::SIZE),
            wz.div_euclid(Chunk::SIZE),
        )
    }

    fn generate_chunk_mesh(&self, chunk: &Chunk) -> ChunkMeshData {
        let current = self.chunks.lock().unwrap().get(&chunk.chunk_coord).cloned();
        if let Some(current) = current {
            if current.data_version != chunk.data_version {
                // Слот уже занят другой версией чанка.
                return ChunkMeshData {
                    vertices: Vec::new(),
                    indices: Vec::new(),
                    vertex_count: 0,
                    index_count: 0,
                    lod_level: self.get_lod(chunk.chunk_coord),
                };
            }
        }

        self.ensure_face_neighbors_exist(chunk);

        let snapshot: HashSet<(i32, i32, i32)> =
            self.exposed_log_tops.lock().unwrap().clone();
        let lod = self.get_lod(chunk.chunk_coord);
        let ox = chunk.world_origin.x as i32;
        let oy = chunk.world_origin.y as i32;
        let oz = chunk.world_origin.z as i32;

        // Быстрый резолвер: локальные соседи чанка берутся из массива
        // вокселей напрямую (O(1)), межчанковые границы — из уже
        // загруженных соседей (O(1) lookup). Все 6 гарантированно существуют
        // благодаря `ensure_face_neighbors_exist`.
        let raw_block_at = |wx: i32, wy: i32, wz: i32| -> BlockId {
            let lx = wx - ox;
            let ly = wy - oy;
            let lz = wz - oz;
            if (0..Chunk::SIZE).contains(&lx)
                && (0..Chunk::SIZE).contains(&ly)
                && (0..Chunk::SIZE).contains(&lz)
            {
                return chunk.get_voxel(lx, ly, lz);
            }

            let nc = Self::chunk_coord_from_world(wx, wy, wz);
            if let Some(n_chunk) = self.chunks.lock().unwrap().get(&nc) {
                return n_chunk.get_voxel(
                    wx - nc.x * Chunk::SIZE,
                    wy - nc.y * Chunk::SIZE,
                    wz - nc.z * Chunk::SIZE,
                );
            }
            BlockId::Air
        };
        let raw_variant_at = |wx: i32, wy: i32, wz: i32| -> u16 {
            let lx = wx - ox;
            let ly = wy - oy;
            let lz = wz - oz;
            if (0..Chunk::SIZE).contains(&lx)
                && (0..Chunk::SIZE).contains(&ly)
                && (0..Chunk::SIZE).contains(&lz)
            {
                return chunk.get_variant(lx, ly, lz);
            }

            let nc = Self::chunk_coord_from_world(wx, wy, wz);
            if let Some(n_chunk) = self.chunks.lock().unwrap().get(&nc) {
                return n_chunk.get_variant(
                    wx - nc.x * Chunk::SIZE,
                    wy - nc.y * Chunk::SIZE,
                    wz - nc.z * Chunk::SIZE,
                );
            }
            0
        };
        let local_get = |wx: i32, wy: i32, wz: i32| -> BlockId {
            let raw = raw_block_at(wx, wy, wz);
            if raw != BlockId::Air {
                return raw;
            }
            match multiblock::resolve_virtual(
                |x, y, z| raw_block_at(x, y, z),
                |x, y, z| raw_variant_at(x, y, z),
                wx,
                wy,
                wz,
            ) {
                Some(part) => part.block,
                None => BlockId::Air,
            }
        };

        let mut mesh = ChunkMesher::generate_mesh(chunk, &local_get, &snapshot, lod);
        mesh.lod_level = lod;
        mesh
    }

    fn ensure_face_neighbors_exist(&self, chunk: &Chunk) {
        // Раньше здесь синхронно вызывался `get_or_create_chunk`, который
        // генерировал соседей (причём всегда LOD0 и даже на радиус +1 за
        // пределами стриминга) прямо в меш-воркере. Это ломало приоритеты
        // загрузки и тратило CPU на чанки, которые игрок не видит. Теперь
        // недостающий сосед лишь ставится в общую приоритетную очередь
        // генерации и только если он входит в активное окно стриминга.
        let cc = chunk.chunk_coord;
        let cursor = *self.gen_cursor_center.lock().unwrap();
        let radius = self.effective_simulation_distance() + self.lod_distance();
        let radius_sq = radius * radius;
        let min_y = super::MIN_CHUNK_Y.max(cursor.y - 2);
        let max_y = super::MAX_CHUNK_Y.min(cursor.y + 2);

        for offset in NEIGHBOR_OFFSETS.iter() {
            let nc = Vector3Int::new(cc.x + offset.x, cc.y + offset.y, cc.z + offset.z);
            if self.chunks.lock().unwrap().contains_key(&nc) {
                continue;
            }
            if nc.y < min_y || nc.y > max_y {
                continue;
            }
            let dx = nc.x - cursor.x;
            let dz = nc.z - cursor.z;
            let dist_sq = dx * dx + dz * dz;
            if dist_sq > radius_sq {
                continue;
            }
            if !self.is_client_authoritative() {
                let lod = self
                    .lod_for_distance(dist_sq)
                    .min(self.max_lod_level());
                self.enqueue_generation(nc, lod);
            }
        }
    }

    pub fn get_lod(&self, coord: Vector3Int) -> i32 {
        self.chunk_lod.lock().unwrap().get(&coord).copied().unwrap_or(0)
    }

    /// Забирает не больше `max_count` мешей за вызов. Остаток остаётся в
    /// `updated_meshes` и будет обработан следующими вызовами (распределяем
    /// стоимость загрузки буфера по кадрам, убирая worst-frame спайки).
    pub fn consume_updated_meshes(&self, output: &mut Vec<(Vector3Int, ChunkMeshData)>, max_count: usize) -> bool {
        output.clear();
        if max_count == 0 {
            return false;
        }
        let (center, look) = self.priority_context();
        let mut selected: Vec<(Vector3Int, i32, ChunkMeshData)> = Vec::new();
        {
            let mut queue = self.updated_meshes.lock().unwrap();
            if queue.is_empty() {
                return false;
            }
            let mut order: Vec<(i64, i32, Vector3Int)> = queue
                .iter()
                .map(|(&coord, (version, _))| {
                    (
                        priority_score_for(coord, center, look),
                        *version,
                        coord,
                    )
                })
                .collect();
            order.sort_by(|a, b| {
                a.0.cmp(&b.0)
                    .then_with(|| a.1.cmp(&b.1))
                    .then_with(|| (a.2.x, a.2.y, a.2.z).cmp(&(b.2.x, b.2.y, b.2.z)))
            });
            for (_, _, coord) in order.into_iter().take(max_count) {
                if let Some((version, mesh)) = queue.remove(&coord) {
                    selected.push((coord, version, mesh));
                }
            }
        }

        // Отбрасываем меши, чей чанк уже выгружен или успел измениться,
        // чтобы на GPU не попала геометрия несуществующего/старого чанка.
        for (coord, version, mesh) in selected {
            let current = self
                .chunks
                .lock()
                .unwrap()
                .get(&coord)
                .map(|c| c.data_version);
            if current == Some(version) {
                output.push((coord, mesh));
            }
        }
        !output.is_empty()
    }

    /// Возвращает меш в очередь загрузки (для time-budgeted upload).
    /// Может вызываться только если [`consume_updated_meshes`](Self::consume_updated_meshes)
    /// вернул true.
    pub fn requeue_mesh_upload(&self, item: (Vector3Int, ChunkMeshData)) {
        let (coord, mesh) = item;
        let version = match self.chunks.lock().unwrap().get(&coord) {
            Some(chunk) => chunk.data_version,
            None => return,
        };
        self.updated_meshes
            .lock()
            .unwrap()
            .entry(coord)
            .or_insert((version, mesh));
        self.mark_meshes_updated();
    }
}

/// Есть ли в чанке хотя бы один не-Air блок на грани, обращённой к соседу
/// (`NEIGHBOR_OFFSETS[face_index]`). Мешер трогает соседа только через эти
/// блоки — если по грани Air, ремеш соседа не нужен.
pub(crate) fn chunk_has_solid_face(chunk: &Chunk, face_index: usize) -> bool {
    let s = Chunk::SIZE;
    let (mut x0, mut y0, mut z0) = (0, 0, 0);
    let (mut x1, mut y1, mut z1) = (s - 1, s - 1, s - 1);
    match face_index {
        0 => x0 = s - 1, // +X
        1 => x1 = 0,     // -X
        2 => y0 = s - 1, // +Y
        3 => y1 = 0,     // -Y
        4 => z0 = s - 1, // +Z
        5 => z1 = 0,     // -Z
        _ => return true,
    }
    for z in z0..=z1 {
        for y in y0..=y1 {
            for x in x0..=x1 {
                if chunk.get_voxel(x, y, z) != BlockId::Air {
                    return true;
                }
            }
        }
    }
    false
}
