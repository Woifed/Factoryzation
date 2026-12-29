use std::collections::HashSet;
use std::time::Instant;

use factoryzation_common::math::Vector3Int;
use factoryzation_common::world::{BlockId, Chunk, ChunkMesher};

use super::voxel_world_blocks::NEIGHBOR_OFFSETS;
use super::{ChunkMeshData, MAX_REQUEUES_PER_FRAME, MESH_QUEUE_LIMIT, VoxelWorld};

impl VoxelWorld {
    fn try_get_gen_channel_count(&self) -> usize {
        self.gen_channel_len.load(std::sync::atomic::Ordering::Relaxed).max(0) as usize
    }

    /// Воркер построения мешей: вынимает чанк из канала и строит геометрию.
    ///
    /// В C# очередь хранит ссылку на тот же объект `Chunk`, что и `_chunks`,
    /// поэтому воркер видит свежие данные и сбрасывает `IsDirty` прямо в
    /// хранилище. В Rust очередь несёт клон, поэтому:
    /// 1) снимок всегда берётся из актуального `chunks`, а не из сообщения;
    /// 2) `is_dirty` сбрасывается у сохранённого чанка;
    /// 3) результат публикуется, только если версия чанка не изменилась во
    ///    время построения меша (иначе более новый воркер уже поставил
    ///    свежий меш, а устаревший не должен его затирать).
    pub(crate) fn process_mesh_job(&self, queued: Chunk) {
        let coord = queued.chunk_coord;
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
        let chunks = self.chunks.lock().unwrap();
        let Some(current) = chunks.get(coord) else {
            return false;
        };
        if current.data_version != version {
            return false;
        }

        let mut meshes = self.chunk_meshes.lock().unwrap();
        match mesh {
            None => {
                meshes.remove(coord);
                drop(meshes);
                let lod = self.get_lod(*coord);
                self.updated_meshes.lock().unwrap().push_back((
                    *coord,
                    ChunkMeshData {
                        vertices: Vec::new(),
                        indices: Vec::new(),
                        vertex_count: 0,
                        index_count: 0,
                        lod_level: lod,
                    },
                ));
            }
            Some(mesh) => {
                meshes.insert(*coord, mesh.clone());
                drop(meshes);
                self.updated_meshes.lock().unwrap().push_back((*coord, mesh));
            }
        }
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
        // Не вкладываем локи: `dirty_pending` берётся только после того, как
        // отпущен `mesh_queue_set` (иначе возможен ABBA с requeue/pending).
        let added = {
            let mut queue = self.mesh_queue_set.lock().unwrap();
            if queue.len() >= MESH_QUEUE_LIMIT {
                None
            } else {
                Some(queue.insert(chunk.chunk_coord))
            }
        };
        match added {
            None => {
                self.dirty_pending
                    .lock()
                    .unwrap()
                    .insert(chunk.chunk_coord);
            }
            Some(true) => {
                self.mesh_tx.send(chunk.clone()).ok();
            }
            Some(false) => {}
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

        let take = {
            let pending = self.dirty_pending.lock().unwrap();
            if pending.is_empty() {
                return;
            }
            pending.len().min(MAX_REQUEUES_PER_FRAME)
        };

        // HashSet-порядок стабилен внутри одного процесса — старые чанки
        // доставляются первыми (FIFO-приближение, как в C#).
        let to_requeue: Vec<Vector3Int> = {
            let pending = self.dirty_pending.lock().unwrap();
            pending.iter().take(take).copied().collect()
        };

        for coord in to_requeue {
            if self.mesh_queue_set.lock().unwrap().len() >= MESH_QUEUE_LIMIT {
                break;
            }

            let chunk = {
                let chunks = self.chunks.lock().unwrap();
                match chunks.get(&coord) {
                    Some(c) if c.is_dirty => Some(c.clone()),
                    _ => None,
                }
            };
            let Some(chunk) = chunk else {
                self.dirty_pending.lock().unwrap().remove(&coord);
                continue;
            };

            let added = self.mesh_queue_set.lock().unwrap().insert(coord);
            if added {
                self.dirty_pending.lock().unwrap().remove(&coord);
                self.mesh_tx.send(chunk).ok();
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
        let local_get = |wx: i32, wy: i32, wz: i32| -> BlockId {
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

        let mut mesh = ChunkMesher::generate_mesh(chunk, &local_get, &snapshot, lod);
        mesh.lod_level = lod;
        mesh
    }

    fn ensure_face_neighbors_exist(&self, chunk: &Chunk) {
        let cc = chunk.chunk_coord;
        let current_lod = self.get_lod(cc);
        let lod_radius = self.effective_simulation_distance() + self.lod_distance();
        let cursor = *self.gen_cursor_center.lock().unwrap();

        for offset in NEIGHBOR_OFFSETS.iter() {
            let nc = Vector3Int::new(cc.x + offset.x, cc.y + offset.y, cc.z + offset.z);
            if self.chunks.lock().unwrap().contains_key(&nc) {
                continue;
            }

            // Не выходим за вертикальные границы мира: иначе синхронная
            // генерация соседей уходит в бесконечный слой чанков над миром.
            if nc.y < super::MIN_CHUNK_Y || nc.y > super::MAX_CHUNK_Y {
                continue;
            }

            // Ограничиваем радиус и для LOD0: синхронно сгенерированный
            // сосед не имеет записи в chunk_lod (GetLod=0), поэтому без
            // проверки радиуса он сам начинает генерировать своих соседей —
            // бесконечный «разлёт» мира за пределы кольца стриминга.
            let dx = nc.x - cursor.x;
            let dz = nc.z - cursor.z;
            let limit = if current_lod > 0 { lod_radius } else { lod_radius + 1 };
            if dx * dx + dz * dz > limit * limit {
                continue;
            }

            self.get_or_create_chunk(nc);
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
        let mut queue = self.updated_meshes.lock().unwrap();
        while output.len() < max_count {
            let Some(item) = queue.pop_front() else {
                break;
            };
            output.push(item);
        }
        !output.is_empty()
    }

    /// Возвращает меш в очередь загрузки (для time-budgeted upload).
    /// Может вызываться только если [`consume_updated_meshes`](Self::consume_updated_meshes)
    /// вернул true.
    pub fn requeue_mesh_upload(&self, item: (Vector3Int, ChunkMeshData)) {
        self.updated_meshes.lock().unwrap().push_back(item);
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
