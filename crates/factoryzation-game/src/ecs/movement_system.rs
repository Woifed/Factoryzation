use glam::{Vec2, Vec3};

use factoryzation_common::ecs::components::{
    CArmor, CMoveInput, CPhysics, CPosition, CPlayerScale, CGravity, CParkour, CVelocity,
    MovementState, PlayerMovementState,
};
use factoryzation_common::world::{BlockId, BlockRegistry};

use crate::ecs::camera_sync_system::orientation_forward_from_yaw_pitch;
use crate::world::VoxelWorld;

const WALK_SPEED: f32 = 4.317;
const SPRINT_SPEED: f32 = 5.612;
const CROUCH_SPEED: f32 = 1.3;
const FLY_SPEED: f32 = 10.8;
const JUMP_FORCE: f32 = 8.5;
const WALL_RUN_DURATION: f32 = 2.0;
const WALL_RUN_SPEED: f32 = 8.33;
const WALL_RUN_MIN_HEIGHT: f32 = 2.0;
const WALL_DETECT_RADIUS: f32 = 0.75;
const WALL_RUN_JUMP_FORCE: f32 = 9.5;
const WALL_RUN_KICK_FORCE: f32 = 7.35;
#[allow(dead_code)]
const WALL_JUMP_PUSH_FORCE: f32 = 3.5;
const SAME_WALL_DOT_THRESHOLD: f32 = 0.9;
const PLAYER_HALF_WIDTH: f32 = 0.3;
const WALL_JUMP_BOOST_DURATION: f32 = 0.4;
const COYOTE_TIME: f32 = 0.1;

/// Насколько сильно ветер погоды толкает игрока (ветер дождя задан в
/// мировых единицах/сек для поля частиц, поэтому для движения масштабируется).
const WIND_MOVE_FACTOR: f32 = 0.08;

/// Движение локальных игроков: ходьба/спринт/присед/полёт, прыжки (с
/// coyote-time и двойным прыжком), wall-run с прилипанием к стене и
/// wall-jump, плюс ветер погоды.
#[allow(clippy::too_many_arguments)]
pub fn update(
    world: &mut archetypes::World,
    dt: f32,
    voxel_world: &VoxelWorld,
    wind: Vec2,
    move_speed_scale: f32,
    speed_scale: f32,
) {
    let mut query = world.query::<(
        &mut CPosition,
        &mut CMoveInput,
        &mut CVelocity,
        &mut CPhysics,
        &mut CParkour,
        &mut CArmor,
        &mut CPlayerScale,
        &mut CGravity,
    )>();
    for (_entity, (pos, input, vel, phys, parkour, _armor, scale, gravity)) in query.iter() {
        handle_wall_run(
            pos, vel, phys, parkour, input, voxel_world, scale.value, gravity.dir,
        );

        let mut horizontal_velocity = calculate_movement(
            input, phys, parkour, vel, dt, scale.value, gravity.dir,
        );
        horizontal_velocity *= move_speed_scale;

        // Ветер погоды толкает игрока по горизонтали (только супер-дождь).
        let wind_push = Vec3::new(wind.x, 0.0, wind.y) * WIND_MOVE_FACTOR;
        if parkour.state != PlayerMovementState::Flying {
            horizontal_velocity += wind_push;
        }

        let up = (-gravity.dir).normalize();
        let gravity_along = gravity.dir * vel.value.dot(gravity.dir);
        let horiz_perp = horizontal_velocity - up * horizontal_velocity.dot(up);
        vel.value = gravity_along + horiz_perp;

        handle_jump(
            pos, input, vel, phys, parkour, voxel_world, scale.value, gravity.dir, speed_scale,
        );
    }
}

#[allow(clippy::too_many_arguments)]
fn handle_wall_run(
    pos: &mut CPosition,
    vel: &mut CVelocity,
    phys: &mut CPhysics,
    parkour: &mut CParkour,
    input: &CMoveInput,
    voxel_world: &VoxelWorld,
    scale: f32,
    gravity_dir: Vec3,
) {
    if parkour.state == PlayerMovementState::Flying {
        return;
    }

    let up = (-gravity_dir).normalize();

    if parkour.state == PlayerMovementState::WallRunning {
        vel.value -= up * vel.value.dot(up);

        let wall_gone =
            !has_wall_of_height(pos.value, parkour.wall_normal, voxel_world, WALL_RUN_MIN_HEIGHT, up);
        if parkour.wall_run_timer <= 0.0 || wall_gone {
            parkour.last_wall_normal = parkour.wall_normal;
            MovementState::exit(parkour);
            parkour.wall_run_timer = 0.0;
        } else {
            snap_to_wall(pos, parkour.wall_normal, voxel_world, scale, up);
        }
        return;
    }

    if !input.sprint_held && !parkour.is_sprinting {
        return;
    }
    if phys.is_grounded {
        return;
    }
    if vel.value.dot(up) > WALL_RUN_JUMP_FORCE * scale * 0.6 {
        return;
    }
    if parkour.time_since_grounded < 0.1 || parkour.time_since_grounded > 2.0 {
        return;
    }
    if input.move_direction.length_squared() < 0.01 {
        return;
    }

    let yaw_rad = input.yaw.to_radians();
    let forward = orientation_forward_from_yaw_pitch(yaw_rad, 0.0, up);
    let right = forward.cross(up).normalize();

    let mut wall_dir = -right;
    if !has_wall_of_height(pos.value, wall_dir, voxel_world, WALL_RUN_MIN_HEIGHT, up) {
        wall_dir = right;
        if !has_wall_of_height(pos.value, wall_dir, voxel_world, WALL_RUN_MIN_HEIGHT, up) {
            return;
        }
    }

    if parkour.last_wall_normal.length_squared() > 0.001 {
        let dot = wall_dir.normalize().dot(parkour.last_wall_normal.normalize());
        if dot > SAME_WALL_DOT_THRESHOLD {
            return;
        }
    }

    parkour.wall_normal = wall_dir;
    MovementState::try_enter(parkour, PlayerMovementState::WallRunning);
    parkour.wall_run_timer = WALL_RUN_DURATION;
    vel.value -= up * vel.value.dot(up);

    let vel_dot = vel.value.dot(wall_dir);
    if vel_dot < 0.0 {
        vel.value -= wall_dir * vel_dot;
    }

    snap_to_wall(pos, wall_dir, voxel_world, scale, up);
}

/// Есть ли стена высотой не меньше `min_min_height` в направлении `direction`.
fn has_wall_of_height(
    position: Vec3,
    direction: Vec3,
    voxel_world: &VoxelWorld,
    min_height: f32,
    up: Vec3,
) -> bool {
    let bx = position.x.floor() as i32;
    let by = position.y.floor() as i32;
    let bz = position.z.floor() as i32;

    let step = if direction.x.abs() >= direction.z.abs() {
        Vec3::new(if direction.x > 0.0 { 1.0 } else { -1.0 }, 0.0, 0.0)
    } else {
        Vec3::new(0.0, 0.0, if direction.z > 0.0 { 1.0 } else { -1.0 })
    };

    let cx = bx + step.x as i32;
    let cz = bz + step.z as i32;

    let face_dist = if direction.x.abs() >= direction.z.abs() {
        let face_x = if direction.x > 0.0 {
            cx as f32
        } else {
            (cx + 1) as f32
        };
        (face_x - position.x).abs()
    } else {
        let face_z = if direction.z > 0.0 {
            cz as f32
        } else {
            (cz + 1) as f32
        };
        (face_z - position.z).abs()
    };
    if face_dist > WALL_DETECT_RADIUS {
        return false;
    }

    let gravity_axis = if up.x < -0.5 || up.x > 0.5 {
        0
    } else if up.y < -0.5 || up.y > 0.5 {
        1
    } else {
        2
    };
    let mut consecutive = 0;
    for dy in 0..=3 {
        let block: BlockId = if gravity_axis == 1 {
            voxel_world.get_block(cx, by + dy, cz)
        } else if gravity_axis == 0 {
            voxel_world.get_block(cx + dy, by, cz)
        } else {
            voxel_world.get_block(cx, by, cz + dy)
        };
        if BlockRegistry::has_collision(block) && BlockRegistry::is_solid(block) {
            consecutive += 1;
            if consecutive as f32 >= min_height {
                return true;
            }
        } else {
            consecutive = 0;
        }
    }
    false
}

/// Прилипание игрока к стене: подтягивает позицию к её поверхности на
/// дистанцию хитбокса.
fn snap_to_wall(
    pos: &mut CPosition,
    wall_dir: Vec3,
    voxel_world: &VoxelWorld,
    scale: f32,
    _up: Vec3,
) {
    let desired_dist = PLAYER_HALF_WIDTH * scale + 0.01;

    let mut d = 0.1;
    while d <= WALL_DETECT_RADIUS + 0.1 {
        let check_pos = pos.value + wall_dir * d;
        let bx = check_pos.x.floor() as i32;
        let by = check_pos.y.floor() as i32;
        let bz = check_pos.z.floor() as i32;

        let block = voxel_world.get_block(bx, by, bz);
        if BlockRegistry::has_collision(block) && BlockRegistry::is_solid(block) {
            if wall_dir.x.abs() > wall_dir.z.abs() {
                let surface = if wall_dir.x > 0.0 {
                    bx as f32
                } else {
                    (bx + 1) as f32
                };
                pos.value = Vec3::new(
                    surface - wall_dir.x * desired_dist,
                    pos.value.y,
                    pos.value.z,
                );
            } else {
                let surface = if wall_dir.z > 0.0 {
                    bz as f32
                } else {
                    (bz + 1) as f32
                };
                pos.value = Vec3::new(
                    pos.value.x,
                    pos.value.y,
                    surface - wall_dir.z * desired_dist,
                );
            }
            return;
        }
        d += 0.1;
    }
}

#[allow(clippy::too_many_arguments)]
fn calculate_movement(
    input: &CMoveInput,
    phys: &CPhysics,
    parkour: &mut CParkour,
    vel: &CVelocity,
    _dt: f32,
    scale: f32,
    gravity_dir: Vec3,
) -> Vec3 {
    let walk_speed = WALK_SPEED * scale;
    let sprint_speed = SPRINT_SPEED * scale;
    let crouch_speed = CROUCH_SPEED * scale;
    let fly_speed = FLY_SPEED * scale;
    let wall_run_speed = WALL_RUN_SPEED * scale;

    let up = (-gravity_dir).normalize();

    let want_sprint =
        input.sprint_held && !input.crouch_held && !phys.is_force_crouching && input.move_direction.z > 0.0;

    if want_sprint {
        parkour.is_sprinting = true;
    }

    if parkour.is_sprinting && (input.crouch_held || phys.is_force_crouching) {
        parkour.is_sprinting = false;
    }

    let h_vel = horizontal_component(vel.value, up);
    if parkour.is_sprinting && !want_sprint && phys.is_grounded {
        if h_vel.length() <= walk_speed + 0.1 {
            parkour.is_sprinting = false;
        }
    }

    if parkour.wall_sprint_active {
        if phys.is_grounded || h_vel.length() <= walk_speed {
            parkour.wall_sprint_active = false;
            parkour.is_sprinting = false;
        }
    }

    let is_sprinting = parkour.is_sprinting || parkour.wall_sprint_active;
    let is_crouching = input.crouch_held || phys.is_force_crouching;

    let speed = if parkour.state == PlayerMovementState::Flying {
        fly_speed
    } else if is_sprinting {
        sprint_speed
    } else if is_crouching {
        crouch_speed
    } else {
        walk_speed
    };

    if parkour.state == PlayerMovementState::WallRunning {
        let yaw_rad = input.yaw.to_radians();
        let forward = orientation_forward_from_yaw_pitch(yaw_rad, 0.0, up);

        let mut wall_parallel = parkour.wall_normal.cross(up);
        wall_parallel -= parkour.wall_normal * wall_parallel.dot(parkour.wall_normal);
        if wall_parallel.length_squared() > 0.001 {
            wall_parallel = wall_parallel.normalize();
        }
        if wall_parallel.dot(forward) < 0.0 {
            wall_parallel = -wall_parallel;
        }

        return wall_parallel * wall_run_speed;
    }

    let strafe_yaw_rad = input.yaw.to_radians();
    let strafe_forward = orientation_forward_from_yaw_pitch(strafe_yaw_rad, 0.0, up);
    let strafe_right = strafe_forward.cross(up).normalize();

    // move_direction: X = strafe (вправо), Z = вперёд.
    let mut strafe_move_dir =
        strafe_forward * input.move_direction.z + strafe_right * input.move_direction.x;
    if strafe_move_dir.length_squared() > 0.001 {
        strafe_move_dir = strafe_move_dir.normalize();
    }

    let mut result = strafe_move_dir * speed;

    if parkour.wall_jump_boost_timer > 0.0 {
        result += parkour.wall_jump_kick_velocity;
    }

    result
}

fn horizontal_component(velocity: Vec3, up: Vec3) -> Vec2 {
    let perp = velocity - up * velocity.dot(up);
    Vec2::new(perp.x, perp.z)
}

#[allow(clippy::too_many_arguments)]
fn handle_jump(
    pos: &mut CPosition,
    input: &CMoveInput,
    vel: &mut CVelocity,
    phys: &CPhysics,
    parkour: &mut CParkour,
    _voxel_world: &VoxelWorld,
    scale: f32,
    gravity_dir: Vec3,
    speed_scale: f32,
) {
    let jump_force = JUMP_FORCE * scale * speed_scale;
    let wall_run_jump_force = WALL_RUN_JUMP_FORCE * scale * speed_scale;
    let wall_run_kick_force = WALL_RUN_KICK_FORCE * scale;
    let fly_speed = FLY_SPEED * scale * speed_scale;

    let up = (-gravity_dir).normalize();
    let _ = pos;

    if parkour.state == PlayerMovementState::Flying {
        if input.crouch_held && phys.is_grounded && !input.fly_down_held {
            MovementState::exit(parkour);
        } else if input.fly_up_held {
            vel.value = vel.value - gravity_dir * vel.value.dot(gravity_dir) + (-gravity_dir) * fly_speed;
        } else if input.fly_down_held {
            vel.value = vel.value - gravity_dir * vel.value.dot(gravity_dir) + gravity_dir * fly_speed;
        }
        return;
    }

    if !input.jump_pressed {
        return;
    }

    if parkour.state == PlayerMovementState::WallRunning {
        let surface_normal = -parkour.wall_normal;
        let mut forward_dir = vel.value - up * vel.value.dot(up);
        if forward_dir.length_squared() > 0.001 {
            forward_dir = forward_dir.normalize();
        }

        let kick_dir = (forward_dir + surface_normal).normalize();

        let mut gravity_plane = kick_dir - up * kick_dir.dot(up);
        if gravity_plane.length_squared() > 0.001 {
            gravity_plane = gravity_plane.normalize();
        }

        vel.value = gravity_plane * (horizontal_component(vel.value, up).length() + wall_run_kick_force)
            + (-gravity_dir) * wall_run_jump_force;
        parkour.last_wall_normal = parkour.wall_normal;
        MovementState::exit(parkour);
        parkour.wall_run_timer = 0.0;
        parkour.jump_count = 1;
        parkour.wall_sprint_active = true;
        parkour.time_since_grounded = 0.5;
        parkour.wall_jump_kick_velocity = kick_dir * wall_run_kick_force;
        parkour.wall_jump_boost_timer = WALL_JUMP_BOOST_DURATION;
        return;
    }

    let is_first_jump = parkour.jump_count == 0;
    if parkour.jump_count < parkour.max_jumps
        && (!is_first_jump || parkour.time_since_grounded <= COYOTE_TIME)
    {
        vel.value = vel.value - gravity_dir * vel.value.dot(gravity_dir) + (-gravity_dir) * jump_force;
        parkour.jump_count += 1;
    }
}
