use std::collections::HashMap;
use std::sync::Arc;

use super::abstractions::IModelLoader;
use super::bb_model_data::BbModelData;

/// Кэш загруженных bbmodel (аналог `ModelCache` из C#). Модели отдаются
/// `Arc` — несколько рендереров делят одни и те же данные без копий.
pub struct ModelCache {
    cache: HashMap<String, Arc<BbModelData>>,
    loader: Box<dyn IModelLoader>,
}

impl ModelCache {
    pub fn new(loader: Box<dyn IModelLoader>) -> Self {
        Self {
            cache: HashMap::new(),
            loader,
        }
    }

    fn key(path: &str, root_group_index: i32) -> String {
        format!("{path}:{root_group_index}")
    }

    pub fn get_or_load(&mut self, path: &str, root_group_index: i32) -> Arc<BbModelData> {
        let key = Self::key(path, root_group_index);
        if let Some(cached) = self.cache.get(&key) {
            return Arc::clone(cached);
        }

        let model = Arc::new(self.loader.load_with_root_group(path, root_group_index));
        self.cache.insert(key, Arc::clone(&model));
        model
    }

    pub fn preload(&mut self, path: &str, root_group_index: i32) {
        self.get_or_load(path, root_group_index);
    }

    pub fn try_get(&self, path: &str, root_group_index: i32) -> Option<Arc<BbModelData>> {
        self.cache.get(&Self::key(path, root_group_index)).map(Arc::clone)
    }

    pub fn invalidate(&mut self, path: &str, root_group_index: i32) {
        self.cache.remove(&Self::key(path, root_group_index));
    }

    pub fn clear(&mut self) {
        self.cache.clear();
    }
}
