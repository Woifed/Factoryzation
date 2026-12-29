use std::collections::HashMap;
use std::sync::LazyLock;
use std::sync::Mutex;

use super::block::BlockId;
use super::vertex::Vertex;

/// Реестр запечённой bbmodel-геометрии для блоков со сложной формой.
/// Общий контракт: Common умеет ПОТРЕБЛЯТЬ геометрию в чанковом меше,
/// но не умеет грузить .bbmodel — клиент регистрирует варианты при старте
/// (до запуска mesh-потоков), сервер ничего не регистрирует (меш не строит).

/// Геометрия одного варианта ориентации в локальных координатах
/// ячейки блока (центр в нуле, грань контакта — по направлению крепления).
#[derive(Clone)]
pub struct BakedVariant {
    pub vertices: Vec<Vertex>,
    pub indices: Vec<u32>,
}

static VARIANTS: LazyLock<Mutex<HashMap<BlockId, Vec<BakedVariant>>>> =
    LazyLock::new(|| Mutex::new(HashMap::new()));

pub struct BlockModelGeometry;

impl BlockModelGeometry {
    pub fn register(id: BlockId, variants: Vec<BakedVariant>) {
        VARIANTS
            .lock()
            .unwrap()
            .insert(id, variants);
    }

    pub fn try_get(id: BlockId, variant: u16) -> Option<BakedVariant> {
        let map = VARIANTS.lock().unwrap();
        let arr = map.get(&id)?;
        if arr.is_empty() {
            return None;
        }
        Some(arr[(variant as usize) % arr.len()].clone())
    }
}