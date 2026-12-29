use std::collections::HashSet;

use glam::{Quat, Vec3};

use factoryzation_common::world::{BlockClassifier, BlockId, MeshBuilder};

use super::VoxelWorld;

const INITIAL_ANGULAR_VELOCITY: f32 = 0.3;
const ANGULAR_ACCELERATION: f32 = 2.0;
const GROUND_DELAY: f32 = 2.0;

/// Падающий блок дерева (аналог `FallingBlock` из C#).
#[derive(Clone, Debug)]
pub struct FallingBlock {
    pub position: Vec3,
    pub original_position: Vec3,
    pub rotation: Quat,
    pub block: BlockId,
    pub is_active: bool,
    pub is_leaf: bool,
    /// Связи веток/ствола (грани) — `None` для листвы.
    pub connections: Option<Vec<bool>>,
}

/// Собранные блоки дерева: (x, y, z, id).
type Collected = Vec<(i32, i32, i32, BlockId)>;

/// Анимация падающего дерева: сломанное дерево рассыпается на блоки,
/// которые вращаются вокруг точки излома и падают, а затем исчезают
/// (дропы считает `consume_trunk_drops`).
pub struct FallingTreeManager {
    blocks: Vec<FallingBlock>,
    pending_trunk_drops: i32,

    break_pivot: Vec3,
    fall_direction: Vec3,
    current_angle: f32,
    angular_velocity: f32,
    speed_factor: f32,
    is_falling: bool,
    is_landed: bool,
    ground_timer: f32,

    active_count: i32,
}

impl Default for FallingTreeManager {
    fn default() -> Self {
        Self::new()
    }
}

impl FallingTreeManager {
    pub fn new() -> Self {
        Self {
            blocks: Vec::new(),
            pending_trunk_drops: 0,
            break_pivot: Vec3::ZERO,
            fall_direction: Vec3::Z,
            current_angle: 0.0,
            angular_velocity: 0.0,
            speed_factor: 1.0,
            is_falling: false,
            is_landed: false,
            ground_timer: 0.0,
            active_count: 0,
        }
    }

    pub fn blocks(&self) -> &[FallingBlock] {
        &self.blocks
    }

    pub fn active_count(&self) -> i32 {
        self.active_count
    }

    pub fn break_pivot(&self) -> Vec3 {
        self.break_pivot
    }

    /// Забрать и обнулить счётчик дропов ствола.
    pub fn consume_trunk_drops(&mut self) -> i32 {
        let pending = self.pending_trunk_drops;
        self.pending_trunk_drops = 0;
        pending
    }

    pub fn trigger_tree_fall(&mut self, wx: i32, wy: i32, wz: i32, world: &VoxelWorld) {
        let broken_block = world.get_block(wx, wy, wz);

        if BlockClassifier::is_root(broken_block) {
            world.set_block(wx, wy, wz, BlockId::Air);
            return;
        }

        if !BlockClassifier::is_tree_wood(broken_block) {
            world.set_block(wx, wy, wz, BlockId::Air);
            return;
        }

        let mut collected: Collected = Vec::new();
        let mut visited: HashSet<(i32, i32, i32)> = HashSet::new();

        Self::collect_tree_blocks_above(wx, wy, wz, world, &mut collected, &mut visited);
        Self::collect_leaves_above(wx, wy, wz, world, &mut collected, &mut visited);

        if collected.len() <= 1 {
            self.pending_trunk_drops = 0;
            world.set_block(wx, wy, wz, BlockId::Air);
            return;
        }

        self.pending_trunk_drops = collected
            .iter()
            .filter(|c| BlockClassifier::is_trunk(c.3))
            .count() as i32;

        // Случайное направление падения в горизонтальной плоскости.
        let mut fall_dir_x = rng_f32() - 0.5;
        let mut fall_dir_z = rng_f32() - 0.5;
        let fall_dir_len = (fall_dir_x * fall_dir_x + fall_dir_z * fall_dir_z).sqrt();
        if fall_dir_len < 0.01 {
            fall_dir_x = 1.0;
            fall_dir_z = 0.0;
        } else {
            fall_dir_x /= fall_dir_len;
            fall_dir_z /= fall_dir_len;
        }

        self.break_pivot = Vec3::new(wx as f32 + 0.5, wy as f32 + 0.5, wz as f32 + 0.5);
        self.fall_direction = Vec3::new(fall_dir_x, 0.0, fall_dir_z);
        self.current_angle = 0.0;
        self.speed_factor = 1.0 / (collected.len() as f32).sqrt();
        self.angular_velocity = INITIAL_ANGULAR_VELOCITY * self.speed_factor;
        self.is_falling = true;
        self.is_landed = false;
        self.ground_timer = 0.0;

        // Связи веток/ствола считаются ДО удаления блоков из мира.
        let connections: Vec<Option<Vec<bool>>> = collected
            .iter()
            .map(|&(bx, by, bz, block_id)| {
                if BlockClassifier::is_branch(block_id) || BlockClassifier::is_trunk(block_id) {
                    Some(
                        MeshBuilder::get_branch_connections(
                            &|x, y, z| world.get_block(x, y, z),
                            bx,
                            by,
                            bz,
                        )
                        .to_vec(),
                    )
                } else {
                    None
                }
            })
            .collect();

        self.blocks.clear();
        for (i, &(bx, by, bz, block_id)) in collected.iter().enumerate() {
            world.set_block(bx, by, bz, BlockId::Air);

            let is_leaf = block_id == BlockId::Leaves;
            let block_pos = Vec3::new(bx as f32 + 0.5, by as f32 + 0.5, bz as f32 + 0.5);

            self.blocks.push(FallingBlock {
                position: block_pos,
                original_position: block_pos,
                rotation: Quat::IDENTITY,
                block: block_id,
                is_active: true,
                is_leaf,
                connections: connections[i].clone(),
            });
        }

        self.active_count = self.blocks.len() as i32;
    }

    fn collect_tree_blocks_above(
        wx: i32,
        wy: i32,
        wz: i32,
        world: &VoxelWorld,
        collected: &mut Collected,
        visited: &mut HashSet<(i32, i32, i32)>,
    ) {
        let mut stack: Vec<(i32, i32, i32)> = Vec::new();
        stack.push((wx, wy, wz));

        while let Some((cx, cy, cz)) = stack.pop() {
            if !visited.insert((cx, cy, cz)) {
                continue;
            }

            if cy < wy {
                continue;
            }

            let id = world.get_block(cx, cy, cz);
            if !BlockClassifier::is_tree_wood(id) || BlockClassifier::is_root(id) {
                continue;
            }

            collected.push((cx, cy, cz, id));

            for dy in 0..=2 {
                let neighbor = world.get_block(cx, cy + dy, cz);
                if BlockClassifier::is_tree_wood(neighbor) && !visited.contains(&(cx, cy + dy, cz)) {
                    stack.push((cx, cy + dy, cz));
                }
            }

            for dx in -1..=1 {
                for dz in -1..=1 {
                    if dx == 0 && dz == 0 {
                        continue;
                    }
                    let neighbor = world.get_block(cx + dx, cy, cz + dz);
                    if BlockClassifier::is_tree_wood(neighbor)
                        && !visited.contains(&(cx + dx, cy, cz + dz))
                    {
                        stack.push((cx + dx, cy, cz + dz));
                    }
                }
            }
        }
    }

    fn collect_leaves_above(
        wx: i32,
        wy: i32,
        wz: i32,
        world: &VoxelWorld,
        collected: &mut Collected,
        visited: &mut HashSet<(i32, i32, i32)>,
    ) {
        let _ = (wx, wy, wz);
        let wood_count = collected.len();
        for i in 0..wood_count {
            let (cx, cy, cz, _) = collected[i];

            for dx in -4..=4 {
                for dy in -3..=8 {
                    for dz in -4..=4 {
                        let bx = cx + dx;
                        let by = cy + dy;
                        let bz = cz + dz;
                        if visited.contains(&(bx, by, bz)) {
                            continue;
                        }

                        let id = world.get_block(bx, by, bz);
                        if id == BlockId::Leaves {
                            collected.push((bx, by, bz, id));
                            visited.insert((bx, by, bz));
                        }
                    }
                }
            }
        }
    }

    pub fn update(&mut self, delta_time: f32, world: &VoxelWorld) {
        if self.is_falling && !self.is_landed && !self.blocks.is_empty() {
            self.angular_velocity += ANGULAR_ACCELERATION * self.speed_factor * delta_time;
            self.current_angle += self.angular_velocity * delta_time;

            let mut angle_capped = false;
            if self.current_angle > std::f32::consts::PI * 0.5 {
                self.current_angle = std::f32::consts::PI * 0.5;
                angle_capped = true;
            }

            let cos = self.current_angle.cos();
            let sin = self.current_angle.sin();

            let axis_x = -self.fall_direction.z;
            let axis_z = self.fall_direction.x;

            for block in self.blocks.iter_mut() {
                if !block.is_active {
                    continue;
                }

                let offset = block.original_position - self.break_pivot;

                let k_dot_v = axis_x * offset.x + axis_z * offset.z;
                let cross_x = -self.fall_direction.x * offset.y;
                let cross_y = self.fall_direction.x * offset.x + self.fall_direction.z * offset.z;
                let cross_z = -self.fall_direction.z * offset.y;

                let rot_x = offset.x * cos + cross_x * sin + axis_x * k_dot_v * (1.0 - cos);
                let rot_y = offset.y * cos + cross_y * sin;
                let rot_z = offset.z * cos + cross_z * sin + axis_z * k_dot_v * (1.0 - cos);

                block.position = self.break_pivot + Vec3::new(rot_x, rot_y, rot_z);
                block.rotation = Quat::from_axis_angle(
                    Vec3::new(-self.fall_direction.z, 0.0, self.fall_direction.x),
                    self.current_angle,
                );
            }

            let mut should_stop = angle_capped;

            if !should_stop {
                for block in self.blocks.iter() {
                    if !block.is_active || block.is_leaf {
                        continue;
                    }

                    let bx = block.position.x.floor() as i32;
                    let by = block.position.y.floor() as i32;
                    let bz = block.position.z.floor() as i32;

                    let cell = world.get_block(bx, by, bz);
                    if cell != BlockId::Air && !BlockClassifier::is_fluid(cell) {
                        should_stop = true;
                        break;
                    }
                }
            }

            if should_stop {
                self.is_landed = true;
                self.ground_timer = 0.0;
            }
        } else if self.is_landed && !self.blocks.is_empty() {
            self.ground_timer += delta_time;
            if self.ground_timer >= GROUND_DELAY {
                for block in self.blocks.iter_mut() {
                    block.is_active = false;
                }
            }
        }

        if self.is_falling {
            let all_done = self.blocks.iter().all(|b| !b.is_active);
            if all_done || self.blocks.is_empty() {
                self.blocks.clear();
                self.is_falling = false;
                self.is_landed = false;
            }
        }

        self.active_count = self.blocks.iter().filter(|b| b.is_active).count() as i32;
    }

    pub fn clear(&mut self) {
        self.blocks.clear();
        self.is_falling = false;
        self.is_landed = false;
        self.active_count = 0;
    }
}

/// Случайное f32 ∈ [0,1) на каждый вызов (не криптографическое).
fn rng_f32() -> f32 {
    use std::sync::atomic::{AtomicU32, Ordering};
    static STATE: AtomicU32 = AtomicU32::new(0x9E3779B9);
    let mut x = STATE.load(Ordering::Relaxed);
    x ^= x << 13;
    x ^= x >> 17;
    x ^= x << 5;
    STATE.store(x, Ordering::Relaxed);
    (x >> 8) as f32 / (1u32 << 24) as f32
}
