use std::sync::atomic::Ordering;

use factoryzation_common::math::Vector3Int;
use factoryzation_common::world::Chunk;

use super::client_chunk_disk_cache::ClientChunkDiskCache;
use super::VoxelWorld;

impl VoxelWorld {
    /// Клиент мультиплеера: подключает дисковый кэш, в который будут
    /// сбрасываться все полученные от сервера чанки, и из которого LOD-слоты
    /// читаются до того, как рисовать угаданную плоскость. Вызывается из
    /// `Game::start_multiplayer` на клиенте. Не потокобезопасно в момент
    /// attach — вызвать до реального сетевого трафика.
    pub fn attach_client_chunk_cache(&self, cache: ClientChunkDiskCacheHandle) {
        *self.client_chunk_cache.lock().unwrap() = Some(cache);
    }

    /// Клиент мультиплеера: полный сброс мирового пространства после ротации
    /// обфусцированного offset'а. Все загруженные чанки/меши/очереди описаны
    /// в СТАРЫХ координатах и должны быть выкинуты, иначе рендер будет рисовать
    /// старый мир поверх нового (моргание, двойной ландшафт).
    pub fn clear_client_space(&self) {
        self.chunks.lock().unwrap().clear();
        self.chunk_meshes.lock().unwrap().clear();
        self.mesh_queue_set.lock().unwrap().clear();
        self.dirty_pending.lock().unwrap().clear();
        self.gen_queue_set.lock().unwrap().clear();
        self.mesh_queue.lock().unwrap().clear();
        self.gen_queue.lock().unwrap().clear();
        self.updated_meshes.lock().unwrap().clear();
        self.chunk_lod.lock().unwrap().clear();
        self.expected_server_chunks.lock().unwrap().clear();
        self.client_lod_requested.lock().unwrap().clear();
        self.pending_lod_zero.lock().unwrap().clear();
        self.saved_chunk_data.lock().unwrap().clear();
        // Старые выгрузки мешей уйдут «в пустоту» — просто помечаем, что
        // данные изменились.
        self.mark_meshes_updated();
        self.fully_loaded_r.store(-1, Ordering::Relaxed);
        *self.gen_cursor_center.lock().unwrap() = Vector3Int::new(0, 0, 0);
        *self.ring_cache.lock().unwrap() = None;
        self.lod_upgrade_drain_frame.store(false, Ordering::Relaxed);
    }

    /// После ротации offset'а кэш на диске тоже в старых координатах — он
    /// больше не является истиной для текущего пространства и должен быть
    /// очищен, иначе LOD-подъём выдаст мусор из чужого мира.
    pub fn invalidate_client_chunk_cache(&self) {
        if let Some(cache) = self.client_chunk_cache.lock().unwrap().as_ref() {
            cache.clear_space();
        }
    }

    pub(crate) fn schedule_cache_write(&self, coord: Vector3Int, snapshot: Vec<u32>) {
        let cache = match self.client_chunk_cache.lock().unwrap().clone() {
            Some(c) => c,
            None => return,
        };
        let gate = self.cache_write_gate.clone();
        std::thread::spawn(move || {
            gate.wait();
            cache.write_sync(coord, &snapshot);
            gate.release();
        });
    }

    /// Клиент: координата чанка, который пока не получен от сервера, но нужен
    /// стримингом/рендером. Запоминается для LOD-диагонали, чтобы
    /// `update_chunk_lod` мог различить «нет данных, потому что пусто» и
    /// «ещё не пришло».
    pub fn mark_chunk_expected(&self, coord: Vector3Int) {
        self.expected_server_chunks.lock().unwrap().insert(coord);
    }

    /// Клиент: LOD-чанк из дискового кэша. Запускается на фоновом потоке —
    /// файл-IO и декомпрессия не блокируют главный. Когда сервер пришлёт
    /// настоящий чанк, `apply_server_chunk` перезапишет слот позже.
    pub fn build_client_lod_chunk(&self, coord: Vector3Int, lod_level: i32) {
        let Some(chunk) = self.build_client_lod_chunk_core(coord, lod_level) else {
            return;
        };

        // Финальная гонка: пока читали/строили, чанк мог подъехать по сети.
        if !self.is_client_authoritative() {
            return;
        }
        {
            let chunks = self.chunks.lock().unwrap();
            if let Some(current) = chunks.get(&coord) {
                if !self.is_expected_chunk(coord) && current.is_modified {
                    // Что-то реальное уже сидит в слоте — не затираем.
                    return;
                }
            }
        }
        // Пока декодировали с диска, игрок мог уйти: не держим в памяти
        // чанк вне активного окна стриминга.
        if !self.is_coord_in_stream_window(coord) {
            self.expected_server_chunks.lock().unwrap().remove(&coord);
            self.client_lod_requested.lock().unwrap().remove(&coord);
            return;
        }

        self.chunks.lock().unwrap().insert(coord, chunk.clone());
        self.chunk_lod.lock().unwrap().insert(coord, lod_level);
        self.expected_server_chunks.lock().unwrap().remove(&coord);
        self.enqueue_mesh(&chunk);
        self.mark_meshes_updated();
    }

    /// Клиент: LOD-чанк из дискового кэша или `None`, если для этого чанка
    /// ничего не накоплено. Никакой экстраполяции из соседей — если сервер ещё
    /// ни разу не посещал эту территорию, клиент просто не рисует её
    /// (чёрная дыра снаружи честнее фейкового мира).
    fn build_client_lod_chunk_core(&self, coord: Vector3Int, lod_level: i32) -> Option<Chunk> {
        let cache = self.client_chunk_cache.lock().unwrap().clone()?;
        let cached = cache.try_read_sync(coord)?;
        let mut chunk = Chunk::new(coord);
        chunk.set_voxel_batch(&cached);
        chunk.is_modified = true;
        if lod_level > 0 {
            chunk.downsample_to_lod(lod_level);
        }
        Some(chunk)
    }

    /// Альтернатива `get_loaded_chunks` без аллокации под каждый тик:
    /// копирует чанки в переиспользуемый буфер. Между получением count и
    /// копированием чанки могут выгрузиться — тогда повторяем с фактическим
    /// размером. Используется горячими тикерами (`BlockUpdateManager`),
    /// которые иначе аллоцируют `Vec` каждые 0.1 с.
    pub fn rent_loaded_chunks(&self) -> Vec<Chunk> {
        let chunks = self.chunks.lock().unwrap();
        chunks.values().cloned().collect()
    }

    /// Только координаты загруженных чанков (без клонирования 128 КБ данных
    /// каждого чанка) — для random-tick обхода в BlockUpdateManager.
    pub fn loaded_chunk_coords(&self) -> Vec<Vector3Int> {
        let chunks = self.chunks.lock().unwrap();
        chunks.keys().copied().collect()
    }

    pub fn get_lod_zero_chunks(&self) -> Vec<Chunk> {
        let chunks = self.chunks.lock().unwrap();
        let lod = self.chunk_lod.lock().unwrap();
        chunks
            .iter()
            .filter(|(coord, _)| !lod.contains_key(*coord))
            .map(|(_, c)| c.clone())
            .collect()
    }
}

/// Хэндл дискового кэша (клонируемая ссылка).
pub type ClientChunkDiskCacheHandle = ClientChunkDiskCache;
