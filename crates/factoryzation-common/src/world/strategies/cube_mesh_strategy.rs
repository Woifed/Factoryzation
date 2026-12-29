use crate::world::mesh_strategy::MeshStrategy;

/// Дефолтная стратегия меша для обычного полного (или суб-размерного) куба.
pub struct CubeMeshStrategy;

static CUBE_MESH_STRATEGY: CubeMeshStrategy = CubeMeshStrategy;

impl CubeMeshStrategy {
    pub fn instance() -> &'static Self {
        &CUBE_MESH_STRATEGY
    }
}

impl MeshStrategy for CubeMeshStrategy {}