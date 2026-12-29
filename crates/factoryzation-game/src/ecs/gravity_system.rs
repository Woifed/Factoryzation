use factoryzation_common::ecs::components::{
    CPhysics, CPlayerScale, CVelocity, CGravity, CParkour, PlayerMovementState,
};

/// Гравитация локальных игроков: разложение скорости на вдоль/перпендикулярно
/// гравитации, набор вертикальной скорости с ограничением терминальной,
/// подавление гравитации в полёте и ослабление на wall-run.
pub fn update(world: &mut archetypes::World, dt: f32, speed_scale: f32) {
    let mut query = world.query::<(
        &mut CVelocity,
        &mut CPhysics,
        &mut CParkour,
        &mut CPlayerScale,
        &mut CGravity,
    )>();
    for (_entity, (vel, phys, parkour, scale, gravity)) in query.iter() {
        let s = scale.value;
        let g = gravity.dir;

        if parkour.state == PlayerMovementState::Flying {
            let fly_along = vel.value.dot(g);
            vel.value -= g * fly_along * 0.1;
            continue;
        }

        let mut accel = -phys.gravity * s * speed_scale * dt;
        let terminal = -phys.terminal_velocity * s * speed_scale;

        let along_vel = vel.value.dot(g);
        let perp = vel.value - g * along_vel;

        if parkour.state == PlayerMovementState::WallRunning {
            accel *= 0.3;
        }

        let mut new_along_vel = along_vel + accel;
        if new_along_vel > terminal {
            new_along_vel = terminal;
        }

        vel.value = perp + g * new_along_vel;
    }
}
