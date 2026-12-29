use glam::Vec3;

use factoryzation_common::ecs::components::{
    CPhysics, CParkour, CVelocity, PlayerMovementState,
};

/// Тик parkour-состояний: счётчики прыжков/таймеры от земли и wall-run
/// (сброс при касании земли, деградация wall-jump буста).
pub fn update(world: &mut archetypes::World, dt: f32) {
    let mut query = world.query::<(&mut CVelocity, &mut CPhysics, &mut CParkour)>();
    for (_entity, (_vel, phys, parkour)) in query.iter() {
        parkour.time_since_grounded += dt;

        if parkour.wall_jump_boost_timer > 0.0 {
            parkour.wall_jump_boost_timer -= dt;
        }

        if phys.is_grounded {
            parkour.jump_count = 0;
            parkour.time_since_grounded = 0.0;
            parkour.last_wall_normal = Vec3::ZERO;
            parkour.wall_sprint_active = false;
            parkour.wall_jump_boost_timer = 0.0;
            parkour.wall_jump_kick_velocity = Vec3::ZERO;
        }

        if parkour.state != PlayerMovementState::WallRunning {
            continue;
        }

        parkour.wall_run_timer -= dt;
    }
}
