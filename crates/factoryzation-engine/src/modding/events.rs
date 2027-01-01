//! Шина событий модов: моды публикуют события, подписчики забирают свою
//! очередь через [`EventBus::drain_for`].
//!
//! Однопоточная модель игрового цикла: события кладутся в очередь каждого
//! мода, кроме автора; каждый мод читает только свою очередь в удобный ему
//! момент (обычно — на своём `tick`).

use std::collections::{HashMap, VecDeque};

use serde_json::Value;

use super::manifest::ModId;

/// Событие мода. `kind` — точка расширения (например `"world.loaded"`),
/// `payload` — произвольные данные (обычно JSON).
#[derive(Clone, Debug, PartialEq)]
pub struct ModEvent {
    pub source: ModId,
    pub kind: String,
    pub payload: Value,
    /// Тик игрового цикла, на котором событие было опубликовано.
    pub tick: i64,
}

impl ModEvent {
    pub fn new(source: ModId, kind: impl Into<String>, payload: Value, tick: i64) -> Self {
        Self {
            source,
            kind: kind.into(),
            payload,
            tick,
        }
    }
}

/// Очереди событий всех загруженных модов.
#[derive(Default)]
pub struct EventBus {
    queues: HashMap<ModId, VecDeque<ModEvent>>,
    /// Ограничение на очередь одного мода, чтобы забытый `drain` не рос
    /// бесконечно. Старые события отбрасываются.
    max_queued: usize,
}

impl EventBus {
    pub fn new() -> Self {
        Self {
            queues: HashMap::new(),
            max_queued: 1024,
        }
    }

    /// Регистрирует очередь мода (вызывается реестром при добавлении мода).
    pub fn subscribe(&mut self, mod_id: ModId) {
        self.queues.entry(mod_id).or_default();
    }

    /// Удаляет очередь мода (при выгрузке).
    pub fn unsubscribe(&mut self, mod_id: &ModId) {
        self.queues.remove(mod_id);
    }

    /// Публикует событие во все очереди, кроме очереди автора.
    pub fn emit(&mut self, event: ModEvent) {
        for (mod_id, queue) in &mut self.queues {
            if *mod_id == event.source {
                continue;
            }
            if queue.len() >= self.max_queued {
                queue.pop_front();
            }
            queue.push_back(event.clone());
        }
    }

    /// Забирает все накопленные события мода (очередь очищается).
    pub fn drain_for(&mut self, mod_id: &ModId) -> Vec<ModEvent> {
        self.queues
            .get_mut(mod_id)
            .map(|q| q.drain(..).collect())
            .unwrap_or_default()
    }

    /// Сколько событий ждёт мод.
    pub fn pending_for(&self, mod_id: &ModId) -> usize {
        self.queues.get(mod_id).map(VecDeque::len).unwrap_or(0)
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn emit_reaches_everyone_except_author() {
        let a = ModId::new("mod-a");
        let b = ModId::new("mod-b");
        let mut bus = EventBus::new();
        bus.subscribe(a.clone());
        bus.subscribe(b.clone());

        bus.emit(ModEvent::new(a.clone(), "ping", Value::Null, 1));

        assert!(bus.drain_for(&a).is_empty(), "автор не получает своё событие");
        let received = bus.drain_for(&b);
        assert_eq!(received.len(), 1);
        assert_eq!(received[0].kind, "ping");
        assert_eq!(received[0].source, a);
        // Очередь очищена после чтения.
        assert_eq!(bus.pending_for(&b), 0);
    }
}
