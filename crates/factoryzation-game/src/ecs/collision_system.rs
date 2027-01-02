use glam::{Vec2, Vec3};

use factoryzation_common::ecs::components::{
    CMoveInput, CPhysics, CPlayerScale, CPlayerTag, CPosition, CGravity, CParkour, CVelocity,
};
use factoryzation_common::world::hitbox::WedgeShape;
use factoryzation_common::world::{AABB, BlockId, BlockRegistry};

use crate::world::VoxelWorld;

pub const DEFAULT_HEIGHT: f32 = 1.8;
pub const DEFAULT_WIDTH: f32 = 0.6;
pub const CROUCH_HEIGHT: f32 = 1.2;
pub const STEP_HEIGHT: f32 = 0.6;
const CROUCH_EDGE_CHECK_DEPTH: f32 = 0.7;

/// Каркас локальных осей для гравитации: local Y == вверх (-gravity_dir).
fn gravity_frame(gravity_dir: Vec3) -> (Vec3, Vec3, Vec3) {
    let up = (-gravity_dir).normalize();
    let (h0, h1) = if up.x.abs() > 0.5 {
        (Vec3::Y, Vec3::Z)
    } else if up.y.abs() > 0.5 {
        (Vec3::X, Vec3::Z)
    } else {
        (Vec3::X, Vec3::Y)
    };
    (h0, up, h1)
}

/// Тик коллизий локальных игроков (без `CRemotePlayer`): интегрирование в
/// локальном гравитационном фрейме, разрешение столкновений по осям,
/// step-up, «sneak on edge» при приседании.
pub fn update(world: &mut archetypes::World, dt: f32, voxel_world: &VoxelWorld) {
    let mut query = world.query::<(
        &mut CPosition,
        &mut CVelocity,
        &mut CPhysics,
        &mut CMoveInput,
        &mut CParkour,
        &mut CPlayerScale,
        &mut CGravity,
    )>();
    for (_entity, (pos, vel, phys, input, _parkour, scale, gravity)) in query.iter() {
        // Per-entity noclip (наблюдатель): просто интегрируем позицию,
        // игнорируя воксельную коллизию.
        if phys.no_clip {
            pos.value += vel.value * dt;
            phys.is_grounded = false;
            phys.was_crouch_held = input.crouch_held;
            continue;
        }

        let s = scale.value;
        let width = DEFAULT_WIDTH * s;
        let step_height = STEP_HEIGHT * s;

        let (h0, up, h1) = gravity_frame(gravity.dir);

        // Трансформ позиции/скорости в локальное пространство (local Y = вверх).
        let local_pos = Vec3::new(pos.value.dot(h0), pos.value.dot(up), pos.value.dot(h1));
        let local_vel = Vec3::new(vel.value.dot(h0), vel.value.dot(up), vel.value.dot(h1));

        let (local_pos, local_vel) = resolve_local(
            local_pos,
            local_vel,
            phys,
            input,
            voxel_world,
            width,
            step_height,
            dt,
            s,
            h0,
            up,
            h1,
        );

        // Обратно в мировое пространство.
        pos.value = h0 * local_pos.x + up * local_pos.y + h1 * local_pos.z;
        vel.value = h0 * local_vel.x + up * local_vel.y + h1 * local_vel.z;

        phys.was_crouch_held = input.crouch_held;
    }
}

#[allow(clippy::too_many_arguments)]
fn resolve_local(
    pos: Vec3,
    vel: Vec3,
    phys: &mut CPhysics,
    input: &mut CMoveInput,
    voxel_world: &VoxelWorld,
    width: f32,
    step_height: f32,
    dt: f32,
    s: f32,
    h0: Vec3,
    up: Vec3,
    h1: Vec3,
) -> (Vec3, Vec3) {
    let mut pos = pos;
    let mut vel = vel;
    let height = if input.crouch_held {
        CROUCH_HEIGHT
    } else {
        DEFAULT_HEIGHT
    } * s;

    if !input.crouch_held && phys.was_crouch_held {
        let stand_height = DEFAULT_HEIGHT * s;
        let stand_box = get_bounding_box(pos, width, stand_height);
        if has_world_collision(stand_box, voxel_world, h0, up, h1) {
            input.crouch_held = true;
            phys.is_force_crouching = true;
        } else {
            phys.is_force_crouching = false;
        }
    } else if !phys.was_crouch_held {
        phys.is_force_crouching = false;
    }

    let mut was_grounded = phys.is_grounded;

    // Grounded hold: пока на земле без скорости вверх — гасим внизнаправленную
    // скорость и удерживаем grounded. Без этого цикл «падение → пинок
    // `block_top + 0.001` → снова свободное падение» тряслся: при микро-масштабе
    // игрока (/scale set 0.01x) пинок 0.001 — это ~6% отступивания глаз над
    // полом, и цикл (~0.15 c) виден как тряска из-за гравитации.
    // ВАЖНО: гасим скорость ДО вычисления displacement — иначе шаг уже
    // посчитан и позиция продолжает тонуть по 8e-5/кадр до следующего пинка.
    let mut ground_hold = false;
    if was_grounded && vel.y <= 0.0 {
        ground_hold = has_solid_ground(pos, voxel_world, width, h0, up, h1);
        if ground_hold {
            vel.y = 0.0;
        }
    }

    let displacement = vel * dt;
    let max_step = width * 0.9;
    let max_disp = displacement.x.abs().max(displacement.y.abs()).max(displacement.z.abs());
    let mut steps = (max_disp / max_step).ceil() as i32;
    if steps < 1 {
        steps = 1;
    }

    let step_disp = displacement / steps as f32;

    // При приседании на земле не даём уйти с края блока (Minecraft-like
    // «sneak on edge»).
    let block_falling = input.crouch_held && was_grounded && vel.y <= 0.0;

    for _ in 0..steps {
        if block_falling {
            let step_x =
                clamp_move_to_solid_ground(0, pos.x + step_disp.x, pos, voxel_world, width, h0, up, h1);
            pos = Vec3::new(step_x, pos.y, pos.z);
        } else {
            pos = Vec3::new(pos.x + step_disp.x, pos.y, pos.z);
        }
        if !try_step_up(&mut pos, voxel_world, height, width, step_height, was_grounded, h0, up, h1) {
            resolve_axis_collision(&mut pos, &mut vel, phys, voxel_world, 0, height, width, h0, up, h1);
        }

        pos = Vec3::new(pos.x, pos.y + step_disp.y, pos.z);
        phys.is_grounded = false;
        resolve_axis_collision(&mut pos, &mut vel, phys, voxel_world, 1, height, width, h0, up, h1);
        was_grounded = phys.is_grounded;

        if block_falling {
            let step_z =
                clamp_move_to_solid_ground(2, pos.z + step_disp.z, pos, voxel_world, width, h0, up, h1);
            pos = Vec3::new(pos.x, pos.y, step_z);
        } else {
            pos = Vec3::new(pos.x, pos.y, pos.z + step_disp.z);
        }
        if !try_step_up(&mut pos, voxel_world, height, width, step_height, was_grounded, h0, up, h1) {
            resolve_axis_collision(&mut pos, &mut vel, phys, voxel_world, 2, height, width, h0, up, h1);
        }
        was_grounded = phys.is_grounded;
    }

    // Probe подтвердил землю — удерживаем grounded, иначе при нулевой скорости
    // коллизий нет и grounded будет мигать (а значит тряска вернётся).
    if ground_hold {
        phys.is_grounded = true;
    }

    (pos, vel)
}

#[allow(clippy::too_many_arguments)]
fn try_step_up(
    pos: &mut Vec3,
    world: &VoxelWorld,
    height: f32,
    width: f32,
    step_height: f32,
    was_grounded: bool,
    h0: Vec3,
    up: Vec3,
    h1: Vec3,
) -> bool {
    if !was_grounded {
        return false;
    }

    let feet_y = pos.y;
    let step_max = feet_y + step_height;

    let player_box = get_bounding_box(*pos, width, height);
    let (w_min, w_max) = compute_world_bounds(player_box, h0, up, h1);

    let mut best_step_up = feet_y;

    for wx in w_min.x..=w_max.x {
        for wy in w_min.y..=w_max.y {
            for wz in w_min.z..=w_max.z {
                let block_id = world.get_block(wx, wy, wz);
                if !BlockRegistry::has_collision(block_id) {
                    continue;
                }

                let hitbox = BlockRegistry::get_hitbox(block_id);
                let variant = world.get_variant(wx, wy, wz);

                if let Some(shape) = hitbox.get_local_prism(variant) {
                    if !prism_hits_local_box(&shape, wx, wy, wz, &player_box, h0, up, h1) {
                        continue;
                    }
                    // Минимальный подъём, снимающий пересечение с наклонной
                    // гранью клина (скольжение вверх по склону).
                    let hits_at = |lift: f32| -> bool {
                        let shifted = AABB::new(
                            player_box.min + Vec3::new(0.0, lift, 0.0),
                            player_box.max + Vec3::new(0.0, lift, 0.0),
                        );
                        prism_hits_local_box(&shape, wx, wy, wz, &shifted, h0, up, h1)
                    };
                    if hits_at(step_height) {
                        continue;
                    }
                    let mut lo = 0.0f32;
                    let mut hi = step_height;
                    for _ in 0..18 {
                        let mid = (lo + hi) * 0.5;
                        if hits_at(mid) {
                            lo = mid;
                        } else {
                            hi = mid;
                        }
                    }
                    let lift = hi;
                    if lift <= 1e-4 {
                        continue;
                    }
                    let block_top = feet_y + lift;
                    if block_top > step_max {
                        continue;
                    }
                    let lifted_pos = Vec3::new(pos.x, block_top + 0.001, pos.z);
                    let lifted_box = get_bounding_box(lifted_pos, width, height);

                    if has_world_collision(lifted_box, world, h0, up, h1) {
                        continue;
                    }

                    if block_top > best_step_up {
                        best_step_up = block_top;
                    }
                    continue;
                }

                let aabbs = hitbox.get_local_aabbs_world(&|x, y, z| world.get_block(x, y, z), wx, wy, wz, variant);

                for local_aabb in &aabbs {
                    let block_box = world_block_to_local(wx, wy, wz, *local_aabb, h0, up, h1);

                    if !player_box.intersects(&block_box) {
                        continue;
                    }

                    let block_top = block_box.max.y;

                    if block_top <= feet_y || block_top > step_max {
                        continue;
                    }

                    let lifted_pos = Vec3::new(pos.x, block_top + 0.001, pos.z);
                    let lifted_box = get_bounding_box(lifted_pos, width, height);

                    if has_world_collision(lifted_box, world, h0, up, h1) {
                        continue;
                    }

                    if block_top > best_step_up {
                        best_step_up = block_top;
                    }
                }
            }
        }
    }

    if best_step_up > feet_y {
        *pos = Vec3::new(pos.x, best_step_up + 0.001, pos.z);
        return true;
    }

    false
}

fn has_world_collision(local_box: AABB, world: &VoxelWorld, h0: Vec3, up: Vec3, h1: Vec3) -> bool {
    let (w_min, w_max) = compute_world_bounds(local_box, h0, up, h1);

    for wx in w_min.x..=w_max.x {
        for wy in w_min.y..=w_max.y {
            for wz in w_min.z..=w_max.z {
                let block_id = world.get_block(wx, wy, wz);
                if !BlockRegistry::has_collision(block_id) {
                    continue;
                }

                let hitbox = BlockRegistry::get_hitbox(block_id);
                let variant = world.get_variant(wx, wy, wz);

                if let Some(shape) = hitbox.get_local_prism(variant) {
                    if prism_hits_local_box(&shape, wx, wy, wz, &local_box, h0, up, h1) {
                        return true;
                    }
                    continue;
                }

                let aabbs = hitbox.get_local_aabbs_world(&|x, y, z| world.get_block(x, y, z), wx, wy, wz, variant);

                for local_aabb in &aabbs {
                    let block_box = world_block_to_local(wx, wy, wz, *local_aabb, h0, up, h1);
                    if local_box.intersects(&block_box) {
                        return true;
                    }
                }
            }
        }
    }

    false
}

/// Переводит локальную AABB (в осях гравитационного фрейма) в мировую.
fn local_aabb_to_world(local_box: &AABB, h0: Vec3, up: Vec3, h1: Vec3) -> AABB {
    let mut world_min = Vec3::splat(f32::MAX);
    let mut world_max = Vec3::splat(f32::MIN);
    for cx in 0..2 {
        for cy in 0..2 {
            for cz in 0..2 {
                let corner = Vec3::new(
                    if cx == 0 { local_box.min.x } else { local_box.max.x },
                    if cy == 0 { local_box.min.y } else { local_box.max.y },
                    if cz == 0 { local_box.min.z } else { local_box.max.z },
                );
                let world = h0 * corner.x + up * corner.y + h1 * corner.z;
                world_min = world_min.min(world);
                world_max = world_max.max(world);
            }
        }
    }
    AABB::new(world_min, world_max)
}

/// Пересекает ли локальная AABB игрока (в осях гравитационного фрейма)
/// призму клина в блоке `(wx, wy, wz)`.
fn prism_hits_local_box(
    shape: &WedgeShape,
    wx: i32,
    wy: i32,
    wz: i32,
    local_box: &AABB,
    h0: Vec3,
    up: Vec3,
    h1: Vec3,
) -> bool {
    let world_box = local_aabb_to_world(local_box, h0, up, h1);
    let origin = Vec3::new(wx as f32, wy as f32, wz as f32);
    let block_local = AABB::new(world_box.min - origin, world_box.max - origin);
    shape.intersects_aabb(&block_local)
}

/// Разрешение столкновения игрока с клином по одной оси: ищет минимальный
/// сдвиг вдоль оси, снимающий пересечение с призмой.
#[allow(clippy::too_many_arguments)]
fn resolve_prism_collision(
    pos: &mut Vec3,
    vel: &mut Vec3,
    phys: &mut CPhysics,
    shape: &WedgeShape,
    wx: i32,
    wy: i32,
    wz: i32,
    axis: i32,
    height: f32,
    width: f32,
    h0: Vec3,
    up: Vec3,
    h1: Vec3,
) {
    let base_box = get_bounding_box(*pos, width, height);
    let sign = match axis {
        0 => {
            if pos.x > wx as f32 + 0.5 {
                1.0
            } else {
                -1.0
            }
        }
        1 => {
            if vel.y <= 0.0 {
                1.0
            } else {
                -1.0
            }
        }
        _ => {
            if pos.z > wz as f32 + 0.5 {
                1.0
            } else {
                -1.0
            }
        }
    };
    let hits = |offset: f32| -> bool {
        let mut shifted = base_box;
        match axis {
            0 => {
                shifted.min.x += offset;
                shifted.max.x += offset;
            }
            1 => {
                shifted.min.y += offset;
                shifted.max.y += offset;
            }
            _ => {
                shifted.min.z += offset;
                shifted.max.z += offset;
            }
        }
        prism_hits_local_box(shape, wx, wy, wz, &shifted, h0, up, h1)
    };
    let mut hi = 2.0f32;
    while hits(sign * hi) && hi < 16.0 {
        hi *= 2.0;
    }
    if hits(sign * hi) {
        return;
    }
    let mut lo = 0.0f32;
    for _ in 0..18 {
        let mid = (lo + hi) * 0.5;
        if hits(sign * mid) {
            lo = mid;
        } else {
            hi = mid;
        }
    }
    let delta = hi + 0.001;
    match axis {
        0 => {
            pos.x += sign * delta;
            vel.x = 0.0;
        }
        1 => {
            pos.y += sign * delta;
            if sign > 0.0 {
                phys.is_grounded = true;
            }
            vel.y = 0.0;
        }
        _ => {
            pos.z += sign * delta;
            vel.z = 0.0;
        }
    }
}

#[allow(clippy::too_many_arguments)]
fn resolve_axis_collision(
    pos: &mut Vec3,
    vel: &mut Vec3,
    phys: &mut CPhysics,
    world: &VoxelWorld,
    axis: i32,
    height: f32,
    width: f32,
    h0: Vec3,
    up: Vec3,
    h1: Vec3,
) {
    let player_box = get_bounding_box(*pos, width, height);
    let (w_min, w_max) = compute_world_bounds(player_box, h0, up, h1);

    for wx in w_min.x..=w_max.x {
        for wy in w_min.y..=w_max.y {
            for wz in w_min.z..=w_max.z {
                let block_id = world.get_block(wx, wy, wz);
                if !BlockRegistry::has_collision(block_id) {
                    continue;
                }

                let hitbox = BlockRegistry::get_hitbox(block_id);
                let variant = world.get_variant(wx, wy, wz);

                if let Some(shape) = hitbox.get_local_prism(variant) {
                    let player_box = get_bounding_box(*pos, width, height);
                    if prism_hits_local_box(&shape, wx, wy, wz, &player_box, h0, up, h1) {
                        resolve_prism_collision(
                            pos, vel, phys, &shape, wx, wy, wz, axis, height, width, h0, up, h1,
                        );
                        return;
                    }
                    continue;
                }

                let aabbs = hitbox.get_local_aabbs_world(&|x, y, z| world.get_block(x, y, z), wx, wy, wz, variant);

                for local_aabb in &aabbs {
                    let block_box = world_block_to_local(wx, wy, wz, *local_aabb, h0, up, h1);

                    let player_box = get_bounding_box(*pos, width, height);
                    if !player_box.intersects(&block_box) {
                        continue;
                    }

                    match axis {
                        0 => {
                            let block_center_x = (block_box.min.x + block_box.max.x) * 0.5;
                            if pos.x > block_center_x {
                                *pos = Vec3::new(
                                    block_box.max.x + width * 0.5 + 0.001,
                                    pos.y,
                                    pos.z,
                                );
                            } else {
                                *pos = Vec3::new(
                                    block_box.min.x - width * 0.5 - 0.001,
                                    pos.y,
                                    pos.z,
                                );
                            }
                            vel.x = 0.0;
                            return;
                        }
                        1 => {
                            if vel.y <= 0.0 {
                                *pos = Vec3::new(pos.x, block_box.max.y + 0.001, pos.z);
                                phys.is_grounded = true;
                            } else {
                                *pos = Vec3::new(pos.x, block_box.min.y - height - 0.001, pos.z);
                            }
                            vel.y = 0.0;
                            return;
                        }
                        2 => {
                            let block_center_z = (block_box.min.z + block_box.max.z) * 0.5;
                            if pos.z > block_center_z {
                                *pos = Vec3::new(
                                    pos.x,
                                    pos.y,
                                    block_box.max.z + width * 0.5 + 0.001,
                                );
                            } else {
                                *pos = Vec3::new(
                                    pos.x,
                                    pos.y,
                                    block_box.min.z - width * 0.5 - 0.001,
                                );
                            }
                            vel.z = 0.0;
                            return;
                        }
                        _ => {}
                    }
                }
            }
        }
    }
}

/// Бинарный поиск по одной локальной горизонтальной оси (0 = X, 2 = Z):
/// находит максимально далёкую от `old_pos` координату `end`, где под
/// хитбоксом игрока всё ещё есть хотя бы один блок с коллизией.
#[allow(clippy::too_many_arguments)]
fn clamp_move_to_solid_ground(
    axis: i32,
    end: f32,
    old_pos: Vec3,
    world: &VoxelWorld,
    width: f32,
    h0: Vec3,
    up: Vec3,
    h1: Vec3,
) -> f32 {
    let start = if axis == 0 { old_pos.x } else { old_pos.z };
    if (end - start).abs() < 1e-6 {
        return start;
    }

    // Быстрый выход: если целевая позиция над блоком — можно двигаться.
    let target_pos = if axis == 0 {
        Vec3::new(end, old_pos.y, old_pos.z)
    } else {
        Vec3::new(old_pos.x, old_pos.y, end)
    };
    if has_solid_ground(target_pos, world, width, h0, up, h1) {
        return end;
    }

    // Движение назад к центру (в сторону old) всегда разрешено.
    if has_solid_ground(old_pos, world, width, h0, up, h1) {
        let mut low = start;
        let mut high = end; // low — гарантированно над блоком, high — нет
        for _ in 0..8 {
            let mid = (low + high) * 0.5;
            let probe = if axis == 0 {
                Vec3::new(mid, old_pos.y, old_pos.z)
            } else {
                Vec3::new(old_pos.x, old_pos.y, mid)
            };
            if has_solid_ground(probe, world, width, h0, up, h1) {
                low = mid;
            } else {
                high = mid;
            }
        }
        return low;
    }

    // Игрок уже не над блоком (крайний случай) — не двигаем.
    start
}

/// Есть ли хотя бы один блок с коллизией под хитбоксом игрока (в пределах
/// `CROUCH_EDGE_CHECK_DEPTH` блоков ниже ног).
#[allow(clippy::too_many_arguments)]
fn has_solid_ground(
    local_pos: Vec3,
    world: &VoxelWorld,
    width: f32,
    h0: Vec3,
    up: Vec3,
    h1: Vec3,
) -> bool {
    let half_width = width * 0.5 - 0.001;
    let feet_y = local_pos.y;

    // Четыре угла хитбокса на уровне ног.
    let corners: [Vec2; 4] = [
        Vec2::new(-half_width, -half_width),
        Vec2::new(half_width, -half_width),
        Vec2::new(-half_width, half_width),
        Vec2::new(half_width, half_width),
    ];

    for corner in corners {
        let local_corner = Vec3::new(local_pos.x + corner.x, feet_y, local_pos.z + corner.y);

        // Несколько слоёв вниз от ног.
        let mut y_off = 0.05;
        while y_off <= CROUCH_EDGE_CHECK_DEPTH {
            let probe_local = local_corner - Vec3::new(0.0, y_off, 0.0);
            let probe_world = h0 * probe_local.x + up * probe_local.y + h1 * probe_local.z;

            let wx = probe_world.x.floor() as i32;
            let wy = probe_world.y.floor() as i32;
            let wz = probe_world.z.floor() as i32;

            let block = world.get_block(wx, wy, wz);
            if BlockRegistry::has_collision(block) {
                return true;
            }
            y_off += 0.3;
        }
    }

    false
}

/// Интегрирование позиций без коллизии (для наблюдателя/полного noclip).
pub fn update_no_clip(world: &mut archetypes::World, dt: f32) {
    let mut query = world.query::<(&mut CPosition, &mut CVelocity)>();
    for (_entity, (pos, vel)) in query.iter() {
        pos.value += vel.value * dt;
    }
}

/// Хитбокс игрока: от ног (position) вверх на `height`, по `width` в стороны.
pub fn get_bounding_box(position: Vec3, width: f32, height: f32) -> AABB {
    AABB {
        min: position - Vec3::new(width * 0.5, 0.0, width * 0.5),
        max: position + Vec3::new(width * 0.5, height, width * 0.5),
    }
}

/// Хитбокс игрока с учётом произвольного направления гравитации.
pub fn get_bounding_box_with_gravity(
    position: Vec3,
    width: f32,
    height: f32,
    gravity_dir: Vec3,
) -> AABB {
    let (h0, up, h1) = gravity_frame(gravity_dir);
    let hw = width * 0.5;
    let a = position - h0 * hw - h1 * hw;
    let b = position + h0 * hw + h1 * hw + up * height;
    AABB {
        min: a.min(b),
        max: a.max(b),
    }
}

/// Границы локальной AABB в целочисленных мировых блоках (min включая,
/// max включая).
fn compute_world_bounds(local_box: AABB, h0: Vec3, up: Vec3, h1: Vec3) -> (IVec3, IVec3) {
    let mut world_min = Vec3::splat(f32::MAX);
    let mut world_max = Vec3::splat(f32::MIN);

    for cx in 0..2 {
        for cy in 0..2 {
            for cz in 0..2 {
                let local_corner = Vec3::new(
                    if cx == 0 { local_box.min.x } else { local_box.max.x },
                    if cy == 0 { local_box.min.y } else { local_box.max.y },
                    if cz == 0 { local_box.min.z } else { local_box.max.z },
                );
                let world_corner =
                    h0 * local_corner.x + up * local_corner.y + h1 * local_corner.z;
                world_min = world_min.min(world_corner);
                world_max = world_max.max(world_corner);
            }
        }
    }

    (
        IVec3::new(
            world_min.x.floor() as i32,
            world_min.y.floor() as i32,
            world_min.z.floor() as i32,
        ),
        IVec3::new(
            world_max.x.floor() as i32,
            world_max.y.floor() as i32,
            world_max.z.floor() as i32,
        ),
    )
}

/// Локальная AABB блока в координатах гравитационного фрейма игрока.
fn world_block_to_local(
    wx: i32,
    wy: i32,
    wz: i32,
    block_local_aabb: AABB,
    h0: Vec3,
    up: Vec3,
    h1: Vec3,
) -> AABB {
    let w_min = Vec3::new(wx as f32, wy as f32, wz as f32) + block_local_aabb.min;
    let w_max = Vec3::new(wx as f32, wy as f32, wz as f32) + block_local_aabb.max;

    let mut local_min = Vec3::splat(f32::MAX);
    let mut local_max = Vec3::splat(f32::MIN);

    for cx in 0..2 {
        for cy in 0..2 {
            for cz in 0..2 {
                let world_corner = Vec3::new(
                    if cx == 0 { w_min.x } else { w_max.x },
                    if cy == 0 { w_min.y } else { w_max.y },
                    if cz == 0 { w_min.z } else { w_max.z },
                );
                let local_corner = Vec3::new(
                    world_corner.dot(h0),
                    world_corner.dot(up),
                    world_corner.dot(h1),
                );
                local_min = local_min.min(local_corner);
                local_max = local_max.max(local_corner);
            }
        }
    }

    AABB {
        min: local_min,
        max: local_max,
    }
}

/// Целочисленная тройка (границы блоков).
#[derive(Clone, Copy, Debug)]
pub struct IVec3 {
    pub x: i32,
    pub y: i32,
    pub z: i32,
}

impl IVec3 {
    fn new(x: i32, y: i32, z: i32) -> Self {
        Self { x, y, z }
    }
}

/// Неиспользуемый в Rust-порте тег-фильтр — держим имя для сверки с C#.
#[allow(dead_code)]
fn _player_query_marker(_t: CPlayerTag, _b: BlockId) {}

#[cfg(test)]
mod tests {
    use factoryzation_common::ecs::components::CArmor;

    use super::*;
    use crate::ecs::gravity_system;
    use crate::world::world_generator::WorldGeneratorSettings;

    /// Игрок 0.01x стоит на каменном полу (верх блока y=63 — на y=64):
    /// позиция после усадки не должна дрожать (иначе виден цикл
    /// «падение → пинок `block_top + 0.001` → снова падение»).
    #[test]
    fn micro_player_stands_still() {
        let voxel_world = VoxelWorld::new_host(WorldGeneratorSettings {
            seed: 12345,
            ..Default::default()
        });
        for x in -8..=8 {
            for z in -8..=8 {
                voxel_world.set_block(x, 63, z, BlockId::Dustone);
            }
        }

        let mut world = archetypes::World::new();
        world.spawn((
            CPosition {
                value: Vec3::new(0.5, 64.0, 0.5),
            },
            CVelocity { value: Vec3::ZERO },
            CPhysics::default(),
            CMoveInput::default(),
            CParkour::default(),
            CArmor::default(),
            CPlayerScale { value: 0.01 },
            CGravity::default(),
        ));

        let dt = 1.0 / 60.0;
        let mut ys = Vec::new();
        for _ in 0..300 {
            gravity_system::update(&mut world, dt, 1.0);
            update(&mut world, dt, &voxel_world);
            let mut q = world.query::<&CPosition>();
            let (_, pos) = q.iter().next().unwrap();
            ys.push(pos.value.y);
        }

        // После усадки (первые кадры — свободное падение) позиция замирает.
        let tail = &ys[ys.len() - 120..];
        let min = tail.iter().cloned().fold(f32::MAX, f32::min);
        let max = tail.iter().cloned().fold(f32::MIN, f32::max);
        println!("settled y range [{min}, {max}] (delta {})", max - min);
        assert!(max - min < 1e-3, "shake: y range [{min}, {max}]");
    }
}
