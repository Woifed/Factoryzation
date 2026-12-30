use std::cell::RefCell;
use std::collections::HashMap;
use std::collections::HashSet;

use glam::Vec2;
use glam::Vec3;
use glam::Vec4;

use super::atlas_config;
use super::block::{self, BlockId};
use super::chunk::{Chunk, SIZE};
use super::classifier;
use super::mesh_builder;
use super::mesh_strategy::{LOG_TOP_TEX_INDEX, MeshContext};
use super::strategies::cube_mesh_strategy::CubeMeshStrategy;
use super::vertex::{ChunkMeshData, Vertex};
use super::GetWorldBlock;

thread_local! {
    static VERT_BUF: RefCell<Vec<Vertex>> = RefCell::new(Vec::with_capacity(4096));
    static IDX_BUF: RefCell<Vec<u32>> = RefCell::new(Vec::with_capacity(8192));
}

pub const FACE_NORMALS: [Vec3; 6] = [
    Vec3::new(1.0, 0.0, 0.0),
    Vec3::new(-1.0, 0.0, 0.0),
    Vec3::new(0.0, 1.0, 0.0),
    Vec3::new(0.0, -1.0, 0.0),
    Vec3::new(0.0, 0.0, 1.0),
    Vec3::new(0.0, 0.0, -1.0),
];

pub const FACE_VERTICES: [[Vec3; 4]; 6] = [
    [
        Vec3::new(1.0, 0.0, 0.0),
        Vec3::new(1.0, 1.0, 0.0),
        Vec3::new(1.0, 1.0, 1.0),
        Vec3::new(1.0, 0.0, 1.0),
    ],
    [
        Vec3::new(0.0, 0.0, 1.0),
        Vec3::new(0.0, 1.0, 1.0),
        Vec3::new(0.0, 1.0, 0.0),
        Vec3::new(0.0, 0.0, 0.0),
    ],
    [
        Vec3::new(0.0, 1.0, 0.0),
        Vec3::new(0.0, 1.0, 1.0),
        Vec3::new(1.0, 1.0, 1.0),
        Vec3::new(1.0, 1.0, 0.0),
    ],
    [
        Vec3::new(0.0, 0.0, 1.0),
        Vec3::new(0.0, 0.0, 0.0),
        Vec3::new(1.0, 0.0, 0.0),
        Vec3::new(1.0, 0.0, 1.0),
    ],
    [
        Vec3::new(1.0, 0.0, 1.0),
        Vec3::new(1.0, 1.0, 1.0),
        Vec3::new(0.0, 1.0, 1.0),
        Vec3::new(0.0, 0.0, 1.0),
    ],
    [
        Vec3::new(0.0, 0.0, 0.0),
        Vec3::new(0.0, 1.0, 0.0),
        Vec3::new(1.0, 1.0, 0.0),
        Vec3::new(1.0, 0.0, 0.0),
    ],
];

pub const NEIGHBOR_OFFSETS: [(i32, i32, i32); 6] = [
    (1, 0, 0),
    (-1, 0, 0),
    (0, 1, 0),
    (0, -1, 0),
    (0, 0, 1),
    (0, 0, -1),
];

pub const FACE_UV_AXIS: [(i32, i32, i32, i32); 6] = [
    (2, -1, 1, -1),
    (2, 1, 1, -1),
    (0, -1, 2, -1),
    (0, -1, 2, 1),
    (0, 1, 1, -1),
    (0, -1, 1, -1),
];

pub const FACE_UVS: [[(f32, f32); 4]; 6] = [
    [(1.0, 1.0), (1.0, 0.0), (0.0, 0.0), (0.0, 1.0)],
    [(1.0, 1.0), (1.0, 0.0), (0.0, 0.0), (0.0, 1.0)],
    [(1.0, 1.0), (1.0, 0.0), (0.0, 0.0), (0.0, 1.0)],
    [(1.0, 1.0), (1.0, 0.0), (0.0, 0.0), (0.0, 1.0)],
    [(1.0, 1.0), (1.0, 0.0), (0.0, 0.0), (0.0, 1.0)],
    [(1.0, 1.0), (1.0, 0.0), (0.0, 0.0), (0.0, 1.0)],
];

pub const AO_OFFSETS: [[[(i32, i32, i32); 3]; 4]; 6] = [
    [
        [(1, -1, 0), (1, 0, -1), (1, -1, -1)],
        [(1, 1, 0), (1, 0, -1), (1, 1, -1)],
        [(1, 1, 0), (1, 0, 1), (1, 1, 1)],
        [(1, -1, 0), (1, 0, 1), (1, -1, 1)],
    ],
    [
        [(-1, -1, 0), (-1, 0, 1), (-1, -1, 1)],
        [(-1, 1, 0), (-1, 0, 1), (-1, 1, 1)],
        [(-1, 1, 0), (-1, 0, -1), (-1, 1, -1)],
        [(-1, -1, 0), (-1, 0, -1), (-1, -1, -1)],
    ],
    [
        [(-1, 1, 0), (0, 1, -1), (-1, 1, -1)],
        [(-1, 1, 0), (0, 1, 1), (-1, 1, 1)],
        [(1, 1, 0), (0, 1, 1), (1, 1, 1)],
        [(1, 1, 0), (0, 1, -1), (1, 1, -1)],
    ],
    [
        [(-1, -1, 0), (0, -1, 1), (-1, -1, 1)],
        [(-1, -1, 0), (0, -1, -1), (-1, -1, -1)],
        [(1, -1, 0), (0, -1, -1), (1, -1, -1)],
        [(1, -1, 0), (0, -1, 1), (1, -1, 1)],
    ],
    [
        [(1, 0, 1), (0, -1, 1), (1, -1, 1)],
        [(1, 0, 1), (0, 1, 1), (1, 1, 1)],
        [(-1, 0, 1), (0, 1, 1), (-1, 1, 1)],
        [(-1, 0, 1), (0, -1, 1), (-1, -1, 1)],
    ],
    [
        [(-1, 0, -1), (0, -1, -1), (-1, -1, -1)],
        [(-1, 0, -1), (0, 1, -1), (-1, 1, -1)],
        [(1, 0, -1), (0, 1, -1), (1, 1, -1)],
        [(1, 0, -1), (0, -1, -1), (1, -1, -1)],
    ],
];

pub fn axis_offset(axis: i32, sign: i32) -> (i32, i32, i32) {
    match axis {
        0 => (sign, 0, 0),
        1 => (0, sign, 0),
        _ => (0, 0, sign),
    }
}

pub fn hash_cell(x: i32, y: i32, z: i32) -> u32 {
    let mut h = (x.wrapping_mul(73856093) ^ y.wrapping_mul(19349663) ^ z.wrapping_mul(83492791)) as u32;
    h ^= h >> 13;
    h = h.wrapping_mul(0x5bd1e995);
    h ^= h >> 15;
    h
}

pub fn smoothstep(t: f32) -> f32 {
    t * t * (3.0 - 2.0 * t)
}

pub fn snap_to_pixel(size: f32) -> f32 {
    (size * 16.0).round() / 16.0
}

pub fn value_noise_3d(fx: f32, fy: f32, fz: f32, channel: u32) -> f32 {
    let x0 = fx.floor() as i32;
    let y0 = fy.floor() as i32;
    let z0 = fz.floor() as i32;

    let tx = smoothstep(fx - x0 as f32);
    let ty = smoothstep(fy - y0 as f32);
    let tz = smoothstep(fz - z0 as f32);

    let h000 = ((hash_cell(x0, y0, z0) >> channel) & 0xFF) as f32 / 127.5 - 1.0;
    let h100 = ((hash_cell(x0 + 1, y0, z0) >> channel) & 0xFF) as f32 / 127.5 - 1.0;
    let h010 = ((hash_cell(x0, y0 + 1, z0) >> channel) & 0xFF) as f32 / 127.5 - 1.0;
    let h110 = ((hash_cell(x0 + 1, y0 + 1, z0) >> channel) & 0xFF) as f32 / 127.5 - 1.0;
    let h001 = ((hash_cell(x0, y0, z0 + 1) >> channel) & 0xFF) as f32 / 127.5 - 1.0;
    let h101 = ((hash_cell(x0 + 1, y0, z0 + 1) >> channel) & 0xFF) as f32 / 127.5 - 1.0;
    let h011 = ((hash_cell(x0, y0 + 1, z0 + 1) >> channel) & 0xFF) as f32 / 127.5 - 1.0;
    let h111 = ((hash_cell(x0 + 1, y0 + 1, z0 + 1) >> channel) & 0xFF) as f32 / 127.5 - 1.0;

    let x00 = h000 + (h100 - h000) * tx;
    let x10 = h010 + (h110 - h010) * tx;
    let x01 = h001 + (h101 - h001) * tx;
    let x11 = h011 + (h111 - h011) * tx;

    let y0n = x00 + (x10 - x00) * ty;
    let y1n = x01 + (x11 - x01) * ty;

    y0n + (y1n - y0n) * tz
}

pub fn get_branch_offset(wx: i32, wy: i32, wz: i32, block_size: f32) -> (f32, f32) {
    let noise_scale = 0.35;
    let fx = wx as f32 * noise_scale;
    let fy = wy as f32 * noise_scale;
    let fz = wz as f32 * noise_scale;

    let max_shift = (1.0 - block_size) * 0.45;
    let offset_x = value_noise_3d(fx, fy, fz, 0) * max_shift;
    let offset_z = value_noise_3d(fx, fy, fz, 8) * max_shift;
    (offset_x, offset_z)
}

pub fn get_rock_offset(wx: i32, wy: i32, wz: i32, block_size: f32) -> (f32, f32, f32, f32, f32) {
    let noise_scale = 1.8;
    let fx = wx as f32 * noise_scale;
    let fy = wy as f32 * noise_scale;
    let fz = wz as f32 * noise_scale;

    let max_shift = (1.0 - block_size) * 0.45;
    let mut raw_x = value_noise_3d(fx, fy, fz, 3);
    let mut raw_z = value_noise_3d(fx, fy, fz, 11);

    let steps = 4.0;
    raw_x = (raw_x * steps).floor() / steps;
    raw_z = (raw_z * steps).floor() / steps;

    let offset_x = raw_x * max_shift;
    let offset_z = raw_z * max_shift;

    let mut raw_t = value_noise_3d(fx, fy, fz, 5);
    let aspect_steps = 5.0;
    raw_t = ((raw_t * aspect_steps).floor() + 0.5) / aspect_steps;
    let aspect = 1.0 + 0.4 * raw_t;
    let size_x = snap_to_pixel(block_size * aspect);
    let size_z = snap_to_pixel(block_size * block_size / size_x);

    let mut raw_y = value_noise_3d(fx, fy, fz, 9);
    let y_steps = 5.0;
    raw_y = (raw_y * y_steps).floor() / y_steps;
    let min_side = size_x.min(size_z);
    let mut size_y = snap_to_pixel(block_size * (0.6 + 0.4 * raw_y));
    if size_y > min_side {
        size_y = min_side;
    }
    (offset_x, offset_z, size_x, size_y, size_z)
}

fn is_block_solid(get_world_block: GetWorldBlock, wx: i32, wy: i32, wz: i32) -> bool {
    let id = get_world_block(wx, wy, wz);
    id != BlockId::Air && block::is_solid(id)
}

pub fn compute_vertex_ao(
    get_world_block: GetWorldBlock,
    wx: i32,
    wy: i32,
    wz: i32,
    face: i32,
    vertex: i32,
) -> f32 {
    let (dx1, dy1, dz1) = AO_OFFSETS[face as usize][vertex as usize][0];
    let (dx2, dy2, dz2) = AO_OFFSETS[face as usize][vertex as usize][1];
    let (dx3, dy3, dz3) = AO_OFFSETS[face as usize][vertex as usize][2];

    let side1 = is_block_solid(get_world_block, wx + dx1, wy + dy1, wz + dz1);
    let side2 = is_block_solid(get_world_block, wx + dx2, wy + dy2, wz + dz2);
    let corner = is_block_solid(get_world_block, wx + dx3, wy + dy3, wz + dz3);

    if side1 && side2 {
        return 0.6;
    }

    let occluder_count = (side1 as i32) + (side2 as i32) + (corner as i32);
    match occluder_count {
        0 => 1.0,
        1 => 0.85,
        2 => 0.7,
        _ => 0.6,
    }
}

pub fn compute_fluid_depth(get_world_block: GetWorldBlock, wx: i32, wy: i32, wz: i32) -> f32 {
    let mut depth = 0;
    for y in wy..(wy + 8) {
        if classifier::is_fluid(get_world_block(wx, y, wz)) {
            depth += 1;
        } else {
            break;
        }
    }
    let t = depth as f32 / 8.0;
    if t < 0.0 {
        0.0
    } else if t > 1.0 {
        1.0
    } else {
        t
    }
}

pub fn compute_fluid_top_face_edge_uv(
    get_world_block: GetWorldBlock,
    wx: i32,
    wy: i32,
    wz: i32,
    vertex: i32,
) -> (f32, f32) {
    let has = |dx: i32, dz: i32| is_block_solid(get_world_block, wx + dx, wy, wz + dz);

    match vertex {
        0 => (
            (if has(-1, 0) { 1.0_f32 } else { 0.0_f32 }).max(if has(-1, -1) { 0.5_f32 } else { 0.0_f32 }),
            (if has(0, -1) { 1.0_f32 } else { 0.0_f32 }).max(if has(-1, -1) { 0.5_f32 } else { 0.0_f32 }),
        ),
        1 => (
            (if has(-1, 0) { 1.0_f32 } else { 0.0_f32 }).max(if has(-1, 1) { 0.5_f32 } else { 0.0_f32 }),
            (if has(0, 1) { 1.0_f32 } else { 0.0_f32 }).max(if has(-1, 1) { 0.5_f32 } else { 0.0_f32 }),
        ),
        2 => (
            (if has(1, 0) { 1.0_f32 } else { 0.0_f32 }).max(if has(1, 1) { 0.5_f32 } else { 0.0_f32 }),
            (if has(0, 1) { 1.0_f32 } else { 0.0_f32 }).max(if has(1, 1) { 0.5_f32 } else { 0.0_f32 }),
        ),
        3 => (
            (if has(1, 0) { 1.0_f32 } else { 0.0_f32 }).max(if has(1, -1) { 0.5_f32 } else { 0.0_f32 }),
            (if has(0, -1) { 1.0_f32 } else { 0.0_f32 }).max(if has(1, -1) { 0.5_f32 } else { 0.0_f32 }),
        ),
        _ => (0.0, 0.0),
    }
}

pub fn generate_mesh(
    chunk: &Chunk,
    get_world_block: GetWorldBlock,
    exposed_log_tops: &HashSet<(i32, i32, i32)>,
    lod_level: i32,
) -> ChunkMeshData {    VERT_BUF.with(|vert_cell| {
        IDX_BUF.with(|idx_cell| {
            let mut verts = vert_cell.borrow_mut();
            let mut inds = idx_cell.borrow_mut();
            verts.clear();
            inds.clear();

            let origin_x = chunk.world_origin.x as i32;
            let origin_y = chunk.world_origin.y as i32;
            let origin_z = chunk.world_origin.z as i32;

            if lod_level > 0 {
                let mut step = 1 << lod_level;
                let cells = SIZE / step;
                if cells * step != SIZE {
                    step = 1;
                }

                let cell_count = (cells * cells * cells) as usize;
                let mut dominant = vec![0u32; cell_count];
                let mut any_air = vec![false; cell_count];

                let columns = atlas_config::columns();
                let rows = atlas_config::rows();

                let mut cell_index = 0;
                for cz in 0..cells {
                    for cy in 0..cells {
                        for cx in 0..cells {
                            let mut solid_counts: HashMap<BlockId, i32> = HashMap::new();
                            let mut fluid_counts: HashMap<BlockId, i32> = HashMap::new();
                            let mut air_found = false;
                            let mut tree_count = 0;
                            for lz in 0..step {
                                for ly in 0..step {
                                    for lx in 0..step {
                                        let b = chunk.get_voxel(
                                            cx * step + lx,
                                            cy * step + ly,
                                            cz * step + lz,
                                        );
                                        if b == BlockId::Air {
                                            air_found = true;
                                            continue;
                                        }
                                        if classifier::is_fluid(b) {
                                            air_found = true;
                                            *fluid_counts.entry(b).or_insert(0) += 1;
                                            continue;
                                        }
                                        *solid_counts.entry(b).or_insert(0) += 1;
                                        if classifier::is_tree_wood(b) || b == BlockId::Leaves {
                                            tree_count += 1;
                                        }
                                    }
                                }
                            }

                            let mut best = BlockId::Air;
                            let mut best_count = 0;

                            if tree_count > 0 {
                                for (key, value) in &solid_counts {
                                    if classifier::is_tree_wood(*key) || *key == BlockId::Leaves {
                                        if *value > best_count {
                                            best_count = *value;
                                            best = *key;
                                        }
                                    }
                                }
                            }

                            if best == BlockId::Air {
                                for (key, value) in &solid_counts {
                                    if *value > best_count {
                                        best_count = *value;
                                        best = *key;
                                    }
                                }
                            }

                            if best == BlockId::Air {
                                for (key, value) in &fluid_counts {
                                    if *value > best_count {
                                        best_count = *value;
                                        best = *key;
                                    }
                                }
                            }

                            dominant[cell_index] = best as u32;
                            any_air[cell_index] = air_found;
                            cell_index += 1;
                        }
                    }
                }

                let cell_world = step as f32;
                for cz in 0..cells {
                    for cy in 0..cells {
                        for cx in 0..cells {
                            let idx = cx + cy * cells + cz * cells * cells;
                            let block: BlockId =
                                BlockId::from_u16(dominant[idx as usize] as u16)
                                    .unwrap_or(BlockId::Air);
                            if block == BlockId::Air {
                                continue;
                            }

                            let color = Vec3::ONE;
                            let cell_origin = Vec3::new(
                                (origin_x + cx * step) as f32,
                                (origin_y + cy * step) as f32,
                                (origin_z + cz * step) as f32,
                            );

                            for face in 0..6 {
                                let (nx, ny, nz) = NEIGHBOR_OFFSETS[face];
                                let lx = cx + nx;
                                let ly = cy + ny;
                                let lz = cz + nz;

                                let neighbor: BlockId;
                                let neighbor_has_air: bool;
                                if lx < 0
                                    || ly < 0
                                    || lz < 0
                                    || lx >= cells
                                    || ly >= cells
                                    || lz >= cells
                                {
                                    neighbor = get_world_block(
                                        origin_x + lx * step + step / 2,
                                        origin_y + ly * step + step / 2,
                                        origin_z + lz * step + step / 2,
                                    );
                                    neighbor_has_air = neighbor == BlockId::Air;
                                } else {
                                    let n_idx = lx + ly * cells + lz * cells * cells;
                                    neighbor = BlockId::from_u16(dominant[n_idx as usize] as u16)
                                        .unwrap_or(BlockId::Air);
                                    neighbor_has_air = any_air[n_idx as usize];
                                }

                                if neighbor != BlockId::Air && !neighbor_has_air {
                                    continue;
                                }
                                if classifier::is_fluid(block)
                                    && classifier::is_fluid(neighbor)
                                    && !neighbor_has_air
                                {
                                    continue;
                                }

                                let base_index = verts.len() as u32;
                                let face_verts = FACE_VERTICES[face];
                                let normal = FACE_NORMALS[face];

                                let mut tex_idx = block::get_texture_index(block, face as i32);
                                if face == 2
                                    && exposed_log_tops.contains(&(
                                        origin_x + cx * step,
                                        origin_y + cy * step,
                                        origin_z + cz * step,
                                    )) {
                                    tex_idx = LOG_TOP_TEX_INDEX;
                                }
                                let tex_col = tex_idx % columns;
                                let tex_row = tex_idx / columns;
                                let u_min = tex_col as f32 / columns as f32;
                                let u_max = (tex_col + 1) as f32 / columns as f32;
                                let v_min = tex_row as f32 / rows as f32;
                                let v_max = (tex_row + 1) as f32 / rows as f32;
                                let face_uv = FACE_UVS[face];

                                for v in 0..4 {
                                    let uv_u = u_min + face_uv[v].0 * (u_max - u_min);
                                    let uv_v = v_min + face_uv[v].1 * (v_max - v_min);

                                    let scaled_vert = face_verts[v] * cell_world;

                                    verts.push(Vertex::new(
                                        cell_origin + scaled_vert,
                                        normal,
                                        color,
                                        1.0,
                                        Vec2::new(uv_u, uv_v),
                                    ));
                                }

                                inds.push(base_index);
                                inds.push(base_index + 1);
                                inds.push(base_index + 3);
                                inds.push(base_index + 1);
                                inds.push(base_index + 2);
                                inds.push(base_index + 3);
                            }
                        }
                    }
                }
            } else {
                for z in 0..SIZE {
                    for y in 0..SIZE {
                        for x in 0..SIZE {
                            let block = chunk.get_voxel(x, y, z);
                            if block == BlockId::Air {
                                continue;
                            }

                            let strategy = block::get_mesh_strategy(block)
                                .unwrap_or(CubeMeshStrategy::instance());

                            let world_pos = Vec3::new(
                                (origin_x + x) as f32,
                                (origin_y + y) as f32,
                                (origin_z + z) as f32,
                            );
                            let color = block::get_color(block);
                            let variant = chunk.get_variant(x, y, z);

                            let mut tex_source = block;
                            if classifier::is_cover_target(block) {
                                let mat = chunk.get_material(x, y, z);
                                if mat != BlockId::Air {
                                    tex_source = mat;
                                }
                            }

                            let mut uv_rects = [Vec4::ZERO; 6];
                            for f in 0..6 {
                                uv_rects[f] = mesh_builder::get_uv_rect(
                                    block::get_texture_index(tex_source, f as i32),
                                );
                            }

                            let ctx = MeshContext {
                                verts: &mut verts,
                                inds: &mut inds,
                                world_pos,
                                block_id: block,
                                get_world_block,
                                wx: origin_x + x,
                                wy: origin_y + y,
                                wz: origin_z + z,
                                color,
                                ao: 1.0,
                                uv_rects,
                                variant,
                                exposed_log_tops: Some(exposed_log_tops),
                            };

                            strategy.generate_mesh(ctx);
                        }
                    }
                }
            }

            ChunkMeshData {
                vertices: if verts.is_empty() { Vec::new() } else { verts.clone() },
                indices: if inds.is_empty() { Vec::new() } else { inds.clone() },
                vertex_count: verts.len() as i32,
                index_count: inds.len() as i32,
                lod_level,
            }
        })
    })
}

/// Меш одного блока в локальных координатах (от начала клетки) — для
/// полупрозрачного превью установки мультиблоков. Для двери с variant якоря
/// (без бита верхней части) генерируются обе половины.
pub fn generate_block_mesh(
    block: BlockId,
    variant: u16,
    get_world_block: GetWorldBlock,
) -> ChunkMeshData {
    let mut verts: Vec<Vertex> = Vec::new();
    let mut inds: Vec<u32> = Vec::new();
    if block != BlockId::Air {
        let strategy = block::get_mesh_strategy(block).unwrap_or(CubeMeshStrategy::instance());
        let mut uv_rects = [Vec4::ZERO; 6];
        for f in 0..6 {
            uv_rects[f] =
                mesh_builder::get_uv_rect(block::get_texture_index(block, f as i32));
        }
        let ctx = MeshContext {
            verts: &mut verts,
            inds: &mut inds,
            world_pos: Vec3::ZERO,
            block_id: block,
            get_world_block,
            wx: 0,
            wy: 0,
            wz: 0,
            color: block::get_color(block),
            ao: 1.0,
            uv_rects,
            variant,
            exposed_log_tops: None,
        };
        strategy.generate_mesh(ctx);
    }
    ChunkMeshData {
        vertex_count: verts.len() as i32,
        index_count: inds.len() as i32,
        vertices: verts,
        indices: inds,
        lod_level: 0,
    }
}

/// C#: статический класс `ChunkMesher` — обёртка над свободной функцией
/// `generate_mesh` (та же сигнатура).
pub struct ChunkMesher;

impl ChunkMesher {
    pub fn generate_mesh(
        chunk: &Chunk,
        get_world_block: GetWorldBlock,
        exposed_log_tops: &HashSet<(i32, i32, i32)>,
        lod_level: i32,
    ) -> ChunkMeshData {
        generate_mesh(chunk, get_world_block, exposed_log_tops, lod_level)
    }

    pub fn generate_block_mesh(
        block: BlockId,
        variant: u16,
        get_world_block: GetWorldBlock,
    ) -> ChunkMeshData {
        generate_block_mesh(block, variant, get_world_block)
    }
}