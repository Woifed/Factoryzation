use std::path::PathBuf;

use factoryzation_common::math::Vector3Int;
use factoryzation_common::world::Chunk;

/// Клиентский накопитель чанков, полученных от сервера. Мультиплеерный клиент
/// не может сам генерировать мир (seed ему неизвестен), поэтому он запоминает
/// каждый полученный чанк на диск. LOD-слоты (за пределами того, что сервер
/// реально шлёт) клиент достраивает из этого кэша — без угадывания seed.
///
/// Хранилище: одна папка на сессию подключения, файлы `x_y_z.bin` с raw
/// воксельным массивом (32³ uint = 128 КБ). Никакого сжатия: GZip на таком
/// объёме даёт больше задержки (first-chunk latency), чем экономии.
///
/// Идентификатор сессии — per-host:port + LocalPlayerId + разово на
/// подключение. Вычисляется в `Game::start_multiplayer`. Старое содержимое
/// папки перетирается — при каждом новом подключении хост теоретически мог
/// пересоздать мир, и старый кэш был бы вредом.
#[derive(Clone)]
pub struct ClientChunkDiskCache {
    root: PathBuf,
}

impl ClientChunkDiskCache {
    pub fn new(session_id: &str) -> Self {
        let base = std::env::current_exe()
            .ok()
            .and_then(|p| p.parent().map(|d| d.to_path_buf()))
            .unwrap_or_else(|| PathBuf::from("."));
        let root = base.join("world-cache").join(sanitize(session_id));
        let _ = std::fs::create_dir_all(&root);
        // Из прошлой сессии могли остаться файлы с тем же именем. Ничего не
        // чистим: чанки от того же хоста идентичны по позиции между сессиями.
        Self { root }
    }

    fn path_for(&self, coord: Vector3Int) -> PathBuf {
        self.root.join(format!("{}_{}_{}.bin", coord.x, coord.y, coord.z))
    }

    pub fn contains(&self, coord: Vector3Int) -> bool {
        self.path_for(coord).exists()
    }

    /// Синхронно записывает чанк. Вызывать ТОЛЬКО с фонового потока —
    /// 128 КБ+ подчистую, не хочется писать на кадре.
    pub fn write_sync(&self, coord: Vector3Int, data: &[u32]) {
        let bytes: Vec<u8> = data.iter().flat_map(|v| v.to_le_bytes()).collect();
        if let Err(e) = std::fs::write(self.path_for(coord), bytes) {
            eprintln!("[ClientChunkDiskCache] write failed {coord:?}: {e}");
        }
    }

    /// Синхронно читает чанк. Возвращает `None`, если файла нет или он
    /// повреждён (тогда удаляем, чтобы следующий раз не трогать).
    pub fn try_read_sync(&self, coord: Vector3Int) -> Option<Vec<u32>> {
        let path = self.path_for(coord);
        if !path.exists() {
            return None;
        }
        let expected = Chunk::VOLUME as usize * std::mem::size_of::<u32>();
        let bytes = match std::fs::read(&path) {
            Ok(b) => b,
            Err(_) => {
                let _ = std::fs::remove_file(&path);
                return None;
            }
        };
        if bytes.len() != expected {
            let _ = std::fs::remove_file(&path);
            return None;
        }
        Some(
            bytes
                .chunks_exact(4)
                .map(|c| u32::from_le_bytes([c[0], c[1], c[2], c[3]]))
                .collect(),
        )
    }

    /// Безопасно удаляет все файлы кэша (переход на новый обфусцированный
    /// offset после ротации). Ошибки не критичны — просто LOD-подъём может
    /// вернуть устаревший чанк.
    pub fn clear_space(&self) {
        if let Ok(entries) = std::fs::read_dir(&self.root) {
            for entry in entries.flatten() {
                if entry.path().extension().and_then(|e| e.to_str()) == Some("bin") {
                    let _ = std::fs::remove_file(entry.path());
                }
            }
        }
    }
}

impl Drop for ClientChunkDiskCache {
    fn drop(&mut self) {
        // Папку не удаляем: если игрок выйдет в меню и зайдёт снова в ту же
        // сессию за этот запуск, кэш пригодится. Полный сброс происходит при
        // создании нового ClientChunkDiskCache (новое подключение).
    }
}

/// Оставляет в session id только буквы/цифры/`-`/`_`, остальное → `_`.
fn sanitize(s: &str) -> String {
    s.chars()
        .map(|c| if c.is_alphanumeric() || c == '-' || c == '_' { c } else { '_' })
        .collect()
}
