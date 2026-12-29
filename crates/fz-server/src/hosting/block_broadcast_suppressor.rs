use std::collections::HashSet;

/// Хост: координаты, где изменение мира — следствие клиентского запроса
/// и уже разослано явно через SendBlockChange. Нужно, чтобы
/// OnWorldBlockChanged не ретранслировал эти изменения повторно
/// (иначе feedback-loop и «моргание» мира у клиентов).
#[derive(Default)]
pub struct BlockBroadcastSuppressor {
    suppressed: HashSet<(i32, i32, i32)>,
}

impl BlockBroadcastSuppressor {
    pub fn new() -> Self {
        Self::default()
    }

    pub fn suppress(&mut self, x: i32, y: i32, z: i32) {
        self.suppressed.insert((x, y, z));
    }

    /// Снять и сообщить, был ли блок под подавлением.
    pub fn try_consume(&mut self, x: i32, y: i32, z: i32) -> bool {
        self.suppressed.remove(&(x, y, z))
    }

    pub fn len(&self) -> usize {
        self.suppressed.len()
    }

    pub fn is_empty(&self) -> bool {
        self.suppressed.is_empty()
    }
}
