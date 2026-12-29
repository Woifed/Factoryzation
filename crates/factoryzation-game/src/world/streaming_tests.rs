use std::collections::HashMap;
use std::time::{Duration, Instant};

use glam::{Vec2, Vec3};

use factoryzation_common::math::Vector3Int;
use factoryzation_common::world::{BlockId, ChunkMeshData};

use super::world_generator::WorldGeneratorSettings;
use super::{priority_score_for, PendingJob, VoxelWorld, MAX_CHUNK_Y, MIN_CHUNK_Y};
use factoryzation_common::world::Chunk;

struct PumpResult {
    latest_meshes: HashMap<Vector3Int, ChunkMeshData>,
    done: bool,
    quiet_ms: u64,
}

fn pump(
    world: &VoxelWorld,
    pos: Vec3,
    timeout: Duration,
    mut done: impl FnMut(&VoxelWorld, &HashMap<Vector3Int, ChunkMeshData>) -> bool,
) -> PumpResult {
    let start = Instant::now();
    let mut latest_meshes: HashMap<Vector3Int, ChunkMeshData> = HashMap::new();
    let mut quiet_since: Option<Instant> = None;
    let mut finished = false;
    let mut quiet_ms = 0u64;

    loop {
        world.update_chunks_around_player_with_look(pos, Vec3::ZERO);

        loop {
            let mut batch = Vec::new();
            if !world.consume_updated_meshes(&mut batch, 4096) {
                break;
            }
            for (coord, mesh) in batch {
                latest_meshes.insert(coord, mesh);
            }
        }
        world.requeue_dirty_chunks();

        // Каждый лок берём отдельным statement, чтобы временный guard не жил
        // до конца выражения `||` и не создавал ABBA-дедлок с воркерами.
        let mut pending = world.pending_gen_count() != 0;
        pending |= world.pending_mesh_count() != 0;
        pending |= world.pending_upload_count() != 0;
        if !pending {
            let p = !world.dirty_pending.lock().unwrap().is_empty();
            pending |= p;
        }
        if !pending {
            let p = !world.pending_lod_zero.lock().unwrap().is_empty();
            pending |= p;
        }
        if !pending {
            let p = !world.gen_queue_set.lock().unwrap().is_empty();
            pending |= p;
        }
        if !pending {
            let p = !world.mesh_queue_set.lock().unwrap().is_empty();
            pending |= p;
        }
        if pending {
            quiet_since = None;
            quiet_ms = 0;
        } else {
            let qs = *quiet_since.get_or_insert_with(Instant::now);
            quiet_ms = qs.elapsed().as_millis() as u64;
            // Give workers time to surface any in-flight chunk. `process_gen_job`
            // removes a coordinate from `gen_queue_set` before doing the work, so
            // an empty queue alone is not sufficient proof of quiescence.
            if done(world, &latest_meshes) && quiet_ms >= 40 {
                finished = true;
                break;
            }
        }

        if start.elapsed() >= timeout {
            break;
        }
        std::thread::sleep(Duration::from_millis(2));
    }

    PumpResult {
        latest_meshes,
        done: finished,
        quiet_ms,
    }
}

fn expected_coords(player_pos: Vec3, sim: i32, lod: i32) -> Vec<Vector3Int> {
    let pc = Vector3Int::new(
        (player_pos.x.floor() as i32).div_euclid(Chunk::SIZE),
        (player_pos.y.floor() as i32).div_euclid(Chunk::SIZE),
        (player_pos.z.floor() as i32).div_euclid(Chunk::SIZE),
    );
    let radius = sim + lod;
    let radius_sq = radius * radius;
    let min_y = MIN_CHUNK_Y.max(pc.y - 2);
    let max_y = MAX_CHUNK_Y.min(pc.y + 2);
    let mut out = Vec::new();
    for ox in -radius..=radius {
        for oz in -radius..=radius {
            if ox * ox + oz * oz > radius_sq {
                continue;
            }
            for y in min_y..=max_y {
                out.push(Vector3Int::new(pc.x + ox, y, pc.z + oz));
            }
        }
    }
    out
}

fn host_world(seed: i32, sim: i32, lod: i32, max_lod: i32) -> std::sync::Arc<VoxelWorld> {
    let world = VoxelWorld::new_host(WorldGeneratorSettings {
        seed,
        ..Default::default()
    });
    world.set_render_distance(sim + lod);
    world.set_simulation_distance(sim);
    world.set_lod_distance(lod);
    world.set_max_lod_level(max_lod);
    world
}

/// Чанк, целиком состоящий из не-Air блоков и окружённый не-Air блоками
/// во всех точках, которые сэмплирует мешер (с учётом LOD-шага), легитимно
/// даёт пустой меш: у него просто нет ни одной видимой грани.
fn is_completely_buried(world: &VoxelWorld, coord: Vector3Int) -> bool {
    let Some(chunk) = world.get_chunk(coord) else {
        return false;
    };
    for z in 0..Chunk::SIZE {
        for y in 0..Chunk::SIZE {
            for x in 0..Chunk::SIZE {
                if chunk.get_voxel(x, y, z) == BlockId::Air {
                    return false;
                }
            }
        }
    }
    let lod = world.get_lod(coord);
    let mut step = 1usize << lod;
    let mut cells = Chunk::SIZE as usize / step;
    if cells * step != Chunk::SIZE as usize {
        step = 1;
        cells = Chunk::SIZE as usize;
    }
    let ox = coord.x * Chunk::SIZE;
    let oy = coord.y * Chunk::SIZE;
    let oz = coord.z * Chunk::SIZE;
    for cz in 0..cells {
        for cy in 0..cells {
            for cx in 0..cells {
                let wx = ox + (cx * step) as i32 + (step / 2) as i32;
                let wy = oy + (cy * step) as i32 + (step / 2) as i32;
                let wz = oz + (cz * step) as i32 + (step / 2) as i32;
                let step = step as i32;
                if (cx == 0 && world.get_block(wx - step, wy, wz) == BlockId::Air)
                    || (cx + 1 == cells && world.get_block(wx + step, wy, wz) == BlockId::Air)
                    || (cy == 0 && world.get_block(wx, wy - step, wz) == BlockId::Air)
                    || (cy + 1 == cells && world.get_block(wx, wy + step, wz) == BlockId::Air)
                    || (cz == 0 && world.get_block(wx, wy, wz - step) == BlockId::Air)
                    || (cz + 1 == cells && world.get_block(wx, wy, wz + step) == BlockId::Air)
                {
                    return false;
                }
            }
        }
    }
    true
}

/// Проверяет, что непустой чанк получил меш и что lod в меше
/// соответствует текущему lod чанка. Пустой меш допустим только для
/// полностью закопанного чанка (без видимых граней).
fn assert_mesh_valid(
    world: &VoxelWorld,
    coord: Vector3Int,
    latest: &HashMap<Vector3Int, ChunkMeshData>,
    ctx: &str,
) {
    let Some(chunk) = world.get_chunk(coord) else {
        panic!("{ctx}: chunk {coord:?} is not loaded");
    };
    if chunk.is_empty() {
        return;
    }
    let Some(mesh) = latest.get(&coord) else {
        panic!("{ctx}: non-empty chunk {coord:?} has no uploaded mesh");
    };
    assert!(
        mesh.is_valid() || is_completely_buried(world, coord),
        "{ctx}: non-empty chunk {coord:?} received an invalid/empty mesh (lod {})",
        mesh.lod_level
    );
    assert_eq!(
        mesh.lod_level,
        world.get_lod(coord),
        "{ctx}: mesh lod for {coord:?} differs from current chunk lod"
    );
}

#[test]
fn fresh_streaming_loads_and_meshes_every_expected_chunk() {
    let world = host_world(42, 5, 2, 2);
    let pos = Vec3::new(30.69, 70.51, -20.99);
    let expected = expected_coords(pos, 5, 2);

    let result = pump(&world, pos, Duration::from_secs(25), |w, _| {
        expected
            .iter()
            .all(|c| w.with_chunk(*c, |_| ()).is_some())
    });

    let missing: Vec<Vector3Int> = expected
        .iter()
        .copied()
        .filter(|c| world.with_chunk(*c, |_| ()).is_none())
        .collect();
    assert!(
        result.done && missing.is_empty(),
        "streaming did not load {} expected chunks after {}ms (quiet {}ms): {:?}",
        missing.len(),
        result.quiet_ms,
        result.quiet_ms,
        &missing[..missing.len().min(12)]
    );

    for &coord in &expected {
        assert_mesh_valid(&world, coord, &result.latest_meshes, "fresh stream");
    }

    // После обработки мешей dirty-флаг в хранилище должен быть сброшен
    // (иначе соседние чанки никогда не будут перестроены при генерации
    // соседа, а requeue_dirty_chunks будет вечно видеть их dirty).
    let still_dirty: Vec<Vector3Int> = world
        .loaded_chunk_coords()
        .into_iter()
        .filter(|c| world.get_chunk(*c).is_some_and(|ch| ch.is_dirty))
        .collect();
    assert!(
        still_dirty.is_empty(),
        "chunks remain dirty after mesh pipeline drained: {:?}",
        &still_dirty[..still_dirty.len().min(12)]
    );

    world.shutdown();
}

#[test]
fn lod_transition_keeps_rendered_meshes_valid() {
    let world = host_world(42, 2, 3, 2);
    let p0 = Vec3::new(16.5, 70.5, 16.5);
    let expected0 = expected_coords(p0, 2, 3);

    let r0 = pump(&world, p0, Duration::from_secs(20), |w, _| {
        expected0
            .iter()
            .all(|c| w.with_chunk(*c, |_| ()).is_some())
    });
    assert!(r0.done, "initial lod stream did not finish in time");
    for &coord in &expected0 {
        assert_mesh_valid(&world, coord, &r0.latest_meshes, "initial lod");
    }

    // Сдвигаем игрока на 3 чанка: бывший центр (0,2,0) выходит из LOD0
    // (sim=2) в LOD1 (distSq=9, total=5).
    let p1 = p0 + Vec3::new(3.0 * Chunk::SIZE as f32, 0.0, 0.0);
    let expected1 = expected_coords(p1, 2, 3);
    let r1 = pump(&world, p1, Duration::from_secs(20), |w, _| {
        expected1
            .iter()
            .all(|c| w.with_chunk(*c, |_| ()).is_some())
    });
    assert!(r1.done, "lod transition pump did not finish in time");

    let old_center = Vector3Int::new(0, 2, 0);
    assert!(
        world.with_chunk(old_center, |_| ()).is_some(),
        "old center chunk unloaded unexpectedly"
    );
    assert!(
        world.get_lod(old_center) > 0,
        "old center chunk should now use LOD>0, got {}",
        world.get_lod(old_center)
    );

    // Проверяем все загруженные непустые чанки: ни один не должен пропасть
    // после LOD-перехода. Меши, которые не перестраивались во втором проходе,
    // остаются в `r0.latest_meshes`, поэтому объединяем оба снимка.
    let mut all_meshes = r0.latest_meshes;
    for (coord, mesh) in r1.latest_meshes {
        all_meshes.insert(coord, mesh);
    }
    for coord in world.loaded_chunk_coords() {
        assert_mesh_valid(&world, coord, &all_meshes, "after lod move");
    }
    assert_mesh_valid(&world, old_center, &all_meshes, "old center after lod move");

    world.shutdown();
}

#[test]
fn saved_chunk_data_is_loaded_and_meshed_during_streaming() {
    let world = host_world(42, 1, 0, 2);
    let pos = Vec3::new(16.5, 70.5, 16.5);
    let expected = expected_coords(pos, 1, 0);
    let saved_coord = Vector3Int::new(0, 2, 0);
    assert!(
        expected.contains(&saved_coord),
        "saved test chunk {saved_coord:?} must be part of expected streamed set"
    );

    // Сохранённый чанк: пустой, кроме одной заметной колонны Dustone.
    // Если стриминг проигнорирует saved_chunk_data и сгенерирует чанк заново,
    // маркерные блоки не появятся (или появятся в другой раскладке).
    let mut voxel_data = vec![0u32; Chunk::VOLUME as usize];
    let local_x = 3;
    let local_z = 3;
    let local_y = 31;
    voxel_data[Chunk::local_to_world_index(local_x, local_y, local_z)] =
        BlockId::Dustone as u32;
    world.store_saved_chunks(&[(saved_coord, voxel_data)]);

    let result = pump(&world, pos, Duration::from_secs(15), |w, _| {
        expected
            .iter()
            .all(|c| w.with_chunk(*c, |_| ()).is_some())
    });
    assert!(result.done, "streaming with saved chunk did not finish");

    let wx = saved_coord.x * Chunk::SIZE + local_x;
    let wy = saved_coord.y * Chunk::SIZE + local_y;
    let wz = saved_coord.z * Chunk::SIZE + local_z;
    assert_eq!(
        world.get_block(wx, wy, wz),
        BlockId::Dustone,
        "saved voxel marker was not loaded at ({wx}, {wy}, {wz})"
    );
    assert_mesh_valid(&world, saved_coord, &result.latest_meshes, "saved chunk");
    for &coord in &expected {
        assert_mesh_valid(&world, coord, &result.latest_meshes, "saved stream");
    }

    world.shutdown();
}

#[test]
fn block_edit_remeshes_chunk_without_dropping_it() {
    let world = host_world(42, 1, 0, 2);
    let pos = Vec3::new(16.5, 70.5, 16.5);
    let expected = expected_coords(pos, 1, 0);
    let r0 = pump(&world, pos, Duration::from_secs(15), |w, _| {
        expected
            .iter()
            .all(|c| w.with_chunk(*c, |_| ()).is_some())
    });
    assert!(r0.done, "initial stream did not finish");
    for &coord in &expected {
        assert_mesh_valid(&world, coord, &r0.latest_meshes, "before edit");
    }

    let surface = world.get_surface_height(20, 20);
    let bx: i32 = 20;
    let by: i32 = surface + 2;
    let bz: i32 = 20;
    let coord = Vector3Int::new(
        bx.div_euclid(Chunk::SIZE),
        by.div_euclid(Chunk::SIZE),
        bz.div_euclid(Chunk::SIZE),
    );
    let before = world.get_block(bx, by, bz);
    assert_eq!(before, BlockId::Air, "test expects open air above surface");
    assert!(
        expected.contains(&coord),
        "edited chunk {coord:?} should be part of expected streamed set"
    );

    world.set_block(bx, by, bz, BlockId::Dustone);
    let r1 = pump(&world, pos, Duration::from_secs(10), |w, latest| {
        latest.get(&coord).is_some_and(|m| m.is_valid())
            && !w.get_chunk(coord).unwrap().is_dirty
    });
    assert!(
        r1.done,
        "edit remesh pump did not finish: gen={} mesh={} upload={} dirty_pending={} lod_zero={} gen_set={} mesh_set={} chunk_dirty={:?} mesh_valid={:?}",
        world.pending_gen_count(),
        world.pending_mesh_count(),
        world.pending_upload_count(),
        world.dirty_pending.lock().unwrap().len(),
        world.pending_lod_zero.lock().unwrap().len(),
        world.gen_queue_set.lock().unwrap().len(),
        world.mesh_queue_set.lock().unwrap().len(),
        world.get_chunk(coord).map(|c| c.is_dirty),
        r1.latest_meshes.get(&coord).map(|m| m.is_valid()),
    );
    assert_eq!(world.get_block(bx, by, bz), BlockId::Dustone);
    assert_mesh_valid(&world, coord, &r1.latest_meshes, "after edit");
    assert!(
        !world.get_chunk(coord).unwrap().is_dirty,
        "edited chunk still marked dirty after remesh"
    );

    world.shutdown();
}

#[test]
fn priority_prefers_nearest_and_uses_look_only_as_tiebreak() {
    let center = Vector3Int::new(10, 2, -4);
    let look = Vec2::new(1.0, 0.0); // смотрим в +X
    let closer_side = Vector3Int::new(10, 2, -3); // dist 1
    let farther_ahead = Vector3Int::new(12, 2, -4); // dist 4, впереди
    assert!(
        priority_score_for(closer_side, center, look)
            < priority_score_for(farther_ahead, center, look),
        "direction must not let a farther chunk outrank a closer one"
    );

    let same_dist_ahead = Vector3Int::new(12, 2, -4);
    let same_dist_behind = Vector3Int::new(8, 2, -4);
    let same_dist_side = Vector3Int::new(10, 2, -2);
    let ahead_score = priority_score_for(same_dist_ahead, center, look);
    let side_score = priority_score_for(same_dist_side, center, look);
    let behind_score = priority_score_for(same_dist_behind, center, look);
    assert!(ahead_score < side_score);
    assert!(side_score < behind_score);

    // Вертикаль входит в первичное 3D-расстояние.
    let below = Vector3Int::new(10, 1, -4);
    let far_horizontal = Vector3Int::new(12, 2, -4);
    assert!(
        priority_score_for(below, center, look)
            < priority_score_for(far_horizontal, center, look)
    );
}

#[test]
fn queue_selection_pops_nearest_then_look_tiebreak() {
    let center = Vector3Int::new(10, 2, 0);
    let look = Vec2::new(1.0, 0.0);
    let make = |coord: Vector3Int, seq: u64| PendingJob {
        coord,
        lod_level: 0,
        seq,
    };
    let jobs = vec![
        make(Vector3Int::new(12, 2, 0), 0),
        make(Vector3Int::new(10, 2, 3), 1),
        make(Vector3Int::new(11, 2, 0), 2),
        make(Vector3Int::new(8, 2, 0), 3),
    ];
    let idx = VoxelWorld::best_job_index(&jobs, center, look).expect("queue not empty");
    assert_eq!(
        jobs[idx].coord,
        Vector3Int::new(11, 2, 0),
        "nearest job must be selected regardless of insertion order"
    );

    // На равном расстоянии выбирается чанк перед игроком.
    let tied = vec![
        make(Vector3Int::new(8, 2, 0), 0),
        make(Vector3Int::new(12, 2, 0), 1),
    ];
    let idx = VoxelWorld::best_job_index(&tied, center, look).expect("queue not empty");
    assert_eq!(tied[idx].coord, Vector3Int::new(12, 2, 0));
}

#[test]
fn fresh_streaming_loads_only_chunks_inside_stream_window() {
    let world = host_world(7, 1, 1, 2);
    let pos = Vec3::new(40.5, 70.5, -35.5);
    let expected = expected_coords(pos, 1, 1);

    let result = pump(&world, pos, Duration::from_secs(20), |w, _| {
        expected
            .iter()
            .all(|c| w.with_chunk(*c, |_| ()).is_some())
    });
    assert!(result.done, "stream did not finish in time");

    let expected_set: std::collections::HashSet<Vector3Int> = expected.into_iter().collect();
    let extras: Vec<Vector3Int> = world
        .loaded_chunk_coords()
        .into_iter()
        .filter(|c| !expected_set.contains(c))
        .collect();
    assert!(
        extras.is_empty(),
        "streaming loaded chunks outside the active window: {:?}",
        &extras[..extras.len().min(12)]
    );

    world.shutdown();
}

#[test]
fn moving_chunk_drops_stale_generation_jobs_and_refills_near_new_position() {
    let world = host_world(42, 1, 0, 2);
    // Останавливаем воркеров, чтобы очереди были детерминированными.
    world.shutdown();

    let pos_a = Vec3::new(16.5, 70.5, 16.5);
    world.update_chunks_around_player_with_look(pos_a, Vec3::ZERO);
    let jobs_a = world.gen_queue.lock().unwrap().clone();
    assert!(!jobs_a.is_empty(), "expected generation jobs near pos_a");
    assert!(world.gen_queue_set.lock().unwrap().len() == jobs_a.len());

    let pos_b = pos_a + Vec3::new(8.0 * Chunk::SIZE as f32, 0.0, 0.0);
    world.update_chunks_around_player_with_look(pos_b, Vec3::ZERO);

    let jobs_b = world.gen_queue.lock().unwrap().clone();
    assert!(
        !jobs_b.is_empty(),
        "expected generation jobs refilled near pos_b"
    );
    let set_b = world.gen_queue_set.lock().unwrap();
    assert_eq!(set_b.len(), jobs_b.len());
    for job in &jobs_b {
        assert!(
            job.coord.x >= 7,
            "stale job from old window survived move: {:?}",
            job.coord
        );
        assert!(
            job.coord.y >= 0 && job.coord.y <= 4,
            "job outside vertical window: {:?}",
            job.coord
        );
        assert!(set_b.contains(&job.coord));
    }

    // Старые координаты не должны остаться в dedupe-сете.
    for job in &jobs_a {
        if job.coord.x < 7 {
            assert!(!set_b.contains(&job.coord));
        }
    }
}

#[test]
fn upload_consume_selects_nearest_valid_meshes_first() {
    let world = host_world(42, 1, 0, 2);
    world.shutdown();

    let center = Vector3Int::new(0, 2, 0);
    *world.gen_cursor_center.lock().unwrap() = center;
    *world.look_dir_flat.lock().unwrap() = Vec2::new(1.0, 0.0);

    let coords = [
        Vector3Int::new(-2, 2, 0), // dist 4, позади
        Vector3Int::new(0, 2, 2),  // dist 4, сбоку
        Vector3Int::new(1, 2, 0),  // dist 1, впереди
    ];
    let empty_mesh = || ChunkMeshData {
        vertices: Vec::new(),
        indices: Vec::new(),
        vertex_count: 0,
        index_count: 0,
        lod_level: 0,
    };
    {
        let mut chunks = world.chunks.lock().unwrap();
        let mut uploads = world.updated_meshes.lock().unwrap();
        for &coord in &coords {
            let chunk = Chunk::new(coord);
            let version = chunk.data_version;
            chunks.insert(coord, chunk);
            uploads.insert(coord, (version, empty_mesh()));
        }
    }

    let mut out = Vec::new();
    assert!(world.consume_updated_meshes(&mut out, 1));
    assert_eq!(out.len(), 1);
    assert_eq!(out[0].0, Vector3Int::new(1, 2, 0));

    assert!(world.consume_updated_meshes(&mut out, 1));
    assert_eq!(out.len(), 1);
    assert_eq!(
        out[0].0,
        Vector3Int::new(0, 2, 2),
        "at equal distance the chunk in front of the look direction goes first"
    );

    assert!(world.consume_updated_meshes(&mut out, 1));
    assert_eq!(out[0].0, Vector3Int::new(-2, 2, 0));

    // Устаревшая версия (чанк уже изменился) не должна попасть на GPU.
    let stale = Vector3Int::new(0, 3, 0);
    {
        let mut chunks = world.chunks.lock().unwrap();
        let mut uploads = world.updated_meshes.lock().unwrap();
        let mut chunk = Chunk::new(stale);
        chunk.bump_data_version();
        let current_version = chunk.data_version;
        chunks.insert(stale, chunk);
        uploads.insert(stale, (current_version - 1, empty_mesh()));
    }
    assert!(!world.consume_updated_meshes(&mut out, 8));
    assert!(out.is_empty());
    assert!(world.pending_upload_count() == 0);
}
