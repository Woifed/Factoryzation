//! Игровой мир: воксельный мир, генераторы, стриминг, мешинг.

pub mod block_update_manager;
pub mod cave_generator;
pub mod client_chunk_disk_cache;
pub mod falling_tree_manager;
pub mod noise;
pub mod ore_generator;
pub mod tree_growth_manager;
pub mod voxel_world;
pub mod voxel_world_blocks;
pub mod voxel_world_client;
pub mod voxel_world_generation;
pub mod voxel_world_meshing;
pub mod voxel_world_streaming;
pub mod world_generator;

pub use voxel_world::{
    VoxelWorld, ChunkMeshData, MAX_CHUNK_Y, MAX_LOD_TRANSITIONS_PER_FRAME,
    MAX_REQUEUES_PER_FRAME, MESH_QUEUE_LIMIT, MIN_CHUNK_Y,
};
pub(crate) use voxel_world::{priority_score_for, PendingJob};
pub use client_chunk_disk_cache::ClientChunkDiskCache;
pub use falling_tree_manager::{FallingBlock, FallingTreeManager};
pub use world_generator::{WorldGenerator, WorldGeneratorSettings};

#[cfg(test)]
mod streaming_tests;
