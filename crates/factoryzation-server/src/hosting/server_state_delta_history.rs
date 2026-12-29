use std::collections::HashMap;

use factoryzation_common::networking::ServerPlayerState;

/// История последнего отправленного снимка ServerState для дельта-сжатия.
/// Одна общая история для всех получателей: при подключении нового игрока
/// она сбрасывается, чтобы следующий тик ушёл ПОЛНЫЙ снимок.
#[derive(Default)]
pub struct ServerStateDeltaHistory {
    last: HashMap<i32, ServerPlayerState>,
}

impl ServerStateDeltaHistory {
    pub fn new() -> Self {
        Self::default()
    }

    pub fn try_get(&self, player_id: i32) -> Option<&ServerPlayerState> {
        self.last.get(&player_id)
    }

    pub fn set(&mut self, player_id: i32, state: ServerPlayerState) {
        self.last.insert(player_id, state);
    }

    pub fn remove(&mut self, player_id: i32) {
        self.last.remove(&player_id);
    }

    pub fn clear(&mut self) {
        self.last.clear();
    }

    pub fn len(&self) -> usize {
        self.last.len()
    }

    pub fn is_empty(&self) -> bool {
        self.last.is_empty()
    }
}
