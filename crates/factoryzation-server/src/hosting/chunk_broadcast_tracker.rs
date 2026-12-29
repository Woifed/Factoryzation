use std::collections::HashMap;

use factoryzation_common::math::Vector3Int;

/// Ключ дедупа: серверные координаты чанка.
type ChunkKey = (i32, i32, i32);

/// Хост: дедупликация рассылки чанков. Для каждого игрока хранит
/// фингерпринт последнего отправленного чанка (версия данных чанка +
/// версия координатного offset'а), чтобы не пересылать неизменённые
/// чанки в каждом цикле стриминга и автоматически переотправлять их
/// после ротации offset'ов.
#[derive(Default)]
pub struct ChunkBroadcastTracker {
    seen: HashMap<i32, HashMap<ChunkKey, (i32, i32)>>,
}

impl ChunkBroadcastTracker {
    pub fn new() -> Self {
        Self::default()
    }

    pub fn should_send(
        &self,
        player_id: i32,
        server_coord: &Vector3Int,
        chunk_data_version: i32,
        coord_offset_version: i32,
    ) -> bool {
        let Some(per_player) = self.seen.get(&player_id) else {
            return true;
        };
        let Some(last) = per_player.get(&key(server_coord)) else {
            return true;
        };
        last.0 != chunk_data_version || last.1 != coord_offset_version
    }

    pub fn mark_sent(
        &mut self,
        player_id: i32,
        server_coord: &Vector3Int,
        chunk_data_version: i32,
        coord_offset_version: i32,
    ) {
        self.seen
            .entry(player_id)
            .or_default()
            .insert(key(server_coord), (chunk_data_version, coord_offset_version));
    }

    /// Сброс дедупа игрока: спавн в новом месте или ротация offset'а.
    pub fn reset_player(&mut self, player_id: i32) {
        self.seen.remove(&player_id);
    }

    pub fn clear(&mut self) {
        self.seen.clear();
    }
}

#[inline]
fn key(v: &Vector3Int) -> ChunkKey {
    (v.x, v.y, v.z)
}
