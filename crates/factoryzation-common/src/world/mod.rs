pub mod atlas_config;
pub mod block;
pub mod block_connection;
pub mod block_model_geometry;
pub mod blocks;
pub mod chunk;
pub mod chunk_mesher;
pub mod classifier;
pub mod crystal_attachment;
pub mod crystal_hitbox;
pub mod hitbox;
pub mod lantern_hitbox;
pub mod mesh_builder;
pub mod mesh_strategy;
pub mod multiblock;
pub mod strategies;
pub mod vertex;

// Реэкспорты «плоского» API `factoryzation_common::world::*` (в C# — единый
// namespace Factoryzation.Common.World).
pub use crate::math::types::AABB;
pub use crate::math::Vector3Int;
pub use atlas_config::AtlasConfig;
pub use block::{BlockData, BlockId, BlockRegistry};
pub use block_model_geometry::{BakedVariant, BlockModelGeometry};
pub use chunk::Chunk;
pub use chunk_mesher::ChunkMesher;
pub use classifier::BlockClassifier;
pub use crystal_attachment::CrystalAttachment;
pub use mesh_builder::{MeshBuilder, StairDirection};
pub use multiblock::{
    MultiblockPart, VirtualPart, all_parts_replaceable, cell_variant, intersects_box,
    is_multiblock, normalize_anchor_variant, parts, placement_variant, resolve_virtual,
    toggle_variant,
};
pub use vertex::{ChunkMeshData, Vertex};

pub type GetWorldBlock<'a> = &'a dyn Fn(i32, i32, i32) -> BlockId;