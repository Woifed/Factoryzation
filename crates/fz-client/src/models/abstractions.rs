use std::collections::HashMap;

use glam::Mat4;

use super::bb_animation_player::BbAnimationPlayer;
use super::bb_model_data::BbModelData;
use super::bb_mesh_builder::{BbMeshBuilder, BbVertex};

/// Загрузчик bbmodel-файла (аналог `IModelLoader` из C#).
pub trait IModelLoader {
    fn load(&self, path: &str) -> BbModelData {
        self.load_with_root_group(path, -1)
    }

    /// `root_group_index == -1` — весь модель (дефолт в C#).
    fn load_with_root_group(&self, path: &str, root_group_index: i32) -> BbModelData;
}

/// Строитель меша из bbmodel-данных (аналог `IMeshBuilder`).
pub trait IMeshBuilder {
    fn build(&mut self, model: &BbModelData);
    fn vertices(&self) -> &[BbVertex];
    fn indices(&self) -> &[u32];
    fn vertex_count(&self) -> usize {
        self.vertices().len()
    }
    fn index_count(&self) -> usize {
        self.indices().len()
    }
}

/// Скелетный аниматор: накладывает анимацию на вершины меша
/// (аналог `ISkeletalAnimator`; C# принимает `IMeshBuilder`, но нужен
/// конкретный `BbMeshBuilder` — вниз по иерархии трейт-объект не кастуется).
pub trait ISkeletalAnimator {
    fn initialize(&mut self, mesh: &BbMeshBuilder, model: &BbModelData);
    fn apply_animation(&mut self, player: &BbAnimationPlayer) -> Vec<BbVertex>;
}

/// Воспроизведение анимации (аналог `IAnimationPlayer`).
pub trait IAnimationPlayer {
    fn is_playing(&self) -> bool;
    fn current_animation(&self) -> &str;
    fn play(&mut self, animation_name: &str);
    fn stop(&mut self);
    fn update(&mut self, delta_time: f32);
    /// Мировые трансформы костей после последнего `update`
    /// (`Dictionary<string, Matrix4x4>` в C#).
    fn animated_world_transforms(&self) -> &HashMap<String, Mat4>;
}
