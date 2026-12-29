use std::collections::HashSet;

use glam::Vec3;

use factoryzation_common::math::Vector3Int;
use factoryzation_common::world::{BlockClassifier, BlockId, Chunk};

use super::noise::octave_noise;

const TRUNK_GROW_INTERVAL: f32 = 0.3;
const BRANCH_GROW_INTERVAL: f32 = 0.5;
const LEAF_GROW_INTERVAL: f32 = 0.05;
const LEAVES_PER_TICK: i32 = 2;
const MIN_TRUNK_HEIGHT: i32 = 8;
const MAX_TRUNK_HEIGHT: i32 = 14;
const DEFAULT_BRANCH_COUNT: i32 = 5;
const DEFAULT_BRANCH_LENGTH: i32 = 4;
const LEAF_RADIUS: i32 = 2;

const TRUNK_THICKNESS_BY_INDEX: [f32; 6] = [1.0, 0.875, 0.75, 0.625, 0.5, 0.25];
const BRANCH_THICKNESS_BY_INDEX: [f32; 4] = [0.5, 0.4, 0.3, 0.2];
const BRANCH_DIRECTIONS: [(i32, i32); 4] = [(1, 0), (-1, 0), (0, 1), (0, -1)];

const FORK_CHANCE: f64 = 0.35;
const MIN_FORK_LENGTH: i32 = 2;
const LEAF_NOISE_SCALE: f64 = 0.35;
const LEAF_DENSITY_THRESHOLD: f64 = 0.05;
const CROWN_NOISE_SCALE: f64 = 0.25;
const CROWN_DENSITY_THRESHOLD: f64 = 0.08;

const TRUNK_BLOCKS_BY_HEIGHT: [BlockId; 6] = [
    BlockId::Trunk16,
    BlockId::Trunk14,
    BlockId::Trunk12,
    BlockId::Trunk10,
    BlockId::Trunk8,
    BlockId::Trunk4,
];

const BRANCH_BLOCKS_BY_THICKNESS: [BlockId; 4] = [
    BlockId::Branch,
    BlockId::Branch8,
    BlockId::Branch6,
    BlockId::Branch4,
];

const ROOT_BLOCKS_BY_THICKNESS: [BlockId; 4] = [
    BlockId::Root,
    BlockId::Root8,
    BlockId::Root6,
    BlockId::Root4,
];

/// Стадия роста саженца (аналог `GrowthStage` из C#).
#[derive(Clone, Copy, Debug, PartialEq, Eq, Default)]
pub enum GrowthStage {
    #[default]
    GrowingTrunk,
    GrowingBranches,
    GrowingLeaves,
    Complete,
}

/// Детерминированный ГПСЧ для роста деревьев (xorshift32*).
#[derive(Clone)]
pub struct Rng(u32);

impl Default for Rng {
    fn default() -> Self {
        Self(0x2545F491)
    }
}

impl Rng {
    pub fn new(seed: i32) -> Self {
        // Ненулевое состояние обязательно.
        Self((seed as u32) ^ 0x9E3779B9 | 1)
    }

    /// Следующее значение в `[0, bound)`.
    pub fn next(&mut self, bound: i32) -> i32 {
        let mut x = self.0;
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        self.0 = x;
        let v = x.wrapping_mul(0x9E3779B1) >> 1;
        (v % bound as u32) as i32
    }

    /// Следующее значение в `[min, max)`.
    pub fn next_range(&mut self, min: i32, max: i32) -> i32 {
        if max <= min {
            return min;
        }
        min + self.next(max - min)
    }

    /// Следующее f64 ∈ [0,1).
    pub fn next_double(&mut self) -> f64 {
        self.next(1 << 30) as f64 / (1 << 30) as f64
    }
}

#[derive(Clone, Copy, Debug, Default)]
struct BranchTip {
    position: Vector3Int,
    remaining_length: i32,
    thickness_index: i32,
    dx: i32,
    dz: i32,
    dy: i32,
}

struct SaplingData {
    position: Vector3Int,
    stage: GrowthStage,
    target_height: i32,
    current_height: i32,
    grow_timer: f32,
    target_branches: i32,
    max_branch_length: i32,
    leaf_positions: Vec<Vector3Int>,
    branch_positions: Vec<Vector3Int>,
    active_branch_tips: Vec<BranchTip>,
    leaves_grown: usize,
    rng: Rng,
}

/// Рост деревьев из саженцев: ствол → ветви → листва, по тикам, с
/// ограничением дистанцией от игрока. Плюс мгновенная генерация дерева
/// в чанке (`instant_grow_tree`) при спавне мира.
pub struct TreeGrowthManager {
    saplings: Vec<SaplingData>,
    dirty_chunks: HashSet<Vector3Int>,
    world_seed: i32,
}

impl Default for TreeGrowthManager {
    fn default() -> Self {
        Self::new(42)
    }
}

impl TreeGrowthManager {
    pub fn new(seed: i32) -> Self {
        Self {
            saplings: Vec::new(),
            dirty_chunks: HashSet::new(),
            world_seed: seed,
        }
    }

    pub fn pending_sapling_count(&self) -> usize {
        self.saplings.len()
    }

    pub fn has_pending_growth(&self) -> bool {
        !self.saplings.is_empty()
    }

    pub fn add_sapling(&mut self, wx: i32, wy: i32, wz: i32) {
        let mut shared = Rng::new(std::time::SystemTime::now()
            .duration_since(std::time::UNIX_EPOCH)
            .map(|d| d.subsec_nanos() as i32)
            .unwrap_or(12345));
        self.saplings.push(SaplingData {
            position: Vector3Int::new(wx, wy, wz),
            stage: GrowthStage::GrowingTrunk,
            target_height: shared.next_range(MIN_TRUNK_HEIGHT, MAX_TRUNK_HEIGHT + 1),
            current_height: 0,
            grow_timer: 0.0,
            target_branches: shared.next_range(2, DEFAULT_BRANCH_COUNT + 1),
            max_branch_length: shared.next_range(2, DEFAULT_BRANCH_LENGTH + 1),
            leaf_positions: Vec::new(),
            branch_positions: Vec::new(),
            active_branch_tips: Vec::new(),
            leaves_grown: 0,
            rng: Rng::new(shared.next(i32::MAX)),
        });
    }

    /// Полное мгновенное выращивание дерева прямо в чанке (генерация мира).
    pub fn instant_grow_tree(&self, wx: i32, wy: i32, wz: i32, chunk: &mut Chunk) {
        let tree_seed =
            self.world_seed ^ (wx.wrapping_mul(73856093)) ^ (wy.wrapping_mul(19349669)) ^ (wz.wrapping_mul(83492791));
        let mut rng = Rng::new(tree_seed);
        let target_height = rng.next_range(MIN_TRUNK_HEIGHT, MAX_TRUNK_HEIGHT + 1);
        let target_branches = rng.next_range(2, DEFAULT_BRANCH_COUNT + 1);
        let max_branch_length = rng.next_range(2, DEFAULT_BRANCH_LENGTH + 1);

        Self::grow_roots_instant(wx, wy, wz, chunk, &mut rng);
        Self::grow_trunk_instant(wx, wy, wz, target_height, chunk);
        Self::grow_branches_instant(
            wx,
            wy,
            wz,
            target_height,
            target_branches,
            max_branch_length,
            chunk,
            &mut rng,
            self.world_seed,
        );
    }

    fn grow_roots_instant(wx: i32, wy: i32, wz: i32, chunk: &mut Chunk, rng: &mut Rng) {
        let root_len = rng.next_range(2, 4);
        let mut root_dirs = BRANCH_DIRECTIONS;
        let root_count = weighted_root_count(rng);

        for i in 0..root_count {
            let j = rng.next_range(i, root_dirs.len() as i32);
            root_dirs.swap(i as usize, j as usize);
        }

        for i in 0..root_count {
            let dir = root_dirs[i as usize];
            let mut rx = wx;
            let mut ry = wy;
            let mut rz = wz;

            let mut last_dropped = false;

            for s in 0..root_len {
                rx += dir.0;
                rz += dir.1;
                last_dropped = false;

                if get_chunk_block(chunk, rx, ry, rz) == BlockId::Air {
                    let root_block = get_root_block(s + 1);
                    set_chunk_block(chunk, rx, ry, rz, root_block);

                    // Останавливаемся на нижней/боковой границе чанка: за её
                    // пределами get_chunk_block возвращает Air, и цикл был бы
                    // бесконечным (зависание воркера, держащего lock tree_growth).
                    let chunk_min_x = chunk.chunk_coord.x * Chunk::SIZE;
                    let chunk_min_y = chunk.chunk_coord.y * Chunk::SIZE;
                    let chunk_min_z = chunk.chunk_coord.z * Chunk::SIZE;
                    let chunk_max_x = chunk_min_x + Chunk::SIZE;
                    let chunk_max_z = chunk_min_z + Chunk::SIZE;
                    while rx >= chunk_min_x
                        && rx < chunk_max_x
                        && rz >= chunk_min_z
                        && rz < chunk_max_z
                        && ry > chunk_min_y
                        && get_chunk_block(chunk, rx, ry - 1, rz) == BlockId::Air
                    {
                        ry -= 1;
                        last_dropped = true;
                        set_chunk_block(chunk, rx, ry, rz, root_block);
                    }
                }
            }

            if last_dropped {
                rx += dir.0;
                rz += dir.1;

                if get_chunk_block(chunk, rx, ry, rz) == BlockId::Air {
                    let root_block = get_root_block(root_len + 1);
                    set_chunk_block(chunk, rx, ry, rz, root_block);
                }
            }
        }
    }

    fn grow_trunk_instant(wx: i32, wy: i32, wz: i32, target_height: i32, chunk: &mut Chunk) {
        for h in 1..=target_height {
            let y = wy + h - 1;
            if get_chunk_block(chunk, wx, y, wz) == BlockId::Air {
                set_chunk_block(chunk, wx, y, wz, get_trunk_block(h, target_height));
            }
        }
    }

    #[allow(clippy::too_many_arguments)]
    fn grow_branches_instant(
        wx: i32,
        wy: i32,
        wz: i32,
        target_height: i32,
        target_branches: i32,
        max_branch_length: i32,
        chunk: &mut Chunk,
        rng: &mut Rng,
        world_seed: i32,
    ) {
        let mut branch_positions: Vec<Vector3Int> = Vec::new();
        let mut active_tips: Vec<BranchTip> = Vec::new();
        let top_y = wy + target_height - 1;
        let _lowest_branch_y = top_y;

        let branch_zone_bottom = wy + 3;
        let branch_zone_top = top_y - 1;
        let total_range = branch_zone_top - branch_zone_bottom + 1;
        let max_fit_branches = std::cmp::max(1, (total_range + 1) / 2);
        let actual_branches = std::cmp::min(target_branches, max_fit_branches);
        let segment_size = total_range / std::cmp::max(1, actual_branches);

        let mut branch_ys = vec![0i32; actual_branches as usize];
        for i in 0..actual_branches {
            let seg_start = std::cmp::min(branch_zone_bottom + i * segment_size, branch_zone_top);
            let mut seg_end = std::cmp::min(seg_start + segment_size, branch_zone_top + 1);
            if seg_end <= seg_start {
                seg_end = seg_start + 1;
            }

            let mut branch_y = rng.next_range(seg_start, seg_end);

            let min_gap = 2;
            for j in 0..i {
                if (branch_y - branch_ys[j as usize]).abs() < min_gap {
                    let need_above = branch_ys[j as usize] + min_gap;
                    let need_below = branch_ys[j as usize] - min_gap;
                    let push_up = if need_above >= seg_start && need_above <= branch_zone_top {
                        Some(need_above)
                    } else {
                        None
                    };
                    let push_down = if need_below >= seg_start && need_below <= branch_zone_top {
                        Some(need_below)
                    } else {
                        None
                    };

                    match (push_up, push_down) {
                        (Some(up), Some(down)) => {
                            branch_y = if rng.next(2) == 0 { up } else { down };
                        }
                        (Some(up), None) => branch_y = up,
                        (None, Some(down)) => branch_y = down,
                        (None, None) => {}
                    }
                    break;
                }
            }

            branch_ys[i as usize] = branch_y;
        }
        let target_branches = actual_branches;

        for i in 0..target_branches {
            let dir = BRANCH_DIRECTIONS[rng.next(BRANCH_DIRECTIONS.len() as i32) as usize];
            let branch_y = branch_ys[i as usize];
            let height_from_base = branch_y - wy + 1;
            let max_thick_idx = get_max_branch_thickness_index(height_from_base, target_height);

            let height_ratio = (branch_y - wy) as f32 / target_height as f32;
            let scaled_len =
                std::cmp::max(1, (max_branch_length as f32 * (1.5 - height_ratio)) as i32);
            let branch_len = rng.next_range(1, scaled_len + 2);

            active_tips.push(BranchTip {
                position: Vector3Int::new(wx, branch_y, wz),
                remaining_length: branch_len,
                thickness_index: max_thick_idx,
                dx: dir.0,
                dz: dir.1,
                dy: 0,
            });
        }

        while !active_tips.is_empty() {
            let tip_idx = rng.next(active_tips.len() as i32) as usize;
            let mut tip = active_tips[tip_idx];

            let nx = tip.position.x + tip.dx;
            let ny = tip.position.y + tip.dy;
            let nz = tip.position.z + tip.dz;

            let existing = get_chunk_block(chunk, nx, ny, nz);
            if existing == BlockId::Air || existing == BlockId::Leaves {
                let branch_block = get_branch_block(tip.thickness_index + 1);
                set_chunk_block(chunk, nx, ny, nz, branch_block);
                branch_positions.push(Vector3Int::new(nx, ny, nz));
            }

            tip.position = Vector3Int::new(nx, ny, nz);
            tip.remaining_length -= 1;
            tip.thickness_index =
                std::cmp::min(tip.thickness_index + 1, BRANCH_BLOCKS_BY_THICKNESS.len() as i32 - 1);

            if tip.remaining_length > 0
                && rng.next_double() < FORK_CHANCE
                && tip.remaining_length >= MIN_FORK_LENGTH
            {
                let new_dir = pick_fork_direction(tip.dx, tip.dz, rng);
                let fork_len = tip.remaining_length / 2;
                tip.remaining_length -= fork_len;

                active_tips.push(BranchTip {
                    position: tip.position,
                    remaining_length: fork_len,
                    thickness_index: tip.thickness_index,
                    dx: new_dir.0,
                    dz: new_dir.1,
                    dy: tip.dy,
                });
            }

            if tip.remaining_length <= 0 {
                active_tips.remove(tip_idx);
            } else {
                active_tips[tip_idx] = tip;
            }
        }

        Self::grow_leaves_instant(wx, wy, wz, target_height, &branch_positions, chunk, world_seed);
    }

    fn grow_leaves_instant(
        wx: i32,
        wy: i32,
        wz: i32,
        target_height: i32,
        branch_positions: &[Vector3Int],
        chunk: &mut Chunk,
        world_seed: i32,
    ) {
        let top_y = wy + target_height - 1;
        let seed_x = wx.wrapping_mul(73856093);
        let _seed_z = wz.wrapping_mul(19349663);

        for bp in branch_positions {
            let branch_seed = seed_x
                ^ bp.x.wrapping_mul(83492791)
                ^ bp.z.wrapping_mul(2654435761u32 as i32);
            let mut branch_rng = Rng::new(branch_seed);
            let radius = branch_rng.next_range(LEAF_RADIUS - 1, LEAF_RADIUS + 2);
            let radius_f = radius as f64 + 0.5;
            let r_sq = radius_f * radius_f;

            for dy in -radius..=radius + 1 {
                for dx in -radius..=radius {
                    for dz in -radius..=radius {
                        let dist_sq =
                            (dx * dx + dz * dz) as f64 + (dy * dy) as f64 * 1.2;
                        if dist_sq > r_sq {
                            continue;
                        }

                        let lx = bp.x + dx;
                        let ly = bp.y + dy;
                        let lz = bp.z + dz;

                        if get_chunk_block(chunk, lx, ly, lz) != BlockId::Air {
                            continue;
                        }

                        if is_near_tree_wood_instant(chunk, lx, ly, lz) {
                            set_chunk_block(chunk, lx, ly, lz, BlockId::Leaves);
                        } else {
                            let edge_factor = dist_sq / r_sq;
                            let threshold = LEAF_DENSITY_THRESHOLD + edge_factor * 0.1;
                            if should_place_leaf(lx, ly, lz, world_seed, threshold) {
                                set_chunk_block(chunk, lx, ly, lz, BlockId::Leaves);
                            }
                        }
                    }
                }
            }
        }

        for dy in -1..=LEAF_RADIUS + 2 {
            let y = top_y + dy;
            let radius = if dy <= 0 {
                LEAF_RADIUS + 2
            } else if dy == 1 {
                LEAF_RADIUS + 1
            } else {
                LEAF_RADIUS
            };

            let radius_f = radius as f64 + 0.5;
            let r_sq = radius_f * radius_f;

            for dx in -radius..=radius {
                for dz in -radius..=radius {
                    let dist_sq = (dx * dx + dz * dz) as f64;
                    if dist_sq > r_sq {
                        continue;
                    }

                    let lx = wx + dx;
                    let lz = wz + dz;

                    if get_chunk_block(chunk, lx, y, lz) != BlockId::Air {
                        continue;
                    }

                    if is_near_tree_wood_instant(chunk, lx, y, lz) {
                        set_chunk_block(chunk, lx, y, lz, BlockId::Leaves);
                    } else {
                        let edge_factor = dist_sq / r_sq;
                        let threshold = CROWN_DENSITY_THRESHOLD + edge_factor * 0.12;
                        if should_place_leaf(lx, y, lz, world_seed, threshold) {
                            set_chunk_block(chunk, lx, y, lz, BlockId::Leaves);
                        }
                    }
                }
            }
        }
    }

    /// Тик роста саженцев. `get_block`/`set_block` — доступ к миру.
    /// Возвращает true, если были изменены блоки (грязные чанки).
    pub fn update<G, S>(
        &mut self,
        delta_time: f32,
        get_block: &mut G,
        set_block: &mut S,
        player_pos: Vec3,
        simulation_distance: i32,
    ) -> bool
    where
        G: FnMut(i32, i32, i32) -> BlockId,
        S: FnMut(i32, i32, i32, BlockId),
    {
        self.dirty_chunks.clear();

        let sim_sq = simulation_distance * simulation_distance;
        let player_chunk = Vector3Int::new(
            (player_pos.x / Chunk::SIZE as f32).floor() as i32,
            (player_pos.y / Chunk::SIZE as f32).floor() as i32,
            (player_pos.z / Chunk::SIZE as f32).floor() as i32,
        );

        for i in (0..self.saplings.len()).rev() {
            let mut sapling = self.saplings.remove(i);

            if sapling.current_height == 0
                && get_block(sapling.position.x, sapling.position.y, sapling.position.z)
                    != BlockId::Sapling
            {
                continue;
            }

            let sapling_chunk = Vector3Int::new(
                (sapling.position.x as f32 / Chunk::SIZE as f32).floor() as i32,
                (sapling.position.y as f32 / Chunk::SIZE as f32).floor() as i32,
                (sapling.position.z as f32 / Chunk::SIZE as f32).floor() as i32,
            );

            let dx = sapling_chunk.x - player_chunk.x;
            let dz = sapling_chunk.z - player_chunk.z;
            if dx * dx + dz * dz > sim_sq {
                self.saplings.insert(i, sapling);
                continue;
            }

            sapling.grow_timer += delta_time;

            match sapling.stage {
                GrowthStage::GrowingTrunk => {
                    Self::update_trunk(&mut sapling, get_block, set_block, &mut self.dirty_chunks);
                }
                GrowthStage::GrowingBranches => {
                    Self::update_branches(
                        &mut sapling,
                        get_block,
                        set_block,
                        &mut self.dirty_chunks,
                        self.world_seed,
                    );
                }
                GrowthStage::GrowingLeaves => {
                    Self::update_leaves(&mut sapling, get_block, set_block, &mut self.dirty_chunks);
                }
                GrowthStage::Complete => continue,
            }

            if sapling.stage != GrowthStage::Complete {
                self.saplings.insert(i, sapling);
            }
        }

        !self.dirty_chunks.is_empty()
    }

    pub fn get_dirty_chunks(&self) -> &HashSet<Vector3Int> {
        &self.dirty_chunks
    }

    fn update_trunk<G, S>(
        sapling: &mut SaplingData,
        get_block: &mut G,
        set_block: &mut S,
        dirty: &mut HashSet<Vector3Int>,
    ) where
        G: FnMut(i32, i32, i32) -> BlockId,
        S: FnMut(i32, i32, i32, BlockId),
    {
        if sapling.grow_timer < TRUNK_GROW_INTERVAL {
            return;
        }
        sapling.grow_timer = 0.0;

        let wx = sapling.position.x;
        let wy = sapling.position.y;
        let wz = sapling.position.z;

        if sapling.current_height == 0 {
            grow_roots(wx, wy, wz, get_block, set_block, dirty);

            set_block(wx, wy, wz, get_trunk_block(1, sapling.target_height));
            mark_chunk_dirty(wx, wy, wz, dirty);

            sapling.current_height = 1;
        } else {
            let next_height = sapling.current_height + 1;
            let y = wy + next_height - 1;

            if get_block(wx, y, wz) == BlockId::Air {
                set_block(wx, y, wz, get_trunk_block(next_height, sapling.target_height));
                mark_chunk_dirty(wx, y, wz, dirty);
            }

            sapling.current_height = next_height;
        }

        if sapling.current_height >= sapling.target_height {
            sapling.stage = GrowthStage::GrowingBranches;
            sapling.grow_timer = 0.0;
        }
    }

    fn update_branches<G, S>(
        sapling: &mut SaplingData,
        get_block: &mut G,
        set_block: &mut S,
        dirty: &mut HashSet<Vector3Int>,
        world_seed: i32,
    ) where
        G: FnMut(i32, i32, i32) -> BlockId,
        S: FnMut(i32, i32, i32, BlockId),
    {
        if sapling.grow_timer < BRANCH_GROW_INTERVAL {
            return;
        }
        sapling.grow_timer = 0.0;

        let wx = sapling.position.x;
        let wy = sapling.position.y;
        let wz = sapling.position.z;
        let top_y = wy + sapling.target_height - 1;

        if sapling.active_branch_tips.is_empty() {
            let branch_zone_bottom = wy + 3;
            let branch_zone_top = top_y - 1;
            let total_range = branch_zone_top - branch_zone_bottom + 1;
            let max_fit_branches = std::cmp::max(1, (total_range + 1) / 2);
            let actual_branches = std::cmp::min(sapling.target_branches, max_fit_branches);
            let segment_size = total_range / std::cmp::max(1, actual_branches);

            let mut branch_ys = vec![0i32; actual_branches as usize];
            for i in 0..actual_branches {
                let seg_start = std::cmp::min(branch_zone_bottom + i * segment_size, branch_zone_top);
                let mut seg_end = std::cmp::min(seg_start + segment_size, branch_zone_top + 1);
                if seg_end <= seg_start {
                    seg_end = seg_start + 1;
                }

                let mut branch_y = sapling.rng.next_range(seg_start, seg_end);

                let min_gap = 2;
                for j in 0..i {
                    if (branch_y - branch_ys[j as usize]).abs() < min_gap {
                        let need_above = branch_ys[j as usize] + min_gap;
                        let need_below = branch_ys[j as usize] - min_gap;
                        let push_up = if need_above >= seg_start && need_above <= branch_zone_top {
                            Some(need_above)
                        } else {
                            None
                        };
                        let push_down = if need_below >= seg_start && need_below <= branch_zone_top {
                            Some(need_below)
                        } else {
                            None
                        };

                        match (push_up, push_down) {
                            (Some(up), Some(down)) => {
                                branch_y = if sapling.rng.next(2) == 0 { up } else { down };
                            }
                            (Some(up), None) => branch_y = up,
                            (None, Some(down)) => branch_y = down,
                            (None, None) => {}
                        }
                        break;
                    }
                }

                branch_ys[i as usize] = branch_y;

                let dir = BRANCH_DIRECTIONS[sapling.rng.next(BRANCH_DIRECTIONS.len() as i32) as usize];
                let height_from_base = branch_y - wy + 1;
                let max_thick_idx =
                    get_max_branch_thickness_index(height_from_base, sapling.target_height);

                let height_ratio = (branch_y - wy) as f32 / sapling.target_height as f32;
                let scaled_len = std::cmp::max(
                    1,
                    (sapling.max_branch_length as f32 * (1.5 - height_ratio)) as i32,
                );
                let branch_len = sapling.rng.next_range(1, scaled_len + 2);

                sapling.active_branch_tips.push(BranchTip {
                    position: Vector3Int::new(wx, branch_y, wz),
                    remaining_length: branch_len,
                    thickness_index: max_thick_idx,
                    dx: dir.0,
                    dz: dir.1,
                    dy: 0,
                });
            }
        }

        if sapling.active_branch_tips.is_empty() {
            return;
        }

        let tip_idx = sapling.rng.next(sapling.active_branch_tips.len() as i32) as usize;
        let mut tip = sapling.active_branch_tips[tip_idx];

        let nx = tip.position.x + tip.dx;
        let ny = tip.position.y + tip.dy;
        let nz = tip.position.z + tip.dz;

        let existing = get_block(nx, ny, nz);
        if existing == BlockId::Air || existing == BlockId::Leaves {
            let branch_block = get_branch_block(tip.thickness_index + 1);
            set_block(nx, ny, nz, branch_block);
            mark_chunk_dirty(nx, ny, nz, dirty);
            sapling.branch_positions.push(Vector3Int::new(nx, ny, nz));
        }

        tip.position = Vector3Int::new(nx, ny, nz);
        tip.remaining_length -= 1;
        tip.thickness_index = std::cmp::min(
            tip.thickness_index + 1,
            BRANCH_BLOCKS_BY_THICKNESS.len() as i32 - 1,
        );

        if tip.remaining_length > 0
            && sapling.rng.next_double() < FORK_CHANCE
            && tip.remaining_length >= MIN_FORK_LENGTH
        {
            let new_dir = pick_fork_direction(tip.dx, tip.dz, &mut sapling.rng);
            let fork_len = tip.remaining_length / 2;
            tip.remaining_length -= fork_len;

            sapling.active_branch_tips.push(BranchTip {
                position: tip.position,
                remaining_length: fork_len,
                thickness_index: tip.thickness_index,
                dx: new_dir.0,
                dz: new_dir.1,
                dy: tip.dy,
            });
        }

        if tip.remaining_length <= 0 {
            sapling.active_branch_tips.remove(tip_idx);
        } else {
            sapling.active_branch_tips[tip_idx] = tip;
        }

        if sapling.active_branch_tips.is_empty() {
            let positions = Self::compute_leaf_positions(sapling, get_block, world_seed);
            sapling.leaf_positions = positions;
            sapling.leaves_grown = 0;
            sapling.stage = GrowthStage::GrowingLeaves;
            sapling.grow_timer = 0.0;
        }
    }

    fn update_leaves<G, S>(
        sapling: &mut SaplingData,
        get_block: &mut G,
        set_block: &mut S,
        dirty: &mut HashSet<Vector3Int>,
    ) where
        G: FnMut(i32, i32, i32) -> BlockId,
        S: FnMut(i32, i32, i32, BlockId),
    {
        if sapling.grow_timer < LEAF_GROW_INTERVAL {
            return;
        }
        sapling.grow_timer = 0.0;

        let mut placed = 0;
        while sapling.leaves_grown < sapling.leaf_positions.len() && placed < LEAVES_PER_TICK {
            let pos = sapling.leaf_positions[sapling.leaves_grown];
            if get_block(pos.x, pos.y, pos.z) == BlockId::Air {
                set_block(pos.x, pos.y, pos.z, BlockId::Leaves);
                mark_chunk_dirty(pos.x, pos.y, pos.z, dirty);
            }
            sapling.leaves_grown += 1;
            placed += 1;
        }

        if sapling.leaves_grown >= sapling.leaf_positions.len() {
            sapling.stage = GrowthStage::Complete;
        }
    }

    fn compute_leaf_positions<G>(
        sapling: &SaplingData,
        get_block: &mut G,
        world_seed: i32,
    ) -> Vec<Vector3Int>
    where
        G: FnMut(i32, i32, i32) -> BlockId,
    {
        let mut positions = Vec::new();
        let wx = sapling.position.x;
        let wy = sapling.position.y;
        let wz = sapling.position.z;
        let seed_x = wx.wrapping_mul(73856093);
        let _seed_z = wz.wrapping_mul(19349663);

        for bp in &sapling.branch_positions {
            let branch_seed = seed_x
                ^ bp.x.wrapping_mul(83492791)
                ^ bp.z.wrapping_mul(2654435761u32 as i32);
            let mut branch_rng = Rng::new(branch_seed);
            let radius = branch_rng.next_range(LEAF_RADIUS - 1, LEAF_RADIUS + 2);
            let radius_f = radius as f64 + 0.5;
            let r_sq = radius_f * radius_f;

            for dy in -radius..=radius + 1 {
                for dx in -radius..=radius {
                    for dz in -radius..=radius {
                        let dist_sq = (dx * dx + dz * dz) as f64 + (dy * dy) as f64 * 1.2;
                        if dist_sq > r_sq {
                            continue;
                        }

                        let lx = bp.x + dx;
                        let ly = bp.y + dy;
                        let lz = bp.z + dz;

                        if get_block(lx, ly, lz) != BlockId::Air {
                            continue;
                        }

                        if is_near_tree_wood(get_block, lx, ly, lz) {
                            positions.push(Vector3Int::new(lx, ly, lz));
                        } else {
                            let edge_factor = dist_sq / r_sq;
                            let threshold = LEAF_DENSITY_THRESHOLD + edge_factor * 0.1;
                            if should_place_leaf(lx, ly, lz, world_seed, threshold) {
                                positions.push(Vector3Int::new(lx, ly, lz));
                            }
                        }
                    }
                }
            }
        }

        let top_y = wy + sapling.target_height - 1;

        for dy in -1..=LEAF_RADIUS + 2 {
            let y = top_y + dy;
            let radius = if dy <= 0 {
                LEAF_RADIUS + 2
            } else if dy == 1 {
                LEAF_RADIUS + 1
            } else {
                LEAF_RADIUS
            };

            let radius_f = radius as f64 + 0.5;
            let r_sq = radius_f * radius_f;

            for dx in -radius..=radius {
                for dz in -radius..=radius {
                    let dist_sq = (dx * dx + dz * dz) as f64;
                    if dist_sq > r_sq {
                        continue;
                    }

                    let lx = wx + dx;
                    let lz = wz + dz;

                    if get_block(lx, y, lz) != BlockId::Air {
                        continue;
                    }

                    if is_near_tree_wood(get_block, lx, y, lz) {
                        positions.push(Vector3Int::new(lx, y, lz));
                    } else {
                        let edge_factor = dist_sq / r_sq;
                        let threshold = CROWN_DENSITY_THRESHOLD + edge_factor * 0.12;
                        if should_place_leaf(lx, y, lz, world_seed, threshold) {
                            positions.push(Vector3Int::new(lx, y, lz));
                        }
                    }
                }
            }
        }

        positions
    }
}

// ---------- свободные функции ----------

fn should_place_leaf(x: i32, y: i32, z: i32, _seed: i32, density_threshold: f64) -> bool {
    let n = octave_noise(
        x as f64 * LEAF_NOISE_SCALE,
        y as f64 * LEAF_NOISE_SCALE,
        z as f64 * LEAF_NOISE_SCALE,
        2,
        0.5,
        2.0,
    );
    n.abs() > density_threshold
}

fn is_near_tree_wood_instant(chunk: &Chunk, x: i32, y: i32, z: i32) -> bool {
    for bx in -1..=1 {
        for by in -1..=1 {
            for bz in -1..=1 {
                if bx == 0 && by == 0 && bz == 0 {
                    continue;
                }
                let nb = get_chunk_block(chunk, x + bx, y + by, z + bz);
                if BlockClassifier::is_tree_wood(nb) {
                    return true;
                }
            }
        }
    }
    false
}

fn get_chunk_block(chunk: &Chunk, wx: i32, wy: i32, wz: i32) -> BlockId {
    let coord = chunk.chunk_coord;
    let lx = wx - coord.x * Chunk::SIZE;
    let ly = wy - coord.y * Chunk::SIZE;
    let lz = wz - coord.z * Chunk::SIZE;

    if !(0..Chunk::SIZE).contains(&lx)
        || !(0..Chunk::SIZE).contains(&ly)
        || !(0..Chunk::SIZE).contains(&lz)
    {
        return BlockId::Air;
    }

    chunk.get_voxel(lx, ly, lz)
}

fn set_chunk_block(chunk: &mut Chunk, wx: i32, wy: i32, wz: i32, block: BlockId) {
    let coord = chunk.chunk_coord;
    let lx = wx - coord.x * Chunk::SIZE;
    let ly = wy - coord.y * Chunk::SIZE;
    let lz = wz - coord.z * Chunk::SIZE;

    if !(0..Chunk::SIZE).contains(&lx)
        || !(0..Chunk::SIZE).contains(&ly)
        || !(0..Chunk::SIZE).contains(&lz)
    {
        return;
    }

    chunk.set_voxel(lx, ly, lz, block);
}

fn grow_roots<G, S>(
    wx: i32,
    wy: i32,
    wz: i32,
    get_block: &mut G,
    set_block: &mut S,
    dirty: &mut HashSet<Vector3Int>,
) where
    G: FnMut(i32, i32, i32) -> BlockId,
    S: FnMut(i32, i32, i32, BlockId),
{
    let mut shared = Rng::new(std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .map(|d| d.subsec_nanos() as i32)
        .unwrap_or(777));
    let root_len = shared.next_range(2, 4);
    let mut root_dirs = BRANCH_DIRECTIONS;

    let root_count = weighted_root_count(&mut shared);

    for i in 0..root_count {
        let j = shared.next_range(i, root_dirs.len() as i32);
        root_dirs.swap(i as usize, j as usize);
    }

    for i in 0..root_count {
        let dir = root_dirs[i as usize];
        let mut rx = wx;
        let mut ry = wy;
        let mut rz = wz;

        let mut last_dropped = false;

        for s in 0..root_len {
            rx += dir.0;
            rz += dir.1;
            last_dropped = false;

            if get_block(rx, ry, rz) == BlockId::Air {
                let root_block = get_root_block(s + 1);
                set_block(rx, ry, rz, root_block);
                mark_chunk_dirty(rx, ry, rz, dirty);

                // Не спускаемся ниже нижней границы мира: get_block ниже
                // возвращает Air, и цикл никогда не завершится.
                let min_world_y = super::MIN_CHUNK_Y * Chunk::SIZE;
                while ry > min_world_y && get_block(rx, ry - 1, rz) == BlockId::Air {
                    ry -= 1;
                    last_dropped = true;
                    set_block(rx, ry, rz, root_block);
                    mark_chunk_dirty(rx, ry, rz, dirty);
                }
            }
        }

        if last_dropped {
            rx += dir.0;
            rz += dir.1;

            if get_block(rx, ry, rz) == BlockId::Air {
                let root_block = get_root_block(root_len + 1);
                set_block(rx, ry, rz, root_block);
                mark_chunk_dirty(rx, ry, rz, dirty);
            }
        }
    }
}

fn weighted_root_count(rng: &mut Rng) -> i32 {
    let roll = rng.next(31);
    if roll < 16 {
        0
    } else if roll < 24 {
        1
    } else if roll < 28 {
        2
    } else if roll < 30 {
        3
    } else {
        4
    }
}

fn pick_fork_direction(cur_dx: i32, cur_dz: i32, rng: &mut Rng) -> (i32, i32) {
    let candidates: Vec<(i32, i32)> = BRANCH_DIRECTIONS
        .iter()
        .copied()
        .filter(|&(dx, dz)| dx != cur_dx || dz != cur_dz)
        .collect();
    candidates[rng.next(candidates.len() as i32) as usize]
}

fn is_near_tree_wood<G>(get_block: &mut G, x: i32, y: i32, z: i32) -> bool
where
    G: FnMut(i32, i32, i32) -> BlockId,
{
    for bx in -1..=1 {
        for by in -1..=1 {
            for bz in -1..=1 {
                if bx == 0 && by == 0 && bz == 0 {
                    continue;
                }
                let nb = get_block(x + bx, y + by, z + bz);
                if BlockClassifier::is_tree_wood(nb) {
                    return true;
                }
            }
        }
    }
    false
}

fn get_trunk_taper_step(target_height: i32) -> i32 {
    if target_height <= 9 {
        1
    } else if target_height <= 11 {
        2
    } else {
        3
    }
}

fn get_trunk_block(height_from_base: i32, target_height: i32) -> BlockId {
    let step = get_trunk_taper_step(target_height);
    let idx = std::cmp::min(
        (height_from_base - 1) / step,
        TRUNK_BLOCKS_BY_HEIGHT.len() as i32 - 1,
    );
    TRUNK_BLOCKS_BY_HEIGHT[idx as usize]
}

fn get_max_branch_thickness_index(height_from_base: i32, target_height: i32) -> i32 {
    let step = get_trunk_taper_step(target_height);
    let trunk_idx = std::cmp::min(
        (height_from_base - 1) / step,
        TRUNK_THICKNESS_BY_INDEX.len() as i32 - 1,
    );
    let trunk_thickness = TRUNK_THICKNESS_BY_INDEX[trunk_idx as usize];

    for (i, &thickness) in BRANCH_THICKNESS_BY_INDEX.iter().enumerate() {
        if thickness <= trunk_thickness {
            return i as i32;
        }
    }
    BRANCH_THICKNESS_BY_INDEX.len() as i32 - 1
}

fn get_branch_block(distance_from_trunk: i32) -> BlockId {
    let idx = std::cmp::min(distance_from_trunk, BRANCH_BLOCKS_BY_THICKNESS.len() as i32 - 1);
    BRANCH_BLOCKS_BY_THICKNESS[idx as usize]
}

fn get_root_block(distance_from_trunk: i32) -> BlockId {
    let idx = std::cmp::min(distance_from_trunk, ROOT_BLOCKS_BY_THICKNESS.len() as i32 - 1);
    ROOT_BLOCKS_BY_THICKNESS[idx as usize]
}

fn mark_chunk_dirty(wx: i32, wy: i32, wz: i32, dirty: &mut HashSet<Vector3Int>) {
    let cx = (wx as f32 / Chunk::SIZE as f32).floor() as i32;
    let cy = (wy as f32 / Chunk::SIZE as f32).floor() as i32;
    let cz = (wz as f32 / Chunk::SIZE as f32).floor() as i32;
    dirty.insert(Vector3Int::new(cx, cy, cz));
}
