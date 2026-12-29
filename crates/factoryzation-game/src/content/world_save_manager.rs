use std::collections::HashMap;
use std::io::{Read, Write};
use std::path::{Path, PathBuf};

use glam::Vec3;
use serde::{Deserialize, Serialize};

use factoryzation_common::items::{Inventory, ItemId};
use factoryzation_common::math::Vector3Int;
use factoryzation_common::world::{BlockId, Chunk};
use factoryzation_common::GameMode;

use crate::world::{VoxelWorld, WorldGeneratorSettings};

const REGION_SIZE: i32 = 4;

fn saves_root() -> PathBuf {
    std::env::current_exe()
        .ok()
        .and_then(|p| p.parent().map(|d| d.join("saves")))
        .unwrap_or_else(|| PathBuf::from("saves"))
}

/// Шапка сохранения мира (`world.json`).
#[derive(Clone, Debug, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase")]
pub struct SaveHeader {
    pub seed: i32,
    #[serde(default = "def_gen_frequency")]
    pub gen_frequency: f64,
    #[serde(default = "def_gen_height")]
    pub gen_height: f64,
    #[serde(default = "def_gen_sea_level")]
    pub gen_sea_level: i32,
    #[serde(default = "def_gen_octaves")]
    pub gen_octaves: i32,
    #[serde(default = "def_gen_persistence")]
    pub gen_persistence: f64,
    #[serde(default = "def_gen_lacunarity")]
    pub gen_lacunarity: f64,
    #[serde(default = "def_gen_cave_scale")]
    pub gen_cave_scale: f64,
    #[serde(default)]
    pub day_time: f32,
    #[serde(default)]
    pub player_x: f32,
    #[serde(default)]
    pub player_y: f32,
    #[serde(default)]
    pub player_z: f32,
    #[serde(default)]
    pub yaw: f32,
    #[serde(default)]
    pub pitch: f32,
    #[serde(default)]
    pub health: f32,
    #[serde(default)]
    pub max_health: f32,
    #[serde(default = "def_game_mode")]
    pub game_mode: String,
    #[serde(default)]
    pub is_flying: bool,
    #[serde(default)]
    pub selected_slot: i32,
    #[serde(default)]
    pub hotbar_blocks: Vec<BlockId>,
    #[serde(default)]
    pub hotbar_counts: Vec<i32>,
    #[serde(default)]
    pub hotbar_items: Vec<ItemId>,
    #[serde(default)]
    pub grid_blocks: Vec<BlockId>,
    #[serde(default)]
    pub grid_counts: Vec<i32>,
    #[serde(default)]
    pub grid_items: Vec<ItemId>,
}

fn def_gen_frequency() -> f64 {
    0.005
}
fn def_gen_height() -> f64 {
    64.0
}
fn def_gen_sea_level() -> i32 {
    32
}
fn def_gen_octaves() -> i32 {
    6
}
fn def_gen_persistence() -> f64 {
    0.5
}
fn def_gen_lacunarity() -> f64 {
    2.0
}
fn def_gen_cave_scale() -> f64 {
    1.0
}
fn def_game_mode() -> String {
    "Survival".to_string()
}

/// Однородный снапшот чанка: либо `single` (весь чанк одним значением),
/// либо полный массив вокселей.
struct ChunkSnapshot {
    coord: Vector3Int,
    data: Option<Vec<u32>>,
    single: u32,
}

pub struct WorldSaveManager;

impl WorldSaveManager {
    pub fn get_save_path(world_name: &str) -> PathBuf {
        saves_root().join(sanitize_file_name(world_name))
    }

    pub fn save_exists(world_name: &str) -> bool {
        Self::get_save_path(world_name).is_dir()
    }

    pub fn get_save_names() -> Vec<String> {
        let root = saves_root();
        let mut names = Vec::new();
        if let Ok(entries) = std::fs::read_dir(&root) {
            for entry in entries.flatten() {
                if entry.path().is_dir() {
                    if let Some(name) = entry.file_name().to_str() {
                        names.push(name.to_string());
                    }
                }
            }
        }
        names
    }

    #[allow(clippy::too_many_arguments)]
    pub fn save_world(
        world_name: &str,
        world: &VoxelWorld,
        gen_settings: &WorldGeneratorSettings,
        player_position: Vec3,
        yaw: f32,
        pitch: f32,
        health: f32,
        max_health: f32,
        inventory: &Inventory,
        day_time: f32,
        game_mode: GameMode,
        selected_slot: i32,
        is_flying: bool,
    ) {
        let save_dir = Self::get_save_path(world_name);
        let _ = std::fs::create_dir_all(&save_dir);

        let header = SaveHeader {
            seed: gen_settings.seed,
            gen_frequency: gen_settings.terrain_frequency,
            gen_height: gen_settings.terrain_height,
            gen_sea_level: gen_settings.sea_level,
            gen_octaves: gen_settings.octaves,
            gen_persistence: gen_settings.persistence,
            gen_lacunarity: gen_settings.lacunarity,
            gen_cave_scale: gen_settings.cave_scale,
            day_time,
            player_x: player_position.x,
            player_y: player_position.y,
            player_z: player_position.z,
            yaw,
            pitch,
            health,
            max_health,
            game_mode: format!("{game_mode:?}"),
            is_flying,
            selected_slot,
            hotbar_blocks: inventory.get_hotbar_blocks(),
            hotbar_counts: inventory.get_hotbar_counts(),
            hotbar_items: inventory.get_hotbar_items(),
            grid_blocks: inventory.get_grid_blocks(),
            grid_counts: inventory.get_grid_counts(),
            grid_items: inventory.get_grid_items(),
        };
        let json = serde_json::to_string_pretty(&header).unwrap_or_default();
        let _ = std::fs::write(save_dir.join("world.json"), json);

        let mut snapshot: Vec<ChunkSnapshot> = Vec::new();
        for chunk in world.get_lod_zero_chunks() {
            if let Some(single) = chunk.try_get_single_value() {
                snapshot.push(ChunkSnapshot {
                    coord: chunk.chunk_coord,
                    data: None,
                    single,
                });
            } else {
                snapshot.push(ChunkSnapshot {
                    coord: chunk.chunk_coord,
                    data: Some(chunk.get_voxel_data().to_vec()),
                    single: 0,
                });
            }
        }

        // Группировка по регионам (rx, ry, rz).
        let mut regions: HashMap<(i32, i32, i32), Vec<ChunkSnapshot>> = HashMap::new();
        for entry in snapshot {
            let key = (
                entry.coord.x.div_euclid(REGION_SIZE),
                entry.coord.y.div_euclid(REGION_SIZE),
                entry.coord.z.div_euclid(REGION_SIZE),
            );
            regions.entry(key).or_default().push(entry);
        }

        let chunks_dir = save_dir.join("regions");
        let _ = std::fs::create_dir_all(&chunks_dir);

        // Параллельная запись регионов (GZip-сжатие — самая дорогая часть).
        std::thread::scope(|scope| {
            let mut handles = Vec::new();
            for ((rx, ry, rz), region_chunks) in regions {
                let chunks_dir = chunks_dir.clone();
                handles.push(scope.spawn(move || {
                    let mut raw: Vec<u8> = Vec::new();
                    raw.extend_from_slice(&(region_chunks.len() as i32).to_le_bytes());
                    for entry in &region_chunks {
                        raw.extend_from_slice(&entry.coord.x.to_le_bytes());
                        raw.extend_from_slice(&entry.coord.y.to_le_bytes());
                        raw.extend_from_slice(&entry.coord.z.to_le_bytes());
                        match &entry.data {
                            // Однородный чанк: компактная форма — length == 1
                            // + одно значение.
                            None => {
                                raw.extend_from_slice(&1i32.to_le_bytes());
                                raw.extend_from_slice(&entry.single.to_le_bytes());
                            }
                            Some(data) => {
                                raw.extend_from_slice(&(data.len() as i32).to_le_bytes());
                                for v in data {
                                    raw.extend_from_slice(&v.to_le_bytes());
                                }
                            }
                        }
                    }

                    let mut encoder = flate2::write::GzEncoder::new(
                        Vec::new(),
                        flate2::Compression::best(),
                    );
                    let _ = encoder.write_all(&raw);
                    if let Ok(compressed) = encoder.finish() {
                        let region_path =
                            chunks_dir.join(format!("region_{rx}_{ry}_{rz}.dat"));
                        let _ = std::fs::write(region_path, compressed);
                    }
                }));
            }
            for h in handles {
                let _ = h.join();
            }
        });
    }

    /// Загрузка мира: шапка + изменённые чанки. `false` — сохранения нет.
    pub fn load_world(
        world_name: &str,
    ) -> Option<(SaveHeader, Vec<(Vector3Int, Vec<u32>)>)> {
        let save_dir = Self::get_save_path(world_name);
        if !save_dir.is_dir() {
            return None;
        }

        let header_path = save_dir.join("world.json");
        let json = std::fs::read_to_string(&header_path).ok()?;
        let header: SaveHeader = serde_json::from_str(&json).ok()?;

        let regions_dir = save_dir.join("regions");
        if !regions_dir.is_dir() {
            return Some((header, Vec::new()));
        }

        let modified_chunks = Self::load_from_regions(&regions_dir);
        Some((header, modified_chunks))
    }

    fn load_from_regions(regions_dir: &Path) -> Vec<(Vector3Int, Vec<u32>)> {
        let mut files: Vec<PathBuf> = Vec::new();
        if let Ok(entries) = std::fs::read_dir(regions_dir) {
            for entry in entries.flatten() {
                let path = entry.path();
                if path.file_name().and_then(|n| n.to_str()).map_or(false, |n| {
                    n.starts_with("region_") && n.ends_with(".dat")
                }) {
                    files.push(path);
                }
            }
        }

        let results = std::thread::scope(|scope| {
            let mut handles = Vec::new();
            for file in files {
                handles.push(scope.spawn(move || {
                    let mut out = Vec::new();
                    let compressed = match std::fs::read(&file) {
                        Ok(b) => b,
                        Err(e) => {
                            eprintln!("[Save] Failed to read region file {file:?}: {e}");
                            return out;
                        }
                    };
                    let mut decoder = flate2::read::GzDecoder::new(&compressed[..]);
                    let mut raw = Vec::new();
                    if let Err(e) = decoder.read_to_end(&mut raw) {
                        eprintln!("[Save] Failed to decompress {file:?}: {e}");
                        return out;
                    }

                    let mut pos = 0usize;
                    let mut read_i32 = |pos: &mut usize| -> Option<i32> {
                        if *pos + 4 > raw.len() {
                            return None;
                        }
                        let v = i32::from_le_bytes(raw[*pos..*pos + 4].try_into().ok()?);
                        *pos += 4;
                        Some(v)
                    };
                    let mut read_u32 = |pos: &mut usize| -> Option<u32> {
                        if *pos + 4 > raw.len() {
                            return None;
                        }
                        let v = u32::from_le_bytes(raw[*pos..*pos + 4].try_into().ok()?);
                        *pos += 4;
                        Some(v)
                    };

                    let Some(count) = read_i32(&mut pos) else {
                        return out;
                    };
                    for _ in 0..count {
                        let (Some(cx), Some(cy), Some(cz), Some(length)) =
                            (read_i32(&mut pos), read_i32(&mut pos), read_i32(&mut pos), read_i32(&mut pos))
                        else {
                            eprintln!("[Save] Truncated region file {file:?}");
                            return out;
                        };

                        if length == 1 {
                            // Компактный формат однородного чанка.
                            let Some(single) = read_u32(&mut pos) else {
                                return out;
                            };
                            out.push((Vector3Int::new(cx, cy, cz), vec![single; Chunk::VOLUME as usize]));
                            continue;
                        }

                        if length != Chunk::VOLUME {
                            eprintln!(
                                "[Save] Unexpected voxel data length {length} (expected 1 or {})",
                                Chunk::VOLUME
                            );
                            return out;
                        }

                        let bytes_needed = length as usize * 4;
                        if pos + bytes_needed > raw.len() {
                            eprintln!("[Save] Truncated voxel data in {file:?}");
                            return out;
                        }
                        let full: Vec<u32> = raw[pos..pos + bytes_needed]
                            .chunks_exact(4)
                            .map(|c| u32::from_le_bytes([c[0], c[1], c[2], c[3]]))
                            .collect();
                        pos += bytes_needed;
                        out.push((Vector3Int::new(cx, cy, cz), full));
                    }
                    out
                }));
            }

            let mut merged = Vec::new();
            for h in handles {
                if let Ok(mut part) = h.join() {
                    merged.append(&mut part);
                }
            }
            merged
        });
        results
    }

    pub fn delete_world(world_name: &str) {
        let save_dir = Self::get_save_path(world_name);
        if save_dir.is_dir() {
            let _ = std::fs::remove_dir_all(save_dir);
        }
    }
}

/// Замена `Path.GetInvalidFileNameChars()`.
fn sanitize_file_name(name: &str) -> String {
    name.chars()
        .map(|c| if "<>:\"/\\|?*".contains(c) || (c as u32) < 32 { '_' } else { c })
        .collect()
}
