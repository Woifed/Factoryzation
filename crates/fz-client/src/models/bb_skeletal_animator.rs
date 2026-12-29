use super::abstractions::ISkeletalAnimator;
use super::bb_animation_player::BbAnimationPlayer;
use super::bb_mesh_builder::{BbMeshBuilder, BbVertex};
use super::bb_model_data::BbModelData;

/// Скелетный аниматор: пересчитывает вершины меша под текущие
/// трансформы костей (аналог `BbSkeletalAnimator` из C#).
pub struct BbSkeletalAnimator {
    base_vertices: Vec<BbVertex>,
    element_vertex_ranges: Vec<usize>,
    /// `parent_bone_uuid` каждого элемента (копия из модели).
    element_parent_bones: Vec<Option<String>>,
}

impl Default for BbSkeletalAnimator {
    fn default() -> Self {
        Self::new()
    }
}

impl BbSkeletalAnimator {
    pub fn new() -> Self {
        Self {
            base_vertices: Vec::new(),
            element_vertex_ranges: Vec::new(),
            element_parent_bones: Vec::new(),
        }
    }
}

impl ISkeletalAnimator for BbSkeletalAnimator {
    fn initialize(&mut self, mesh: &BbMeshBuilder, model: &BbModelData) {
        self.base_vertices = mesh.base_vertices().to_vec();
        self.element_vertex_ranges = mesh.element_vertex_ranges().to_vec();
        self.element_parent_bones = model
            .elements
            .iter()
            .map(|e| e.parent_bone_uuid.clone())
            .collect();
    }

    fn apply_animation(&mut self, player: &BbAnimationPlayer) -> Vec<BbVertex> {
        if self.base_vertices.is_empty() {
            return Vec::new();
        }

        let mut result = self.base_vertices.clone();

        for (e, parent_uuid) in self.element_parent_bones.iter().enumerate() {
            let start_vertex = *self.element_vertex_ranges.get(e).unwrap_or(&0);
            let end_vertex = self
                .element_vertex_ranges
                .get(e + 1)
                .map(|&v| v)
                .unwrap_or(result.len());

            let Some(parent_uuid) = parent_uuid.as_deref() else {
                continue;
            };
            let Some(&bone_world) = player.animated_world_transforms.get(parent_uuid) else {
                continue;
            };

            for i in start_vertex..end_vertex.min(result.len()) {
                let v = &mut result[i];
                v.position = bone_world.transform_point3(v.position);
                v.normal = bone_world
                    .transform_vector3(v.normal)
                    .normalize_or_zero();
            }
        }

        result
    }
}
