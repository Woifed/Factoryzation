use std::collections::{HashMap, HashSet};

use glam::Vec3;

use factoryzation_common::math::Vector3Int;
use factoryzation_common::world::{multiblock, BlockClassifier, BlockId, BlockRegistry, Chunk};

fn raw_block_in(chunks: &HashMap<Vector3Int, Chunk>, wx: i32, wy: i32, wz: i32) -> BlockId {
    let cx = wx.div_euclid(Chunk::SIZE);
    let cy = wy.div_euclid(Chunk::SIZE);
    let cz = wz.div_euclid(Chunk::SIZE);
    match chunks.get(&Vector3Int::new(cx, cy, cz)) {
        Some(chunk) => chunk.get_voxel(
            wx - cx * Chunk::SIZE,
            wy - cy * Chunk::SIZE,
            wz - cz * Chunk::SIZE,
        ),
        None => BlockId::Air,
    }
}

fn raw_variant_in(chunks: &HashMap<Vector3Int, Chunk>, wx: i32, wy: i32, wz: i32) -> u16 {
    let cx = wx.div_euclid(Chunk::SIZE);
    let cy = wy.div_euclid(Chunk::SIZE);
    let cz = wz.div_euclid(Chunk::SIZE);
    match chunks.get(&Vector3Int::new(cx, cy, cz)) {
        Some(chunk) => chunk.get_variant(
            wx - cx * Chunk::SIZE,
            wy - cy * Chunk::SIZE,
            wz - cz * Chunk::SIZE,
        ),
        None => 0,
    }
}

fn raw_material_in(chunks: &HashMap<Vector3Int, Chunk>, wx: i32, wy: i32, wz: i32) -> BlockId {
    let cx = wx.div_euclid(Chunk::SIZE);
    let cy = wy.div_euclid(Chunk::SIZE);
    let cz = wz.div_euclid(Chunk::SIZE);
    match chunks.get(&Vector3Int::new(cx, cy, cz)) {
        Some(chunk) => chunk.get_material(
            wx - cx * Chunk::SIZE,
            wy - cy * Chunk::SIZE,
            wz - cz * Chunk::SIZE,
        ),
        None => BlockId::Air,
    }
}

fn resolve_virtual_in(
    chunks: &HashMap<Vector3Int, Chunk>,
    wx: i32,
    wy: i32,
    wz: i32,
) -> Option<multiblock::VirtualPart> {
    multiblock::resolve_virtual(
        |x, y, z| raw_block_in(chunks, x, y, z),
        |x, y, z| raw_variant_in(chunks, x, y, z),
        wx,
        wy,
        wz,
    )
}

use super::voxel_world_meshing::chunk_has_solid_face;
use super::VoxelWorld;

/// Смещения 6 соседних чанков. Порядок соответствует C#:0=+X, 1=-X,
/// 2=+Y, 3=-Y, 4=+Z, 5=-Z (индекс используется как «грани» в мешере).
pub(crate) const NEIGHBOR_OFFSETS: [Vector3Int; 6] = [
    Vector3Int { x: 1, y: 0, z: 0 },
    Vector3Int { x: -1, y: 0, z: 0 },
    Vector3Int { x: 0, y: 1, z: 0 },
    Vector3Int { x: 0, y: -1, z: 0 },
    Vector3Int { x: 0, y: 0, z: 1 },
    Vector3Int { x: 0, y: 0, z: -1 },
];

/// Результат рейкаста по вокселям.
#[derive(Clone, Copy, Debug, Default)]
pub struct RaycastHit {
    pub block: Vector3Int,
    /// Целочисленная нормаль для установки блоков (ось ближайшей грани).
    pub normal: Vector3Int,
    /// Точная нормаль поверхности (для наклонных граней клина).
    pub normal_f: Vec3,
    pub point: Vec3,
}

/// Осевая нормаль для установки блока по точной нормали грани.
fn placement_normal(normal: Vec3) -> Vector3Int {
    if normal.y.abs() >= 0.5 {
        Vector3Int::new(0, normal.y.signum() as i32, 0)
    } else if normal.x.abs() >= normal.z.abs() {
        Vector3Int::new(normal.x.signum() as i32, 0, 0)
    } else {
        Vector3Int::new(0, 0, normal.z.signum() as i32)
    }
}

impl VoxelWorld {
    pub fn get_chunk(&self, coord: Vector3Int) -> Option<Chunk> {
        self.chunks.lock().unwrap().get(&coord).cloned()
    }

    /// Доступ к чанку без клонирования 128 КБ воксельных данных.
    pub fn with_chunk<R>(&self, coord: Vector3Int, f: impl FnOnce(&Chunk) -> R) -> Option<R> {
        self.chunks.lock().unwrap().get(&coord).map(f)
    }

    /// Клиент в мультиплеере НЕ имеет генератора и не создаёт чанки сам:
    /// если чанка нет, он ещё в пути от сервера. Возвращаем пустышку,
    /// чтобы set_* не упал; настоящие данные придут через
    /// [`apply_server_chunk`](Self::apply_server_chunk).
    pub fn get_or_create_chunk(&self, coord: Vector3Int) -> Chunk {
        if let Some(existing) = self.chunks.lock().unwrap().get(&coord) {
            return existing.clone();
        }

        if self.is_client_authoritative() {
            let mut empty = Chunk::new(coord);
            empty.is_dirty = false;
            self.expected_server_chunks.lock().unwrap().insert(coord);
            self.chunks.lock().unwrap().entry(coord).or_insert(empty.clone());
            return empty;
        }

        let generator = self.generator.as_ref().expect("host world must have a generator");
        let (mut chunk, saplings) = generator.generate_chunk(coord);

        // Выращивание деревьев берёт tree_growth lock — делаем это ДО взятия
        // chunks lock, чтобы не получить ABBA-дедлок с update_tree_growth
        // (который держит tree_growth и зовёт get_block -> chunks).
        if !saplings.is_empty() {
            self.grow_world_trees(&mut chunk, coord, &saplings);
        }

        let mut chunks = self.chunks.lock().unwrap();
        if chunks.contains_key(&coord) {
            // Кто-то успел вставить чанк параллельно — используем его.
            let existing = chunks[&coord].clone();
            return existing;
        }

        chunks.insert(coord, chunk.clone());
        drop(chunks);

        self.enqueue_mesh(&chunk);
        chunk
    }

    pub fn get_block(&self, wx: i32, wy: i32, wz: i32) -> BlockId {
        let chunks = self.chunks.lock().unwrap();
        let raw = raw_block_in(&chunks, wx, wy, wz);
        if raw != BlockId::Air {
            return raw;
        }
        match resolve_virtual_in(&chunks, wx, wy, wz) {
            Some(part) => part.block,
            None => BlockId::Air,
        }
    }

    /// Координаты якоря мультиблока, если клетка является его частью
    /// (якорем или виртуальной частью); иначе возвращает исходные координаты.
    pub fn resolve_multiblock_anchor(&self, wx: i32, wy: i32, wz: i32) -> Vector3Int {
        let chunks = self.chunks.lock().unwrap();
        let raw = raw_block_in(&chunks, wx, wy, wz);
        if raw != BlockId::Air {
            return Vector3Int::new(wx, wy, wz);
        }
        match resolve_virtual_in(&chunks, wx, wy, wz) {
            Some(part) => part.anchor,
            None => Vector3Int::new(wx, wy, wz),
        }
    }

    /// Определяет, куда реально писать блок: виртуальные части мультиблока
    /// перенаправляются на якорь; чужие блоки поверх виртуальной части
    /// отклоняются. Возвращает `None`, если запись запрещена.
    fn resolve_write_target(
        &self,
        wx: i32,
        wy: i32,
        wz: i32,
        block: BlockId,
        variant: u16,
    ) -> Option<(i32, i32, i32, BlockId, u16)> {
        let chunks = self.chunks.lock().unwrap();
        let raw = raw_block_in(&chunks, wx, wy, wz);
        if raw == BlockId::Air {
            if let Some(part) = resolve_virtual_in(&chunks, wx, wy, wz) {
                if block == BlockId::Air {
                    return Some((part.anchor.x, part.anchor.y, part.anchor.z, BlockId::Air, 0));
                }
                if block == part.block {
                    return Some((
                        part.anchor.x,
                        part.anchor.y,
                        part.anchor.z,
                        block,
                        multiblock::normalize_anchor_variant(block, variant),
                    ));
                }
                return None;
            }
        }
        let variant = multiblock::normalize_anchor_variant(block, variant);
        Some((wx, wy, wz, block, variant))
    }

    fn mark_neighbors_dirty_for_cell(&self, wx: i32, wy: i32, wz: i32) {
        let cx = wx.div_euclid(Chunk::SIZE);
        let cy = wy.div_euclid(Chunk::SIZE);
        let cz = wz.div_euclid(Chunk::SIZE);
        let lx = wx - cx * Chunk::SIZE;
        let ly = wy - cy * Chunk::SIZE;
        let lz = wz - cz * Chunk::SIZE;
        if lx == 0 {
            self.mark_dirty(Vector3Int::new(cx - 1, cy, cz));
        }
        if lx == Chunk::SIZE - 1 {
            self.mark_dirty(Vector3Int::new(cx + 1, cy, cz));
        }
        if ly == 0 {
            self.mark_dirty(Vector3Int::new(cx, cy - 1, cz));
        }
        if ly == Chunk::SIZE - 1 {
            self.mark_dirty(Vector3Int::new(cx, cy + 1, cz));
        }
        if lz == 0 {
            self.mark_dirty(Vector3Int::new(cx, cy, cz - 1));
        }
        if lz == Chunk::SIZE - 1 {
            self.mark_dirty(Vector3Int::new(cx, cy, cz + 1));
        }
    }

    /// Очищает клетку другой части мультиблока, если там была заменяемая
    /// жидкость/воздух (в хранилище должна остаться только клетка-якорь).
    fn clear_replaceable_raw(&self, wx: i32, wy: i32, wz: i32) -> Option<Chunk> {
        let cx = wx.div_euclid(Chunk::SIZE);
        let cy = wy.div_euclid(Chunk::SIZE);
        let cz = wz.div_euclid(Chunk::SIZE);
        let coord = Vector3Int::new(cx, cy, cz);
        let lx = wx - cx * Chunk::SIZE;
        let ly = wy - cy * Chunk::SIZE;
        let lz = wz - cz * Chunk::SIZE;
        let updated = {
            let mut chunks = self.chunks.lock().unwrap();
            chunks.get_mut(&coord).and_then(|stored| {
                let raw = stored.get_voxel(lx, ly, lz);
                if raw != BlockId::Air && BlockClassifier::is_replaceable(raw) {
                    stored.set_voxel(lx, ly, lz, BlockId::Air);
                    stored.is_modified = true;
                    Some(stored.clone())
                } else {
                    None
                }
            })
        };
        if updated.is_some() {
            self.mark_neighbors_dirty_for_cell(wx, wy, wz);
        }
        updated
    }

    fn write_block_at(&self, wx: i32, wy: i32, wz: i32, block: BlockId, variant: u16, update_log: bool) {
        let Some((tx, ty, tz, wblock, wvariant)) =
            self.resolve_write_target(wx, wy, wz, block, variant)
        else {
            return;
        };
        let cx = tx.div_euclid(Chunk::SIZE);
        let cy = ty.div_euclid(Chunk::SIZE);
        let cz = tz.div_euclid(Chunk::SIZE);
        let coord = Vector3Int::new(cx, cy, cz);

        let _ = self.get_or_create_chunk(coord);
        let lx = tx - cx * Chunk::SIZE;
        let ly = ty - cy * Chunk::SIZE;
        let lz = tz - cz * Chunk::SIZE;

        let updated = {
            let mut chunks = self.chunks.lock().unwrap();
            chunks.get_mut(&coord).map(|stored| {
                stored.set_voxel_with_variant(lx, ly, lz, wblock, wvariant);
                stored.is_modified = true;
                stored.clone()
            })
        };

        if wblock == BlockId::Sapling {
            self.tree_growth.lock().unwrap().add_sapling(tx, ty, tz);
        }

        if let Some(updated) = updated {
            self.enqueue_mesh(&updated);
        }

        if multiblock::is_multiblock(wblock) {
            let mut extra: Vec<Chunk> = Vec::new();
            for part in multiblock::parts(wblock) {
                if part.offset.x == 0 && part.offset.y == 0 && part.offset.z == 0 {
                    continue;
                }
                let px = tx + part.offset.x;
                let py = ty + part.offset.y;
                let pz = tz + part.offset.z;
                if let Some(chunk) = self.clear_replaceable_raw(px, py, pz) {
                    extra.push(chunk);
                }
            }
            for chunk in extra {
                self.enqueue_mesh(&chunk);
            }
        }

        self.mark_neighbors_dirty_for_cell(tx, ty, tz);

        self.fire_block_changed(tx, ty, tz, wblock, wvariant, false);
        if update_log {
            self.update_exposed_log_tops(tx, ty, tz, wblock);
        }
    }

    pub fn set_block(&self, wx: i32, wy: i32, wz: i32, block: BlockId) {
        self.write_block_at(wx, wy, wz, block, 0, true);
    }

    pub fn set_block_with_variant(&self, wx: i32, wy: i32, wz: i32, block: BlockId, variant: u16) {
        self.write_block_at(wx, wy, wz, block, variant, false);
    }

    pub fn get_variant(&self, wx: i32, wy: i32, wz: i32) -> u16 {
        let chunks = self.chunks.lock().unwrap();
        let raw = raw_block_in(&chunks, wx, wy, wz);
        if raw != BlockId::Air {
            return multiblock::normalize_anchor_variant(raw, raw_variant_in(&chunks, wx, wy, wz));
        }
        match resolve_virtual_in(&chunks, wx, wy, wz) {
            Some(part) => part.variant,
            None => 0,
        }
    }

    pub fn get_material(&self, wx: i32, wy: i32, wz: i32) -> BlockId {
        let chunks = self.chunks.lock().unwrap();
        let raw = raw_block_in(&chunks, wx, wy, wz);
        if raw != BlockId::Air {
            return raw_material_in(&chunks, wx, wy, wz);
        }
        match resolve_virtual_in(&chunks, wx, wy, wz) {
            Some(part) => raw_material_in(&chunks, part.anchor.x, part.anchor.y, part.anchor.z),
            None => BlockId::Air,
        }
    }

    pub fn set_block_material(&self, wx: i32, wy: i32, wz: i32, material: BlockId) {
        let (tx, ty, tz) = {
            let chunks = self.chunks.lock().unwrap();
            let raw = raw_block_in(&chunks, wx, wy, wz);
            if raw == BlockId::Air {
                if let Some(part) = resolve_virtual_in(&chunks, wx, wy, wz) {
                    (part.anchor.x, part.anchor.y, part.anchor.z)
                } else {
                    (wx, wy, wz)
                }
            } else {
                (wx, wy, wz)
            }
        };
        let cx = tx.div_euclid(Chunk::SIZE);
        let cy = ty.div_euclid(Chunk::SIZE);
        let cz = tz.div_euclid(Chunk::SIZE);
        let coord = Vector3Int::new(cx, cy, cz);

        let _ = self.get_or_create_chunk(coord);
        let lx = tx - cx * Chunk::SIZE;
        let ly = ty - cy * Chunk::SIZE;
        let lz = tz - cz * Chunk::SIZE;

        let updated = {
            let mut chunks = self.chunks.lock().unwrap();
            chunks.get_mut(&coord).map(|stored| {
                stored.set_material(lx, ly, lz, material);
                stored.is_modified = true;
                stored.clone()
            })
        };
        if let Some(updated) = updated {
            self.enqueue_mesh(&updated);
        }

        self.mark_neighbors_dirty_for_cell(tx, ty, tz);

        self.fire_block_changed(tx, ty, tz, material, 0, true);
    }

    fn update_exposed_log_tops(&self, wx: i32, wy: i32, wz: i32, new_block: BlockId) {
        let below = self.get_block(wx, wy - 1, wz);
        let above = self.get_block(wx, wy + 1, wz);

        let mut tops = self.exposed_log_tops.lock().unwrap();
        if new_block == BlockId::Air && is_wood_type_static(below) {
            tops.insert((wx, wy - 1, wz));
        } else {
            tops.remove(&(wx, wy - 1, wz));
        }

        if is_wood_type_static(new_block) && above == BlockId::Air {
            tops.insert((wx, wy, wz));
        } else {
            tops.remove(&(wx, wy, wz));
        }
    }

    pub fn get_block_mining_time(&self, wx: i32, wy: i32, wz: i32, tool_speed_multiplier: f32) -> f32 {
        let block = self.get_block(wx, wy, wz);
        let base_time = BlockRegistry::get_mining_time(block);
        base_time / tool_speed_multiplier.max(0.01)
    }

    pub(crate) fn mark_dirty(&self, coord: Vector3Int) {
        let stored = {
            let mut chunks = self.chunks.lock().unwrap();
            match chunks.get_mut(&coord) {
                Some(chunk) => {
                    chunk.is_dirty = true;
                    chunk.clone()
                }
                None => return,
            }
        };
        self.enqueue_mesh(&stored);
    }

    /// Клиент: сохраняет присланный сервером чанк локально. Чанк меняет
    /// существующий (LOD-заглушку) или добавляется свежим, после чего
    /// отправляется на меш. Также помечает граничных соседей — мешер
    /// смотрит через грани, и новые блоки требуют пересчёта соседних мешей.
    pub fn apply_server_chunk(&self, coord: Vector3Int, voxel_data: Vec<u32>) {
        let chunk = {
            let mut chunk = Chunk::new(coord);
            chunk.set_voxel_batch(&voxel_data);
            chunk.is_modified = true;
            chunk
        };

        self.chunks.lock().unwrap().insert(coord, chunk.clone());
        self.chunk_lod.lock().unwrap().remove(&coord);
        self.pending_lod_zero.lock().unwrap().remove(&coord);
        self.expected_server_chunks.lock().unwrap().remove(&coord);
        self.client_lod_requested.lock().unwrap().remove(&coord);
        self.gen_queue_set.lock().unwrap().remove(&coord);

        self.enqueue_mesh(&chunk);

        // Каждый полученный от сервера чанк — на диск. Чтение его же при
        // следующем LOD-стриминге не требует seed мира, которого у клиента нет.
        self.schedule_cache_write(coord, voxel_data);

        let is_empty = chunk.is_empty();
        for (i, offset) in NEIGHBOR_OFFSETS.iter().enumerate() {
            let neighbor = Vector3Int::new(coord.x + offset.x, coord.y + offset.y, coord.z + offset.z);
            if self.pending_lod_zero.lock().unwrap().contains(&neighbor) {
                continue;
            }
            if !is_empty && !chunk_has_solid_face(&chunk, i) {
                continue;
            }
            let n_chunk = {
                let mut chunks = self.chunks.lock().unwrap();
                match chunks.get_mut(&neighbor) {
                    Some(n) if !n.is_dirty => {
                        n.is_dirty = true;
                        Some(n.clone())
                    }
                    _ => None,
                }
            };
            if let Some(n_chunk) = n_chunk {
                self.enqueue_mesh(&n_chunk);
            }
        }
        self.mark_meshes_updated();
    }

    pub fn store_saved_chunks(&self, saved: &[(Vector3Int, Vec<u32>)]) {
        let mut data = self.saved_chunk_data.lock().unwrap();
        for (coord, voxel_data) in saved {
            data.insert(*coord, voxel_data.clone());
        }
    }

    pub fn update_block_updates(&self, delta_time: f32, player_pos: Vec3) {
        self.block_updates
            .lock()
            .unwrap()
            .update(delta_time, self, player_pos, self.simulation_distance());
    }

    /// DDA-рейкаст по вокселям: первый непроходимый блок вдоль `direction`.
    pub fn raycast(&self, origin: Vec3, direction: Vec3, max_distance: f32) -> Option<RaycastHit> {
        let mut x = origin.x.floor() as i32;
        let mut y = origin.y.floor() as i32;
        let mut z = origin.z.floor() as i32;

        let step_x = if direction.x > 0.0 { 1 } else { -1 };
        let step_y = if direction.y > 0.0 { 1 } else { -1 };
        let step_z = if direction.z > 0.0 { 1 } else { -1 };

        let t_delta_x = if direction.x != 0.0 { (1.0 / direction.x).abs() } else { f32::MAX };
        let t_delta_y = if direction.y != 0.0 { (1.0 / direction.y).abs() } else { f32::MAX };
        let t_delta_z = if direction.z != 0.0 { (1.0 / direction.z).abs() } else { f32::MAX };

        let t_max_x = if direction.x != 0.0 {
            ((if step_x > 0 { (x + 1) as f32 - origin.x } else { origin.x - x as f32 }) * t_delta_x)
        } else {
            f32::MAX
        };
        let t_max_y = if direction.y != 0.0 {
            ((if step_y > 0 { (y + 1) as f32 - origin.y } else { origin.y - y as f32 }) * t_delta_y)
        } else {
            f32::MAX
        };
        let t_max_z = if direction.z != 0.0 {
            ((if step_z > 0 { (z + 1) as f32 - origin.z } else { origin.z - z as f32 }) * t_delta_z)
        } else {
            f32::MAX
        };

        let mut t_max_x = t_max_x;
        let mut t_max_y = t_max_y;
        let mut t_max_z = t_max_z;

        let mut distance = 0.0f32;
        let mut closest_t = f32::MAX;
        let mut found: Option<RaycastHit> = None;

        while distance < max_distance {
            let block_id = self.get_block(x, y, z);
            if block_id != BlockId::Air && !BlockClassifier::is_fluid(block_id) {
                let hitbox = BlockRegistry::get_hitbox(block_id);
                let variant = self.get_variant(x, y, z);
                let block_pos_f = Vec3::new(x as f32, y as f32, z as f32);

                if let Some(shape) = hitbox.get_local_prism(variant) {
                    let local_origin = origin - block_pos_f;
                    if let Some((t, normal)) = shape.raycast(local_origin, direction, max_distance) {
                        if t < closest_t {
                            closest_t = t;
                            found = Some(RaycastHit {
                                block: Vector3Int::new(x, y, z),
                                normal: placement_normal(normal),
                                normal_f: normal,
                                point: origin + direction * t,
                            });
                        }
                    }
                } else {
                    let aabbs = hitbox.get_local_aabbs_world(&|px, py, pz| self.get_block(px, py, pz), x, y, z, variant);
                    for local_aabb in &aabbs {
                        let world_aabb = factoryzation_common::world::AABB {
                            min: block_pos_f + local_aabb.min,
                            max: block_pos_f + local_aabb.max,
                        };
                        if let Some((t, normal)) = world_aabb.raycast(origin, direction, max_distance) {
                            if t < closest_t {
                                closest_t = t;
                                found = Some(RaycastHit {
                                    block: Vector3Int::new(x, y, z),
                                    normal: Vector3Int::new(
                                        normal.x.round() as i32,
                                        normal.y.round() as i32,
                                        normal.z.round() as i32,
                                    ),
                                    normal_f: normal,
                                    point: origin + direction * t,
                                });
                            }
                        }
                    }
                }
            }

            let next_step;
            if t_max_x < t_max_y {
                if t_max_x < t_max_z {
                    next_step = t_max_x;
                    x += step_x;
                    distance = t_max_x;
                    t_max_x += t_delta_x;
                } else {
                    next_step = t_max_z;
                    z += step_z;
                    distance = t_max_z;
                    t_max_z += t_delta_z;
                }
            } else if t_max_y < t_max_z {
                next_step = t_max_y;
                y += step_y;
                distance = t_max_y;
                t_max_y += t_delta_y;
            } else {
                next_step = t_max_z;
                z += step_z;
                distance = t_max_z;
                t_max_z += t_delta_z;
            }

            if found.is_some() && next_step > closest_t {
                break;
            }
        }

        found
    }

    // ---------- Методы, реализуемые в других partial-модулях ----------
}

fn is_wood_type_static(id: BlockId) -> bool {
    matches!(
        id,
        BlockId::Wood
            | BlockId::Branch
            | BlockId::Branch8
            | BlockId::Branch6
            | BlockId::Branch4
            | BlockId::Trunk16
            | BlockId::Trunk14
            | BlockId::Trunk12
            | BlockId::Trunk10
            | BlockId::Trunk8
            | BlockId::Trunk4
    )
}

/// Набор открытых верхушек стволов — для отложенного прорастания.
#[allow(dead_code)]
fn _unused(_: &HashSet<(i32, i32, i32)>) {}
