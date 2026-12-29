use std::collections::{HashMap, HashSet, VecDeque};
use std::sync::atomic::{AtomicBool, AtomicI32, Ordering};
use std::sync::mpsc::{channel, Receiver, Sender};
use std::sync::{Arc, Mutex, Weak};
use std::thread::JoinHandle;

use glam::Vec3;

use factoryzation_common::math::Vector3Int;
use factoryzation_common::world::{BlockId, Chunk};

use factoryzation_engine::diagnostics::Profiler;

use super::block_update_manager::BlockUpdateManager;
use super::client_chunk_disk_cache::ClientChunkDiskCache;
use super::tree_growth_manager::TreeGrowthManager;
use super::world_generator::{WorldGenerator, WorldGeneratorSettings};

pub use factoryzation_common::world::ChunkMeshData;

/// Событие изменения блока: (x, y, z, id, variant, structural).
pub type BlockChangedHandler = Arc<dyn Fn(i32, i32, i32, BlockId, u16, bool) + Send + Sync>;
/// Событие выгрузки чанка.
pub type ChunkUnloadedHandler = Arc<dyn Fn(Vector3Int) + Send + Sync>;

pub const CHUNK_SIZE: i32 = Chunk::SIZE;
pub const MIN_CHUNK_Y: i32 = -2;
pub const MAX_CHUNK_Y: i32 = 3;

pub const MESH_QUEUE_LIMIT: usize = 1024;
pub const MAX_REQUEUES_PER_FRAME: usize = 32;
pub const MAX_LOD_TRANSITIONS_PER_FRAME: usize = 32;

/// Простой семафор (в C# — `SemaphoreSlim(2, 2)`): ограничивает число
/// одновременных записей в дисковый кэш чанков.
pub(crate) struct Semaphore {
    permits: Mutex<usize>,
    cond: std::sync::Condvar,
    max: usize,
}

impl Semaphore {
    pub(crate) fn new(max: usize) -> Self {
        Self {
            permits: Mutex::new(max),
            cond: std::sync::Condvar::new(),
            max,
        }
    }

    pub(crate) fn wait(&self) {
        let mut permits = self.permits.lock().unwrap();
        while *permits == 0 {
            permits = self.cond.wait(permits).unwrap();
        }
        *permits -= 1;
    }

    pub(crate) fn release(&self) {
        let mut permits = self.permits.lock().unwrap();
        *permits = (*permits + 1).min(self.max);
        self.cond.notify_one();
    }
}

/// Воксельный мир: потокобезопасное хранилище чанков + фоновые воркеры
/// генерации и построения мешей. Ядро partial-класса `VoxelWorld` из C#;
/// остальная логика — в соседних модулях (`*_streaming`, `*_meshing`, ...).
pub struct VoxelWorld {
    /// Слабая ссылка на самого себя — нужна фоновым задачам
    /// (предгенерация мира), стартующим из `&self`.
    pub(crate) this_weak: Weak<VoxelWorld>,
    pub(crate) chunks: Mutex<HashMap<Vector3Int, Chunk>>,
    pub(crate) saved_chunk_data: Mutex<HashMap<Vector3Int, Vec<u32>>>,
    pub(crate) mesh_queue_set: Mutex<HashSet<Vector3Int>>,
    /// Чанки, помеченные dirty, но не попавшие в очередь мешей из-за
    /// backpressure-лимита; доставляются `requeue_dirty_chunks`.
    pub(crate) dirty_pending: Mutex<HashSet<Vector3Int>>,
    pub(crate) gen_queue_set: Mutex<HashSet<Vector3Int>>,
    pub(crate) exposed_log_tops: Mutex<HashSet<(i32, i32, i32)>>,

    /// Генератор есть только у хоста/одиночной игры; у мультиплеерного
    /// клиента `None` (seed неизвестен).
    pub(crate) generator: Option<WorldGenerator>,
    pub(crate) tree_growth: Mutex<TreeGrowthManager>,
    pub(crate) block_updates: Mutex<BlockUpdateManager>,
    pub(crate) chunk_meshes: Mutex<HashMap<Vector3Int, ChunkMeshData>>,

    pub(crate) mesh_tx: Sender<Chunk>,
    pub(crate) mesh_rx: Mutex<Receiver<Chunk>>,
    pub(crate) gen_tx: Sender<(Vector3Int, i32)>,
    pub(crate) gen_rx: Mutex<Receiver<(Vector3Int, i32)>>,
    pub(crate) gen_channel_len: AtomicI32,
    pub(crate) mesh_threads: Mutex<Vec<JoinHandle<()>>>,
    pub(crate) gen_threads: Mutex<Vec<JoinHandle<()>>>,
    pub(crate) shutdown: Arc<AtomicBool>,

    meshes_updated: AtomicBool,
    pub(crate) updated_meshes: Mutex<VecDeque<(Vector3Int, ChunkMeshData)>>,

    pub(crate) profiler: Option<Arc<Profiler>>,

    render_distance: AtomicI32,
    simulation_distance: AtomicI32,
    server_simulation_distance: AtomicI32,
    lod_distance: AtomicI32,
    pub(crate) max_lod_level: AtomicI32,

    pub(crate) chunk_lod: Mutex<HashMap<Vector3Int, i32>>,
    pub(crate) pending_lod_zero: Mutex<HashSet<Vector3Int>>,
    pub(crate) gen_cursor_center: Mutex<Vector3Int>,

    /// Кэш геометрии Евклидова диска: (max_r, кольца 0..=max_r), где кольцо
    /// r — список (ox, oz) с евклидовым расстоянием от r до r+1.
    pub(crate) ring_cache: Mutex<Option<(i32, Vec<Vec<(i32, i32)>>)>>,
    pub(crate) fully_loaded_r: AtomicI32,
    pub(crate) force_lod_recalc: AtomicBool,
    pub(crate) lod_upgrade_drain_frame: AtomicBool,
    pub(crate) last_gen_progress_tick: AtomicI32,

    /// true на клиенте мультиплеера: генератора нет, чанки только от сервера.
    is_client_authoritative: AtomicBool,

    pub(crate) client_chunk_cache: Mutex<Option<ClientChunkDiskCache>>,
    /// Ограничитель записей в диск-кэш: `apply_server_chunk` выстреливает
    /// десятками чанков в начале — без регулирования фоновые записи
    /// роняли бы пул потоков. Полевой интерлок-флаг делает одну запись за раз.
    pub(crate) cache_write_gate: Arc<Semaphore>,
    pub(crate) expected_server_chunks: Mutex<HashSet<Vector3Int>>,

    pub(crate) block_changed: Mutex<Vec<BlockChangedHandler>>,
    pub(crate) on_chunk_unloaded: Mutex<Vec<ChunkUnloadedHandler>>,

    // ---------- Предгенерация мира (/genworld) ----------
    pub(crate) pregen_done: AtomicI32,
    pub(crate) pregen_total: AtomicI32,
    pub(crate) pregen_running: AtomicBool,
    pub(crate) pregen_cancel: AtomicBool,
}

impl VoxelWorld {
    pub const CHUNK_SIZE: i32 = CHUNK_SIZE;
    pub const MIN_CHUNK_Y: i32 = MIN_CHUNK_Y;
    pub const MAX_CHUNK_Y: i32 = MAX_CHUNK_Y;

    pub fn aabb_from_min_max(min: Vec3, max: Vec3) -> factoryzation_common::world::AABB {
        factoryzation_common::world::AABB::new(min, max)
    }

    /// Хост / одиночная игра: мир с настоящим генератором.
    pub fn new_host(settings: WorldGeneratorSettings) -> Arc<Self> {
        let world = Arc::new_cyclic(|weak| Self::new(Some(settings), None, false, weak.clone()));
        world.spawn_workers();
        world
    }

    /// Клиент мультиплеера: мира без генератора (seed неизвестен).
    pub fn create_client_world() -> Arc<Self> {
        let world = Arc::new_cyclic(|weak| Self::new(None, None, true, weak.clone()));
        world.spawn_workers();
        world
    }

    fn new(
        settings: Option<WorldGeneratorSettings>,
        profiler: Option<Arc<Profiler>>,
        is_client: bool,
        this_weak: Weak<VoxelWorld>,
    ) -> Self {
        let generator = settings.map(WorldGenerator::new);
        let tree_seed = generator.as_ref().map(|g| g.settings.seed).unwrap_or(0);
        let (mesh_tx, mesh_rx) = channel::<Chunk>();
        let (gen_tx, gen_rx) = channel::<(Vector3Int, i32)>();

        let world = Self {
            this_weak,
            chunks: Mutex::new(HashMap::new()),
            saved_chunk_data: Mutex::new(HashMap::new()),
            mesh_queue_set: Mutex::new(HashSet::new()),
            dirty_pending: Mutex::new(HashSet::new()),
            gen_queue_set: Mutex::new(HashSet::new()),
            exposed_log_tops: Mutex::new(HashSet::new()),
            generator,
            tree_growth: Mutex::new(TreeGrowthManager::new(tree_seed)),
            block_updates: Mutex::new(BlockUpdateManager::new()),
            chunk_meshes: Mutex::new(HashMap::new()),
            mesh_tx,
            mesh_rx: Mutex::new(mesh_rx),
            gen_tx,
            gen_rx: Mutex::new(gen_rx),
            gen_channel_len: AtomicI32::new(0),
            mesh_threads: Mutex::new(Vec::new()),
            gen_threads: Mutex::new(Vec::new()),
            shutdown: Arc::new(AtomicBool::new(false)),
            meshes_updated: AtomicBool::new(false),
            updated_meshes: Mutex::new(VecDeque::new()),
            profiler,
            render_distance: AtomicI32::new(8),
            simulation_distance: AtomicI32::new(8),
            server_simulation_distance: AtomicI32::new(-1),
            lod_distance: AtomicI32::new(6),
            max_lod_level: AtomicI32::new(2),
            chunk_lod: Mutex::new(HashMap::new()),
            pending_lod_zero: Mutex::new(HashSet::new()),
            gen_cursor_center: Mutex::new(Vector3Int::new(0, 0, 0)),
            ring_cache: Mutex::new(None),
            fully_loaded_r: AtomicI32::new(-1),
            force_lod_recalc: AtomicBool::new(false),
            lod_upgrade_drain_frame: AtomicBool::new(false),
            last_gen_progress_tick: AtomicI32::new(0),
            is_client_authoritative: AtomicBool::new(is_client),
            client_chunk_cache: Mutex::new(None),
            cache_write_gate: Arc::new(Semaphore::new(2)),
            expected_server_chunks: Mutex::new(HashSet::new()),
            block_changed: Mutex::new(Vec::new()),
            on_chunk_unloaded: Mutex::new(Vec::new()),
            pregen_done: AtomicI32::new(0),
            pregen_total: AtomicI32::new(0),
            pregen_running: AtomicBool::new(false),
            pregen_cancel: AtomicBool::new(false),
        };
        world
    }

    // ---------- Свойства ----------

    pub fn render_distance(&self) -> i32 {
        self.render_distance.load(Ordering::Relaxed)
    }

    pub fn set_render_distance(&self, value: i32) {
        if self.render_distance.swap(value, Ordering::Relaxed) != value {
            *self.ring_cache.lock().unwrap() = None;
            self.fully_loaded_r.store(-1, Ordering::Relaxed);
        }
    }

    pub fn simulation_distance(&self) -> i32 {
        self.simulation_distance.load(Ordering::Relaxed)
    }

    pub fn set_simulation_distance(&self, value: i32) {
        if self.simulation_distance.swap(value, Ordering::Relaxed) != value {
            self.fully_loaded_r.store(-1, Ordering::Relaxed);
            self.force_lod_recalc.store(true, Ordering::Relaxed);
        }
    }

    /// Серверный лимит simulation distance (-1 = не задан).
    pub fn server_simulation_distance(&self) -> i32 {
        self.server_simulation_distance.load(Ordering::Relaxed)
    }

    pub fn set_server_simulation_distance(&self, value: i32) {
        if self.server_simulation_distance.swap(value, Ordering::Relaxed) != value {
            self.fully_loaded_r.store(-1, Ordering::Relaxed);
            self.force_lod_recalc.store(true, Ordering::Relaxed);
        }
    }

    /// Дистанция, которую мир реально обходит при стриминге: на клиенте
    /// bounded сверху тем, что сервер реально отдаёт.
    pub fn effective_simulation_distance(&self) -> i32 {
        if self.is_client_authoritative() && self.server_simulation_distance() > 0 {
            self.simulation_distance().min(self.server_simulation_distance())
        } else {
            self.simulation_distance()
        }
    }

    pub fn lod_distance(&self) -> i32 {
        self.lod_distance.load(Ordering::Relaxed)
    }

    pub fn set_lod_distance(&self, value: i32) {
        if self.lod_distance.swap(value, Ordering::Relaxed) != value {
            self.fully_loaded_r.store(-1, Ordering::Relaxed);
            self.force_lod_recalc.store(true, Ordering::Relaxed);
        }
    }

    pub fn max_lod_level(&self) -> i32 {
        self.max_lod_level.load(Ordering::Relaxed)
    }

    pub fn set_max_lod_level(&self, value: i32) {
        self.max_lod_level.store(value, Ordering::Relaxed);
    }

    pub fn is_client_authoritative(&self) -> bool {
        self.is_client_authoritative.load(Ordering::Relaxed)
    }

    pub fn loaded_chunk_count(&self) -> usize {
        self.chunks.lock().unwrap().len()
    }

    pub fn pending_mesh_count(&self) -> usize {
        self.mesh_queue_set.lock().unwrap().len()
    }

    pub fn pending_upload_count(&self) -> usize {
        self.updated_meshes.lock().unwrap().len()
    }

    pub fn pending_gen_count(&self) -> usize {
        let in_set = self.gen_queue_set.lock().unwrap().len();
        if in_set == 0 {
            return 0;
        }
        let in_channel = self.gen_channel_len.load(Ordering::Relaxed) as usize;
        if let Some(profiler) = &self.profiler {
            profiler.set_gen_queue_stats(in_set as i32, in_channel as i32, None, self.loaded_chunk_count() as i32);
        }
        in_set
    }

    pub fn profiler(&self) -> Option<&Arc<Profiler>> {
        self.profiler.as_ref()
    }

    /// Только хост/одиночная; на клиенте `None` (seed и гене-настройки не
    /// пересылаются по сети нарочно).
    pub fn generator_settings(&self) -> Option<&WorldGeneratorSettings> {
        self.generator.as_ref().map(|g| &g.settings)
    }

    pub fn is_pregenerating(&self) -> bool {
        self.pregen_running.load(Ordering::Relaxed)
    }

    pub fn pregen_progress(&self) -> (i32, i32) {
        (
            self.pregen_done.load(Ordering::Relaxed),
            self.pregen_total.load(Ordering::Relaxed),
        )
    }

    // ---------- Потоки ----------

    /// Запуск фоновых воркеров. На клиенте мультиплеера gen-воркеры не
    /// нужны: нечего генерировать. Меш-воркеры всё равно стартуют — они
    /// обслуживают серверные чанки и LOD-подъёмы.
    fn spawn_workers(self: &Arc<Self>) {
        let mesh_thread_count = std::thread::available_parallelism()
            .map(|n| n.get().min(4))
            .unwrap_or(2);

        for i in 0..mesh_thread_count {
            let world = Arc::clone(self);
            let name = format!("ChunkMeshWorker{i}");
            let handle = std::thread::Builder::new()
                .name(name)
                .spawn(move || world.mesh_worker_loop())
                .expect("spawn mesh worker");
            self.mesh_threads.lock().unwrap().push(handle);
        }

        if self.generator.is_none() {
            return;
        }
        let gen_thread_count = std::thread::available_parallelism()
            .map(|n| n.get().clamp(2, 8))
            .unwrap_or(2);

        for i in 0..gen_thread_count {
            let world = Arc::clone(self);
            let name = format!("ChunkGenWorker{i}");
            let handle = std::thread::Builder::new()
                .name(name)
                .spawn(move || world.gen_worker_loop())
                .expect("spawn gen worker");
            self.gen_threads.lock().unwrap().push(handle);
        }
    }

    fn mesh_worker_loop(&self) {
        // Реализация — в `voxel_world_meshing.rs`.
        while !self.shutdown.load(Ordering::Relaxed) {
            let chunk = {
                let rx = self.mesh_rx.lock().unwrap();
                match rx.recv() {
                    Ok(c) => c,
                    Err(_) => break,
                }
            };
            if self.shutdown.load(Ordering::Relaxed) {
                break;
            }
            self.process_mesh_job(chunk);
        }
    }

    fn gen_worker_loop(&self) {
        while !self.shutdown.load(Ordering::Relaxed) {
            let job = {
                let rx = self.gen_rx.lock().unwrap();
                match rx.recv() {
                    Ok(j) => j,
                    Err(_) => break,
                }
            };
            self.gen_channel_len.fetch_sub(1, Ordering::Relaxed);
            if self.shutdown.load(Ordering::Relaxed) {
                break;
            }
            self.process_gen_job(job.0, job.1);
        }
    }

    // ---------- Утилиты потокобезопасного доступа ----------

    pub(crate) fn lock_chunks(&self) -> std::sync::MutexGuard<'_, HashMap<Vector3Int, Chunk>> {
        self.chunks.lock().unwrap()
    }

    pub(crate) fn lock_lod(&self) -> std::sync::MutexGuard<'_, HashMap<Vector3Int, i32>> {
        self.chunk_lod.lock().unwrap()
    }

    /// true, если слот — клиентская пустышка из
    /// [`get_or_create_chunk`](super::voxel_world_blocks::VoxelWorld::get_or_create_chunk):
    /// не «загруженный чанк», а слот, ждущий серверные данные. Стриминг
    /// должен видеть его как «отсутствует».
    pub fn is_expected_chunk(&self, coord: Vector3Int) -> bool {
        if !self.is_client_authoritative() {
            return false;
        }
        if !self.expected_server_chunks.lock().unwrap().contains(&coord) {
            return false;
        }
        let chunks = self.chunks.lock().unwrap();
        match chunks.get(&coord) {
            Some(c) => !c.is_modified && c.is_empty(),
            None => false,
        }
    }

    pub fn mark_expected_chunk(&self, coord: Vector3Int) {
        self.expected_server_chunks.lock().unwrap().insert(coord);
    }

    pub fn clear_expected_chunk(&self, coord: Vector3Int) {
        self.expected_server_chunks.lock().unwrap().remove(&coord);
    }

    pub fn set_client_chunk_cache(&self, cache: ClientChunkDiskCache) {
        *self.client_chunk_cache.lock().unwrap() = Some(cache);
    }

    pub fn client_chunk_cache(&self) -> Option<ClientChunkDiskCache> {
        self.client_chunk_cache.lock().unwrap().clone()
    }

    // ---------- События ----------

    pub fn on_block_changed(&self, handler: BlockChangedHandler) {
        self.block_changed.lock().unwrap().push(handler);
    }

    pub fn on_chunk_unloaded(&self, handler: ChunkUnloadedHandler) {
        self.on_chunk_unloaded.lock().unwrap().push(handler);
    }

    pub fn add_block_changed_listener(&self, handler: BlockChangedHandler) {
        self.on_block_changed(handler);
    }

    pub fn set_on_chunk_unloaded(&self, handler: ChunkUnloadedHandler) {
        self.on_chunk_unloaded(handler);
    }

    pub fn fire_block_changed(&self, x: i32, y: i32, z: i32, id: BlockId, variant: u16, structural: bool) {
        let handlers = self.block_changed.lock().unwrap();
        for h in handlers.iter() {
            h(x, y, z, id, variant, structural);
        }
    }

    // ---------- Завершение ----------

    pub fn consume_meshes_updated(&self) -> bool {
        self.meshes_updated.swap(false, Ordering::Relaxed)
    }

    pub fn mark_meshes_updated(&self) {
        self.meshes_updated.store(true, Ordering::Relaxed);
    }

    /// Остановка воркеров. Реализация `Drop` для `Arc<VoxelWorld>` невозможна
    /// напрямую — вызывается вручную из `Game` при выгрузке мира.
    pub fn shutdown(&self) {
        self.shutdown.store(true, Ordering::Relaxed);
        // Каждый воркер блокируется на `recv()`, поэтому одного сигнала на
        // канал недостаточно: остальные потоки никогда не проснутся и
        // `join()` зависнет. Будим по одному сообщению на воркер.
        let mesh_workers = self.mesh_threads.lock().unwrap().len();
        let gen_workers = self.gen_threads.lock().unwrap().len();
        for _ in 0..mesh_workers {
            self.mesh_tx.send(Chunk::new(Vector3Int::new(0, 0, 0))).ok();
        }
        for _ in 0..gen_workers {
            if self.gen_tx.send((Vector3Int::new(0, 0, 0), 0)).is_ok() {
                self.gen_channel_len.fetch_add(1, Ordering::Relaxed);
            }
        }
        for handle in self.mesh_threads.lock().unwrap().drain(..) {
            let _ = handle.join();
        }
        for handle in self.gen_threads.lock().unwrap().drain(..) {
            let _ = handle.join();
        }
        self.saved_chunk_data.lock().unwrap().clear();
    }

    // ---------- Предгенерация (/genworld) ----------

    pub fn begin_pregen(&self, total: i32) {
        self.pregen_total.store(total, Ordering::Relaxed);
        self.pregen_done.store(0, Ordering::Relaxed);
        self.pregen_running.store(true, Ordering::Relaxed);
    }

    pub fn finish_pregen(&self) {
        self.pregen_running.store(false, Ordering::Relaxed);
    }

    // Позиция игрока нужна стримингу; хранится вне мира (Game держит).
    pub(crate) fn player_pos_for_streaming(&self) -> Vec3 {
        Vec3::ZERO
    }
}
