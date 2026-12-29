use std::collections::HashMap;

use crate::math::math_helper::Vector3Int;

/// Реестр отправленных клиентом BlockChange-предложений с TTL.
/// Пока координата «в ожидании», повторные предложения блокируются:
/// если эха от хоста нет до истечения TTL — сервер отклонил изменение,
/// и слот освобождается (иначе — вечная «дыра» в мире клиента).
pub struct PendingBlockChangeTracker {
    pending: HashMap<Vector3Int, f32>,
}

impl PendingBlockChangeTracker {
    pub const DEFAULT_TTL_SECONDS: f32 = 2.0;

    pub fn new() -> Self {
        Self {
            pending: HashMap::new(),
        }
    }

    pub fn track(&mut self, position: Vector3Int, now: f32) {
        self.pending
            .insert(position, now + Self::DEFAULT_TTL_SECONDS);
    }

    pub fn track_with_ttl(&mut self, position: Vector3Int, now: f32, ttl_seconds: f32) {
        self.pending.insert(position, now + ttl_seconds);
    }

    pub fn is_pending(&mut self, position: Vector3Int, now: f32) -> bool {
        let Some(&expiry) = self.pending.get(&position) else {
            return false;
        };
        if now > expiry {
            self.pending.remove(&position);
            return false;
        }
        true
    }

    pub fn clear(&mut self, position: Vector3Int) {
        self.pending.remove(&position);
    }
}

impl Default for PendingBlockChangeTracker {
    fn default() -> Self {
        Self::new()
    }
}