use std::collections::{HashMap, VecDeque};
use std::io::Write;
use std::sync::atomic::{AtomicBool, AtomicI32, AtomicU64, Ordering};
use std::sync::{Arc, Mutex};
use std::time::{Duration, Instant};

use super::gpu_profiler::GpuProfiler;

const REPORT_INTERVAL: Duration = Duration::from_secs(1);
const FRAME_HISTORY: usize = 300;

#[derive(Clone, Debug, Default)]
struct Span {
    name: String,
    milliseconds: f64,
}

struct ProfilerState {
    update_sections: Vec<Span>,
    render_sections: Vec<Span>,

    // Агрегаты секций между отчётами (среднее на кадр).
    agg_update: HashMap<String, f64>,
    agg_render: HashMap<String, f64>,
    agg_frames: u64,

    frame_sw: Instant,
    section_sw: Instant,
    last_frame_ms: f64,
    max_frame_ms: f64,

    frame_times: VecDeque<f64>,
    frame_wall: VecDeque<f64>,
    wall_start: Instant,

    // CPU процесса между отчётами.
    prev_proc_time: f64,
    prev_wall_cpu: f64,
    cpu_percent: f64,

    // Живая диагностика очереди gen.
    gen_sample: Option<String>,
}

impl Default for ProfilerState {
    fn default() -> Self {
        let now = Instant::now();
        Self {
            update_sections: Vec::new(),
            render_sections: Vec::new(),
            agg_update: HashMap::new(),
            agg_render: HashMap::new(),
            agg_frames: 0,
            frame_sw: now,
            section_sw: now,
            last_frame_ms: 0.0,
            max_frame_ms: 0.0,
            frame_times: VecDeque::new(),
            frame_wall: VecDeque::new(),
            wall_start: now,
            prev_proc_time: 0.0,
            prev_wall_cpu: 0.0,
            cpu_percent: 0.0,
            gen_sample: None,
        }
    }
}

/// CPU-профайлер кадра (аналог `Profiler` из C#).
///
/// Вместо `System.Threading.Timer` — фоновый поток с `sleep(1s)`; вместо
/// `lock(object)` — `Mutex<ProfilerState>`; `Interlocked.*` — атомары Rust.
/// Отчёт печатается в stdout и дописывается в `profiler.log` (как в C#).
pub struct Profiler {
    state: Mutex<ProfilerState>,
    enabled: AtomicBool,
    running: AtomicBool,

    // Фоновые счётчики (gen/mesh воркеры), читаются независимо от секций кадра.
    bg_gen_ms_bits: AtomicU64,
    bg_gen_calls: AtomicU64,
    bg_mesh_ms_bits: AtomicU64,
    bg_mesh_calls: AtomicU64,
    bg_gen_duplicates: AtomicU64,
    bg_gen_enqueued: AtomicU64,
    bg_gen_failed: AtomicU64,
    bg_gen_total: AtomicU64,
    gen_set_count: AtomicI32,
    gen_channel_count: AtomicI32,
    gen_chunks_count: AtomicI32,

    pub gpu: Mutex<Option<Arc<GpuProfiler>>>,
}

impl Profiler {
    /// Возвращает `Arc<Self>`, потому что фоновый поток отчётов держит
    /// разделяемую ссылку на профайлер.
    pub fn new() -> Arc<Self> {
        let mut initial = ProfilerState::default();
        initial.wall_start = Instant::now();
        initial.frame_sw = Instant::now();
        initial.section_sw = Instant::now();

        let profiler = Self {
            state: Mutex::new(initial),
            enabled: AtomicBool::new(false),
            running: AtomicBool::new(true),
            bg_gen_ms_bits: AtomicU64::new(0),
            bg_gen_calls: AtomicU64::new(0),
            bg_mesh_ms_bits: AtomicU64::new(0),
            bg_mesh_calls: AtomicU64::new(0),
            bg_gen_duplicates: AtomicU64::new(0),
            bg_gen_enqueued: AtomicU64::new(0),
            bg_gen_failed: AtomicU64::new(0),
            bg_gen_total: AtomicU64::new(0),
            gen_set_count: AtomicI32::new(0),
            gen_channel_count: AtomicI32::new(0),
            gen_chunks_count: AtomicI32::new(-1),
            gpu: Mutex::new(None),
        };

        // Фоновый таймер отчётов (аналог `Timer(_ => PrintReport())`, 1000 мс).
        let shared = Arc::new(profiler);
        let reporter = Arc::clone(&shared);
        std::thread::Builder::new()
            .name("profiler-report".into())
            .spawn(move || {
                while reporter.running.load(Ordering::Relaxed) {
                    std::thread::sleep(REPORT_INTERVAL);
                    if reporter.enabled.load(Ordering::Relaxed) {
                        reporter.print_report();
                    }
                }
            })
            .expect("failed to spawn profiler reporter thread");

        shared
    }

    pub fn begin_frame(&self) {
        if !self.enabled.load(Ordering::Relaxed) {
            return;
        }
        let mut st = self.state.lock().unwrap();
        st.update_sections.clear();
        st.section_sw = Instant::now();
        st.frame_sw = Instant::now();
    }

    pub fn mark(&self, name: &str) {
        if !self.enabled.load(Ordering::Relaxed) {
            return;
        }
        let mut st = self.state.lock().unwrap();
        let ms = st.section_sw.elapsed().as_secs_f64() * 1000.0;
        st.update_sections.push(Span {
            name: name.to_string(),
            milliseconds: ms,
        });
        st.section_sw = Instant::now();
    }

    pub fn begin_render(&self) {
        if !self.enabled.load(Ordering::Relaxed) {
            return;
        }
        let mut st = self.state.lock().unwrap();
        st.render_sections.clear();
        st.section_sw = Instant::now();
    }

    pub fn mark_render(&self, name: &str) {
        if !self.enabled.load(Ordering::Relaxed) {
            return;
        }
        let mut st = self.state.lock().unwrap();
        let ms = st.section_sw.elapsed().as_secs_f64() * 1000.0;
        st.render_sections.push(Span {
            name: name.to_string(),
            milliseconds: ms,
        });
        st.section_sw = Instant::now();
    }

    pub fn end_frame(&self) {
        if !self.enabled.load(Ordering::Relaxed) {
            return;
        }
        let mut st = self.state.lock().unwrap();
        st.last_frame_ms = st.frame_sw.elapsed().as_secs_f64() * 1000.0;
        {
            let ProfilerState {
                update_sections,
                agg_update,
                ..
            } = &mut *st;
            aggregate(update_sections, agg_update);
        }
        push_frame(&mut *st);
    }

    /// Закрывает кадр после рендера (Render.* секции входят в разбивку кадра).
    pub fn end_render_frame(&self) {
        if !self.enabled.load(Ordering::Relaxed) {
            return;
        }
        let mut st = self.state.lock().unwrap();
        st.last_frame_ms = st.frame_sw.elapsed().as_secs_f64() * 1000.0;
        {
            let ProfilerState {
                update_sections,
                render_sections,
                agg_update,
                agg_render,
                ..
            } = &mut *st;
            aggregate(update_sections, agg_update);
            aggregate(render_sections, agg_render);
        }
        st.agg_frames += 1;
        push_frame(&mut *st);
    }

    pub fn enable(&self) {
        self.enabled.store(true, Ordering::Relaxed);
        if let Ok(gpu) = self.gpu.lock() {
            if let Some(gpu) = gpu.as_ref() {
                gpu.enable();
            }
        }
    }

    pub fn disable(&self) {
        self.enabled.store(false, Ordering::Relaxed);
        if let Ok(gpu) = self.gpu.lock() {
            if let Some(gpu) = gpu.as_ref() {
                gpu.disable();
            }
        }
    }

    pub fn enabled(&self) -> bool {
        self.enabled.load(Ordering::Relaxed)
    }

    /// `kind` = "Gen" | "Mesh" — накопление времени фоновых воркеров.
    pub fn add_background(&self, kind: &str, milliseconds: f64) {
        if !self.enabled.load(Ordering::Relaxed) {
            return;
        }
        match kind {
            "Gen" => {
                add_f64(&self.bg_gen_ms_bits, milliseconds);
                self.bg_gen_calls.fetch_add(1, Ordering::Relaxed);
            }
            "Mesh" => {
                add_f64(&self.bg_mesh_ms_bits, milliseconds);
                self.bg_mesh_calls.fetch_add(1, Ordering::Relaxed);
            }
            _ => {}
        }
    }

    /// Координата предложена в gen-очередь (главный поток).
    pub fn add_gen_enqueue(&self, count: u64) {
        if !self.enabled.load(Ordering::Relaxed) {
            return;
        }
        self.bg_gen_enqueued.fetch_add(count, Ordering::Relaxed);
    }

    /// Воркер получил координату, которая уже загружена (мёртвая работа).
    pub fn add_gen_duplicate(&self) {
        if !self.enabled.load(Ordering::Relaxed) {
            return;
        }
        self.bg_gen_duplicates.fetch_add(1, Ordering::Relaxed);
    }

    pub fn add_gen_failed(&self) {
        if !self.enabled.load(Ordering::Relaxed) {
            return;
        }
        self.bg_gen_failed.fetch_add(1, Ordering::Relaxed);
    }

    pub fn add_gen_total(&self) {
        if !self.enabled.load(Ordering::Relaxed) {
            return;
        }
        self.bg_gen_total.fetch_add(1, Ordering::Relaxed);
    }

    pub fn set_gen_queue_stats(&self, in_set: i32, in_channel: i32, sample: Option<String>, in_chunks: i32) {
        if !self.enabled.load(Ordering::Relaxed) {
            return;
        }
        self.gen_set_count.store(in_set, Ordering::Relaxed);
        self.gen_channel_count.store(in_channel, Ordering::Relaxed);
        self.gen_chunks_count.store(in_chunks, Ordering::Relaxed);
        if let Ok(mut st) = self.state.lock() {
            st.gen_sample = sample;
        }
    }

    fn print_report(&self) {
        if !self.enabled.load(Ordering::Relaxed) {
            return;
        }

        let mut text = String::new();
        let chunks_in_set = self.gen_set_count.swap(0, Ordering::Relaxed);
        let chan = self.gen_channel_count.swap(0, Ordering::Relaxed);
        let chunks = self.gen_chunks_count.swap(0, Ordering::Relaxed);

        let (count, avg, max, fps, agg_frames, upd, rnd, sample) = {
            let mut st = self.state.lock().unwrap();
            let count = st.frame_times.len();
            let avg = if count == 0 {
                0.0
            } else {
                st.frame_times.iter().sum::<f64>() / count as f64
            };
            let max = st.max_frame_ms;
            let fps = if count < 2 {
                0.0
            } else {
                let last = *st.frame_wall.back().unwrap_or(&0.0);
                let first = *st.frame_wall.front().unwrap_or(&0.0);
                (count as f64 - 1.0) / (last - first).max(1e-9)
            };
            let agg_frames = st.agg_frames;
            let upd: HashMap<String, f64> = st.agg_update.clone();
            let rnd: HashMap<String, f64> = st.agg_render.clone();
            st.agg_update.clear();
            st.agg_render.clear();
            st.agg_frames = 0;
            let sample = st.gen_sample.take();
            (count, avg, max, fps, agg_frames, upd, rnd, sample)
        };

        // CPU процесса между отчётами (Windows: GetProcessTimes; иначе 0%).
        let wall_cpu = self.wall_seconds();
        let wall_delta = wall_cpu - {
            let st = self.state.lock().unwrap();
            st.prev_wall_cpu
        };
        let cpu_percent = process_cpu_percent(wall_delta);
        {
            let mut st = self.state.lock().unwrap();
            st.prev_wall_cpu = wall_cpu;
            st.cpu_percent = cpu_percent;
        }

        // GPU-секции (аналог Gpu.SnapshotAndReset()).
        let mut gpu_total = 0.0f64;
        let mut gpu_frames = 0usize;
        let mut gpu_sections: Vec<(String, f64)> = Vec::new();
        if let Ok(guard) = self.gpu.lock() {
            if let Some(gpu) = guard.as_ref() {
                gpu.snapshot_and_reset();
                gpu_frames = gpu.frames_measured();
                gpu_sections = gpu.last_results();
                gpu_total = gpu_sections.iter().map(|(_, v)| *v).sum();
            }
        }

        text.push('\n');
        text.push_str("===== PROFILER =====\n");
        text.push_str(&format!(
            "CPU: {:6.1}%   cores: {}   FPS: {:6.0}   frames sampled: {:4}   avg frame: {:8.2} ms   worst frame: {:8.2} ms   (budget 16.67ms @60fps)\n",
            cpu_percent,
            std::thread::available_parallelism().map(|n| n.get()).unwrap_or(1),
            fps,
            count,
            avg,
            max
        ));

        if agg_frames > 0 {
            text.push_str(&format!(
                "  -- CPU per frame (avg over {agg_frames} frames) --\n"
            ));
            append_cpu_table(&mut text, "Update", &upd, agg_frames);
            append_cpu_table(&mut text, "Render", &rnd, agg_frames);
            let update_total: f64 = upd.values().sum::<f64>() / agg_frames as f64;
            let render_total: f64 = rnd.values().sum::<f64>() / agg_frames as f64;
            text.push_str(&format!(
                "  {:<24} {:8.2} ms   (Update {update_total:.2} + Render {render_total:.2})\n",
                "TOTAL",
                update_total + render_total
            ));
        } else {
            text.push_str("  (no frame sections recorded yet)\n");
        }

        if gpu_frames > 0 {
            text.push_str(&format!(
                "  -- GPU per frame (avg over {gpu_frames} frames, async timers) --\n"
            ));
            gpu_sections.sort_by(|a, b| b.1.partial_cmp(&a.1).unwrap());
            for (name, value) in &gpu_sections {
                let pct = if gpu_total > 0.0 {
                    value / gpu_total * 100.0
                } else {
                    0.0
                };
                let bar = "#".repeat(std::cmp::min(40, (pct / 2.5) as usize));
                text.push_str(&format!(
                    "  {name:<24} {value:8.3} ms  {pct:5.1}%  {bar}\n"
                ));
            }
            text.push_str(&format!(
                "  {:<24} {:8.3} ms   (vs frame budget 16.67ms)\n",
                "GPU.Total", gpu_total
            ));
        } else {
            text.push_str("  GPU: no async timer data yet (first frames after enable)\n");
        }

        let bg_gen_ms = take_f64(&self.bg_gen_ms_bits);
        let bg_mesh_ms = take_f64(&self.bg_mesh_ms_bits);
        let bg_gen_calls = self.bg_gen_calls.swap(0, Ordering::Relaxed);
        let bg_mesh_calls = self.bg_mesh_calls.swap(0, Ordering::Relaxed);
        let bg_gen_dup = self.bg_gen_duplicates.swap(0, Ordering::Relaxed);
        let bg_gen_enq = self.bg_gen_enqueued.swap(0, Ordering::Relaxed);
        let bg_total = bg_gen_ms + bg_mesh_ms;

        if bg_total > 0.0 || bg_gen_enq > 0 {
            let span = if count < 2 {
                1.0
            } else {
                let st = self.state.lock().unwrap();
                let last = *st.frame_wall.back().unwrap_or(&0.0);
                let first = *st.frame_wall.front().unwrap_or(&0.0);
                (last - first).max(1e-9)
            };
            let gen_per_sec = bg_gen_ms / span;
            let mesh_per_sec = bg_mesh_ms / span;
            let gen_pct = if bg_total > 0.0 { bg_gen_ms / bg_total * 100.0 } else { 0.0 };
            let mesh_pct = if bg_total > 0.0 { bg_mesh_ms / bg_total * 100.0 } else { 0.0 };
            let gen_core = gen_per_sec / 1000.0;
            let mesh_core = mesh_per_sec / 1000.0;
            let gen_bar = "#".repeat(std::cmp::min(40, (gen_pct / 2.5) as usize));
            let mesh_bar = "#".repeat(std::cmp::min(40, (mesh_pct / 2.5) as usize));
            text.push_str("  -- background threads (per sec) --\n");
            text.push_str(&format!(
                "  {:<24} {:8.2} ms/s  {:6.2} core  {:6} calls  {:5.1}%  {gen_bar}\n",
                "Thread.Gen", gen_per_sec, gen_core, bg_gen_calls, gen_pct
            ));
            text.push_str(&format!(
                "  {:<24} {:8.2} ms/s  {:6.2} core  {:6} calls  {:5.1}%  {mesh_bar}\n",
                "Thread.Mesh", mesh_per_sec, mesh_core, bg_mesh_calls, mesh_pct
            ));
            text.push_str(&format!(
                "  {:<24} {:8.2} ms/s  {:6.2} core\n",
                "Thread.Total",
                gen_per_sec + mesh_per_sec,
                gen_core + mesh_core
            ));

            let dup_rate = if bg_gen_calls > 0 {
                bg_gen_dup as f64 / bg_gen_calls as f64 * 100.0
            } else {
                0.0
            };
            text.push_str(&format!(
                "  Gen enqueued: {bg_gen_enq}   Gen wasted (already loaded): {bg_gen_dup} ({dup_rate:5.1}% of gen calls)\n"
            ));
            let failed = self.bg_gen_failed.swap(0, Ordering::Relaxed);
            let total = self.bg_gen_total.swap(0, Ordering::Relaxed);
            text.push_str(&format!(
                "  Gen total generated (lifetime): {total}   chunks currently in _chunks: {chunks}\n"
            ));
            text.push_str(&format!(
                "  Gen queue: {chunks_in_set} in dedup-set, {chan} buffered in channel   (gap {} = stuck/never-picked-up)\n",
                chunks_in_set - chan
            ));
            text.push_str(&format!("  Gen FAILED (exception): {failed}\n"));
            if let Some(sample) = sample {
                text.push_str(&format!("  Gen pending split: {sample}\n"));
            }
        }
        text.push_str("================================\n");

        println!("{text}");
        // Никогда не даём IO сломать профайлер.
        if let Ok(mut file) = std::fs::OpenOptions::new()
            .create(true)
            .append(true)
            .open("profiler.log")
        {
            let _ = file.write_all(text.as_bytes());
        }

        if let Ok(mut st) = self.state.lock() {
            st.max_frame_ms = 0.0;
        }
    }

    fn wall_seconds(&self) -> f64 {
        let st = self.state.lock().unwrap();
        st.wall_start.elapsed().as_secs_f64()
    }

    /// Аналог `Dispose()`: останавливает фоновый поток отчётов.
    pub fn dispose(&self) {
        self.running.store(false, Ordering::Relaxed);
        if let Ok(gpu) = self.gpu.lock() {
            if let Some(gpu) = gpu.as_ref() {
                gpu.dispose();
            }
        }
    }
}

impl Drop for Profiler {
    fn drop(&mut self) {
        self.running.store(false, Ordering::Relaxed);
    }
}

fn push_frame(st: &mut ProfilerState) {
    st.max_frame_ms = st.max_frame_ms.max(st.last_frame_ms);
    let wall = st.wall_start.elapsed().as_secs_f64();
    st.frame_times.push_back(st.last_frame_ms);
    st.frame_wall.push_back(wall);
    if st.frame_times.len() > FRAME_HISTORY {
        st.frame_times.pop_front();
        st.frame_wall.pop_front();
    }
}

fn aggregate(sections: &[Span], agg: &mut HashMap<String, f64>) {
    for s in sections {
        *agg.entry(s.name.clone()).or_insert(0.0) += s.milliseconds;
    }
}

fn append_cpu_table(text: &mut String, label: &str, sections: &HashMap<String, f64>, frames: u64) {
    let total: f64 = sections.values().sum::<f64>() / frames as f64;
    let mut sorted: Vec<(&String, &f64)> = sections.iter().collect();
    sorted.sort_by(|a, b| b.1.partial_cmp(a.1).unwrap());
    for (name, value) in sorted {
        let ms_per_frame = value / frames as f64;
        let pct = if total > 0.0 {
            ms_per_frame / total * 100.0
        } else {
            0.0
        };
        let bar = "#".repeat(std::cmp::min(40, (pct / 2.5) as usize));
        text.push_str(&format!(
            "  {name:<24} {ms_per_frame:8.2} ms  {pct:5.1}%  {bar}\n"
        ));
    }
    text.push_str(&format!("  {label}.Total{:26} {total:8.2} ms\n", ""));
}

// --- атомарное накопление f64 через биты (как Interlocked.Exchange в C#) ---

fn add_f64(bits: &AtomicU64, value: f64) {
    let mut cur = bits.load(Ordering::Relaxed);
    loop {
        let new = f64::from_bits(cur) + value;
        match bits.compare_exchange_weak(cur, new.to_bits(), Ordering::Relaxed, Ordering::Relaxed) {
            Ok(_) => break,
            Err(actual) => cur = actual,
        }
    }
}

fn take_f64(bits: &AtomicU64) -> f64 {
    f64::from_bits(bits.swap(0, Ordering::Relaxed))
}

// --- CPU процесса ---

#[cfg(windows)]
fn process_cpu_percent(wall_delta: f64) -> f64 {
    use std::sync::OnceLock;

    #[repr(C)]
    #[derive(Default, Clone, Copy)]
    struct FileTime {
        low: u32,
        high: u32,
    }

    #[repr(C)]
    #[derive(Default, Clone, Copy)]
    struct ProcessTimes {
        creation: FileTime,
        exit: FileTime,
        kernel: FileTime,
        user: FileTime,
    }

    unsafe extern "system" {
        fn GetCurrentProcess() -> *mut std::ffi::c_void;
        fn GetProcessTimes(
            handle: *mut std::ffi::c_void,
            creation: *mut FileTime,
            exit: *mut FileTime,
            kernel: *mut FileTime,
            user: *mut FileTime,
        ) -> i32;
    }

    fn to_seconds(ft: &FileTime) -> f64 {
        let ticks = ((ft.high as u64) << 32) | ft.low as u64;
        // 100 нс тики.
        ticks as f64 / 10_000_000.0
    }

    static PREV: OnceLock<Mutex<f64>> = OnceLock::new();
    let prev = PREV.get_or_init(|| Mutex::new(0.0));

    unsafe {
        let mut times = ProcessTimes::default();
        if GetProcessTimes(
            GetCurrentProcess(),
            &mut times.creation,
            &mut times.exit,
            &mut times.kernel,
            &mut times.user,
        ) == 0
        {
            return 0.0;
        }
        let cur = to_seconds(&times.kernel) + to_seconds(&times.user);
        let mut prev = prev.lock().unwrap();
        let delta = cur - *prev;
        *prev = cur;
        if wall_delta > 0.0 {
            let cores = std::thread::available_parallelism()
                .map(|n| n.get() as f64)
                .unwrap_or(1.0);
            100.0f64.min(delta / (wall_delta * cores) * 100.0)
        } else {
            0.0
        }
    }
}

#[cfg(not(windows))]
fn process_cpu_percent(_wall_delta: f64) -> f64 {
    0.0
}
