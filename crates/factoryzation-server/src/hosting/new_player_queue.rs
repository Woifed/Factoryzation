use std::sync::Mutex;

/// Очередь только что подключившихся игроков. Наполняется из сетевого
/// потока (OnPeerConnected), разбирается на главном потоке хоста —
/// реальная отправка ServerConfig выполняется вне сетевого лока.
///
/// Потокобезопасна: `Mutex<Vec<i32>>` вместо `lock(object)` в C#.
#[derive(Default)]
pub struct NewPlayerQueue {
    items: Mutex<Vec<i32>>,
}

impl NewPlayerQueue {
    pub fn new() -> Self {
        Self::default()
    }

    pub fn enqueue(&self, player_id: i32) {
        self.items.lock().unwrap().push(player_id);
    }

    /// Снять все накопленные ID одним снимоком. `None`, если очередь пуста.
    pub fn try_drain(&self) -> Option<Vec<i32>> {
        let mut items = self.items.lock().unwrap();
        if items.is_empty() {
            return None;
        }
        Some(std::mem::take(&mut *items))
    }

    pub fn clear(&self) {
        self.items.lock().unwrap().clear();
    }

    pub fn len(&self) -> usize {
        self.items.lock().unwrap().len()
    }

    pub fn is_empty(&self) -> bool {
        self.items.lock().unwrap().is_empty()
    }
}
