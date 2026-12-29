use std::collections::HashMap;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex};

use wgpu::{
    Buffer, BufferDescriptor, BufferUsages, CommandEncoder, Device, Maintain, MapMode, QuerySet,
    QuerySetDescriptor, QueryType,
};

const RING_SIZE: usize = 3;
const MAX_SECTIONS: usize = 32;
/// Таймстампы: пара (begin, end) на секцию.
const PER_RING: u32 = (MAX_SECTIONS * 2) as u32;
const TOTAL_QUERIES: u32 = (RING_SIZE as u32) * PER_RING;
const QUERY_SIZE: u64 = 8;

type SectionRange = (u64, u64);

/// GPU-тайминг через timestamp-запросы (аналог `GpuProfiler` с
/// `GL_TIME_ELAPSED` в C#).
///
/// Кольцо из 3 «поколений»: результаты читаются через `resolve_query_set` +
/// копирование в MAP_READ-буфер и `map_async` — CPU не блокируется на GPU
/// (как и в GL-версии: `QueryCounterAvailable` → немедленный
/// `GetQueryObject` без сталла конвейера).
///
/// Отличие от GL: `glBeginQuery/glEndQuery` жили вне контекста команд, а
/// wgpu пишет таймстампы только через `CommandEncoder`, поэтому
/// [`GpuProfiler::begin`]/[`GpuProfiler::end`] принимают энкодер.
///
/// Требует фичу `TIMESTAMP_QUERY_INSIDE_ENCODERS`; если её нет у устройства,
/// профайлер молча не записывает таймстампы (см. [`GpuProfiler::supported`]).
pub struct GpuProfiler {
    enabled: AtomicBool,
    inner: Mutex<Inner>,
    /// Готовые диапазоны readback'а (вместо mpsc::Receiver, который не Sync).
    completed: Arc<Mutex<Vec<SectionRange>>>,
}

struct PendingQuery {
    name: String,
    begin: u32,
    end: u32,
}

#[derive(Default)]
struct Inner {
    query_set: Option<QuerySet>,
    resolve_buffer: Option<Buffer>,
    readback: Option<Buffer>,
    rings: [Vec<PendingQuery>; RING_SIZE],
    /// Сколько пар занято в каждом кольце (слоты `base + i*2`).
    next_slot: [u32; RING_SIZE],
    /// Открытая секция: (имя, индекс begin-таймстампа).
    open: Option<(String, u32)>,
    /// Диапазон, ожидающий завершения map_async (не больше одного).
    inflight: Option<SectionRange>,
    /// Имена секций в currently-inflight диапазоне: (begin, end, имя).
    pending_names: Vec<(u32, u32, String)>,

    accum: HashMap<String, f64>,
    frames: HashMap<String, u32>,
    last_results: Vec<(String, f64)>,
    frames_measured: usize,
    supported: bool,
}

impl GpuProfiler {
    pub fn new(device: &Device) -> Self {
        let supported = device
            .features()
            .contains(wgpu::Features::TIMESTAMP_QUERY_INSIDE_ENCODERS);

        let query_set = supported.then(|| {
            device.create_query_set(&QuerySetDescriptor {
                label: Some("gpu_profiler"),
                ty: QueryType::Timestamp,
                count: TOTAL_QUERIES,
            })
        });

        let size = TOTAL_QUERIES as u64 * QUERY_SIZE;
        let resolve_buffer = device.create_buffer(&BufferDescriptor {
            label: Some("gpu_profiler_resolve"),
            size,
            usage: BufferUsages::QUERY_RESOLVE | BufferUsages::COPY_SRC,
            mapped_at_creation: false,
        });
        let readback = device.create_buffer(&BufferDescriptor {
            label: Some("gpu_profiler_readback"),
            size,
            usage: BufferUsages::COPY_DST | BufferUsages::MAP_READ,
            mapped_at_creation: false,
        });

        Self {
            enabled: AtomicBool::new(false),
            inner: Mutex::new(Inner {
                query_set,
                resolve_buffer: Some(resolve_buffer),
                readback: Some(readback),
                supported,
                ..Default::default()
            }),
            completed: Arc::new(Mutex::new(Vec::new())),
        }
    }

    pub fn enable(&self) {
        self.enabled.store(true, Ordering::Relaxed);
    }

    pub fn disable(&self) {
        self.enabled.store(false, Ordering::Relaxed);
        if let Ok(mut inner) = self.inner.lock() {
            inner.open = None;
            for ring in &mut inner.rings {
                ring.clear();
            }
            for slot in &mut inner.next_slot {
                *slot = 0;
            }
        }
    }

    pub fn enabled(&self) -> bool {
        self.enabled.load(Ordering::Relaxed)
    }

    pub fn supported(&self) -> bool {
        self.inner.lock().unwrap().supported
    }

    /// В начале кадра: прокачивает готовые map'ы, читает самое старое кольцо
    /// (RING_SIZE кадров назад GPU наверняка отработал эти запросы) и
    /// сдвигает кольцо.
    pub fn begin_frame(&self, encoder: &mut CommandEncoder, device: &Device) {
        if !self.enabled.load(Ordering::Relaxed) {
            return;
        }
        self.pump(device);

        let mut inner = self.inner.lock().unwrap();
        if !inner.supported {
            return;
        }
        // Пока предыдущий readback замаплен — новый map невозможен.
        if inner.inflight.is_some() {
            return;
        }
        inner.drain_oldest_ring(encoder, &self.completed);
    }

    /// В конце кадра (перед Present): закрывает незакрытую секцию.
    pub fn end_frame(&self, encoder: &mut CommandEncoder) {
        if !self.enabled.load(Ordering::Relaxed) {
            return;
        }
        if let Ok(mut inner) = self.inner.lock() {
            inner.end_section(encoder);
        }
    }

    pub fn begin(&self, encoder: &mut CommandEncoder, name: &str) {
        if !self.enabled.load(Ordering::Relaxed) {
            return;
        }
        if let Ok(mut inner) = self.inner.lock() {
            inner.begin_section(encoder, name);
        }
    }

    pub fn end(&self, encoder: &mut CommandEncoder) {
        if !self.enabled.load(Ordering::Relaxed) {
            return;
        }
        if let Ok(mut inner) = self.inner.lock() {
            inner.end_section(encoder);
        }
    }

    /// Собрать готовые результаты в `last_results` (среднее на кадр) и
    /// сбросить агрегаторы — вызывается CPU-профайлером раз в отчёт.
    pub fn snapshot_and_reset(&self) {
        if let Ok(mut inner) = self.inner.lock() {
            inner.last_results.clear();
            inner.frames_measured = 0;
            let frames = std::mem::take(&mut inner.frames);
            for (name, sum) in std::mem::take(&mut inner.accum) {
                let f = frames.get(&name).copied().unwrap_or(0);
                if f > 0 {
                    inner.frames_measured = inner.frames_measured.max(f as usize);
                    inner.last_results.push((name, sum / f as f64));
                }
            }
        }
    }

    pub fn last_results(&self) -> Vec<(String, f64)> {
        self.inner.lock().unwrap().last_results.clone()
    }

    pub fn frames_measured(&self) -> usize {
        self.inner.lock().unwrap().frames_measured
    }

    /// Прокачивает завершённые map'ы (не блокируется: `Maintain::Poll`).
    fn pump(&self, device: &Device) {
        let _ = device.poll(Maintain::Poll);
        let completed: Vec<SectionRange> = std::mem::take(&mut *self.completed.lock().unwrap());
        if completed.is_empty() {
            return;
        }
        let mut inner = self.inner.lock().unwrap();
        for range in completed {
            if inner.inflight == Some(range) {
                inner.ingest_readback(range);
                inner.inflight = None;
            }
        }
    }

    pub fn dispose(&self) {
        self.enabled.store(false, Ordering::Relaxed);
        if let Ok(mut inner) = self.inner.lock() {
            inner.open = None;
            inner.inflight = None;
            inner.pending_names.clear();
            for ring in &mut inner.rings {
                ring.clear();
            }
        }
    }
}

impl Inner {
    fn ring_base(ring: usize) -> u32 {
        ring as u32 * PER_RING
    }

    fn begin_section(&mut self, encoder: &mut CommandEncoder, name: &str) {
        self.end_section(encoder);
        let Some(query_set) = self.query_set.as_ref() else {
            return;
        };
        let ring = RING_SIZE - 1;
        let slot = self.next_slot[ring];
        if slot >= MAX_SECTIONS as u32 {
            return; // Лимит секций на кадр (MaxSections в C#).
        }
        let index = Self::ring_base(ring) + slot * 2;
        encoder.write_timestamp(query_set, index);
        self.open = Some((name.to_string(), index));
    }

    fn end_section(&mut self, encoder: &mut CommandEncoder) {
        let Some((name, begin)) = self.open.take() else {
            return;
        };
        let Some(query_set) = self.query_set.as_ref() else {
            return;
        };
        let end = begin + 1;
        encoder.write_timestamp(query_set, end);
        let ring = RING_SIZE - 1;
        self.rings[ring].push(PendingQuery { name, begin, end });
        self.next_slot[ring] += 1;
    }

    /// Resolve + copy старого кольца в readback и запуск map_async.
    fn drain_oldest_ring(
        &mut self,
        encoder: &mut CommandEncoder,
        completed: &Arc<Mutex<Vec<SectionRange>>>,
    ) {
        let entries = std::mem::take(&mut self.rings[0]);
        self.next_slot[0] = 0;
        // Сдвигаем кольцо: 1→0, 2→1, пустое 0→2 (текущее = RING_SIZE-1).
        self.rings.rotate_left(1);
        self.next_slot.rotate_left(1);

        if entries.is_empty() {
            return;
        }

        let (Some(query_set), Some(resolve_buffer), Some(readback)) = (
            self.query_set.as_ref(),
            self.resolve_buffer.as_ref(),
            self.readback.as_ref(),
        ) else {
            return;
        };

        let min = entries.iter().map(|e| e.begin).min().unwrap();
        let max = entries.iter().map(|e| e.end).max().unwrap();
        let first = min as u64;
        let count = (max - min + 1) as u64;

        encoder.resolve_query_set(query_set, min..(max + 1), resolve_buffer, first * QUERY_SIZE);
        encoder.copy_buffer_to_buffer(
            resolve_buffer,
            first * QUERY_SIZE,
            readback,
            first * QUERY_SIZE,
            count * QUERY_SIZE,
        );

        let range: SectionRange = (first * QUERY_SIZE, (first + count) * QUERY_SIZE);
        let completed = Arc::clone(completed);
        let expected = range;
        readback.slice(range.0..range.1).map_async(MapMode::Read, move |result| {
            if result.is_ok() {
                completed.lock().unwrap().push(expected);
            }
        });
        self.inflight = Some(range);
        self.pending_names = entries
            .into_iter()
            .map(|e| (e.begin, e.end, e.name))
            .collect();
    }

    fn ingest_readback(&mut self, (start, end): SectionRange) {
        let Some(readback) = self.readback.as_ref() else {
            return;
        };
        let names = std::mem::take(&mut self.pending_names);
        let mapping = readback.slice(start..end).get_mapped_range();
        for (begin, end_idx, name) in names {
            let b_off = (begin as u64 * QUERY_SIZE - start) as usize;
            let e_off = (end_idx as u64 * QUERY_SIZE - start) as usize;
            if e_off + 8 > mapping.len() || b_off + 8 > mapping.len() {
                continue;
            }
            let begin_ns = u64::from_le_bytes(mapping[b_off..b_off + 8].try_into().unwrap());
            let end_ns = u64::from_le_bytes(mapping[e_off..e_off + 8].try_into().unwrap());
            if end_ns > begin_ns {
                let ms = (end_ns - begin_ns) as f64 / 1_000_000.0;
                *self.accum.entry(name.clone()).or_insert(0.0) += ms;
                *self.frames.entry(name).or_insert(0) += 1;
            }
        }
        drop(mapping);
        readback.unmap();
    }
}
