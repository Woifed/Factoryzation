use std::fs::File;
use std::io::BufReader;
use std::path::PathBuf;
use std::time::{SystemTime, UNIX_EPOCH};

use rodio::{Decoder, OutputStream, OutputStreamHandle, Sink};

use crate::ResourceLocator;

/// Мини-ГПСЧ (xorshift64*) — вместо `System.Random`, чтобы не тянуть
/// зависимость `rand` ради перемешивания плейлиста.
struct Rng(u64);

impl Rng {
    fn new() -> Self {
        let nanos = SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .map(|d| d.as_nanos() as u64)
            .unwrap_or(0x9E37_79B9_7F4A_7C15);
        Self(nanos | 1)
    }

    fn next_u64(&mut self) -> u64 {
        let mut x = self.0;
        x ^= x >> 12;
        x ^= x << 25;
        x ^= x >> 27;
        self.0 = x;
        x.wrapping_mul(0x2545_F491_4F6C_DD1D)
    }

    /// В диапазоне `[0, n)` (n > 0), как `Random.Next(i + 1)`.
    fn next_below(&mut self, n: u64) -> u64 {
        self.next_u64() % n
    }
}

/// Музыкальный плеер с рандомизированным плейлистом (аналог `AudioManager`
/// из C#: NAudio `VorbisWaveReader` + `WaveOutEvent` → rodio `Decoder` + `Sink`).
///
/// Логика один-в-один перенесена: перетасованный порядок без повторов,
/// пауза 10 с между треками (`Update(dt)`), громкость `0..=1`.
pub struct AudioManager {
    volume: f32,
    initialized: bool,

    _stream: Option<OutputStream>,
    handle: Option<OutputStreamHandle>,
    sink: Option<Sink>,

    music_files: Vec<PathBuf>,
    playlist_order: Vec<usize>,
    played_indices: std::collections::HashSet<usize>,
    playlist_position: usize,
    playlist_active: bool,
    next_track_delay: f32,
    waiting_for_next_track: bool,

    rng: Rng,
}

impl Default for AudioManager {
    fn default() -> Self {
        Self::new()
    }
}

impl AudioManager {
    pub fn new() -> Self {
        Self {
            volume: 1.0,
            initialized: false,
            _stream: None,
            handle: None,
            sink: None,
            music_files: Vec::new(),
            playlist_order: Vec::new(),
            played_indices: std::collections::HashSet::new(),
            playlist_position: 0,
            playlist_active: false,
            next_track_delay: 0.0,
            waiting_for_next_track: false,
            rng: Rng::new(),
        }
    }

    pub fn initialize(&mut self, master_volume: f32) -> bool {
        self.volume = master_volume.clamp(0.0, 1.0);
        match OutputStream::try_default() {
            Ok((stream, handle)) => {
                self._stream = Some(stream);
                self.handle = Some(handle);
                self.initialized = true;
                true
            }
            Err(_) => false,
        }
    }

    pub fn load_music_from_file(&mut self, full_path: &str) -> bool {
        if !self.initialized {
            return false;
        }
        self.stop();
        self.cleanup_playback();

        let file = match File::open(full_path) {
            Ok(f) => f,
            Err(_) => return false,
        };
        let decoder = match Decoder::new(BufReader::new(file)) {
            Ok(d) => d,
            Err(_) => return false,
        };
        let handle = match self.handle.as_ref() {
            Some(h) => h,
            None => return false,
        };
        let sink = match Sink::try_new(handle) {
            Ok(s) => s,
            Err(_) => return false,
        };
        sink.set_volume(self.volume);
        sink.append(decoder);
        sink.play();
        self.sink = Some(sink);
        true
    }

    pub fn start_playlist(&mut self) {
        self.music_files.clear();

        if let Some(dir) = ResourceLocator::try_resolve("Sounds") {
            if dir.is_dir() {
                let mut files: Vec<PathBuf> = std::fs::read_dir(&dir)
                    .map(|it| {
                        it.filter_map(|e| e.ok().map(|e| e.path()))
                            .filter(|p| {
                                p.extension()
                                    .and_then(|e| e.to_str())
                                    .map(|e| e.eq_ignore_ascii_case("ogg"))
                                    .unwrap_or(false)
                            })
                            .collect()
                    })
                    .unwrap_or_default();
                // Перемешивание (как OrderBy(_ => SharedRng.Next())).
                for i in (1..files.len()).rev() {
                    let j = self.rng.next_below(i as u64 + 1) as usize;
                    files.swap(i, j);
                }
                self.music_files = files;
            }
        }

        if self.music_files.is_empty() {
            return;
        }

        self.played_indices.clear();
        self.playlist_active = true;
        self.waiting_for_next_track = false;
        self.next_track_delay = 0.0;
        self.build_shuffled_queue();
        self.play_current_track();
    }

    pub fn stop_playlist(&mut self) {
        self.playlist_active = false;
        self.waiting_for_next_track = false;
        self.next_track_delay = 0.0;
        self.stop();
        self.cleanup_playback();
    }

    pub fn update(&mut self, dt: f32) {
        if !self.playlist_active {
            return;
        }

        if self.waiting_for_next_track {
            self.next_track_delay -= dt;
            if self.next_track_delay <= 0.0 {
                self.waiting_for_next_track = false;
                self.play_current_track();
            }
            return;
        }

        let playing = self.sink.as_ref().map(|s| !s.empty()).unwrap_or(false);
        if !playing {
            self.waiting_for_next_track = true;
            self.next_track_delay = 10.0;
        }
    }

    fn build_shuffled_queue(&mut self) {
        self.playlist_order = (0..self.music_files.len()).collect();
        for i in (1..self.playlist_order.len()).rev() {
            let j = self.rng.next_below(i as u64 + 1) as usize;
            self.playlist_order.swap(i, j);
        }
        self.playlist_position = 0;
    }

    fn play_current_track(&mut self) {
        if !self.playlist_active || self.music_files.is_empty() {
            return;
        }

        if self.played_indices.len() >= self.music_files.len() {
            self.played_indices.clear();
            self.build_shuffled_queue();
        }

        let file_index = self.playlist_order[self.playlist_position];
        self.played_indices.insert(file_index);
        self.playlist_position += 1;

        if self.playlist_position >= self.playlist_order.len() {
            self.build_shuffled_queue();
        }

        let path = self.music_files[file_index].clone();
        // Пропускаем битый файл — следующий попробуем в следующем update.
        let _ = self.load_music_from_file(&path.to_string_lossy());
    }

    pub fn set_volume(&mut self, volume: f32) {
        self.volume = volume.clamp(0.0, 1.0);
        if let Some(sink) = self.sink.as_ref() {
            sink.set_volume(self.volume);
        }
    }

    pub fn is_playing(&self) -> bool {
        self.sink.as_ref().map(|s| !s.empty()).unwrap_or(false)
    }

    pub fn stop(&mut self) {
        if let Some(sink) = self.sink.as_ref() {
            sink.stop();
        }
    }

    pub fn update_volume(&mut self, master_volume: f32) {
        self.set_volume(master_volume);
    }

    fn cleanup_playback(&mut self) {
        if let Some(sink) = self.sink.take() {
            sink.stop();
            sink.clear();
        }
        self.sink = None;
    }

    /// Аналог `Dispose()`: освобождает устройство вывода.
    pub fn dispose(&mut self) {
        self.cleanup_playback();
        self.handle = None;
        self._stream = None;
        self.initialized = false;
    }
}
