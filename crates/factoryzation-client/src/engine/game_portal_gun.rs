#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Перенос `Engine/Game.PortalGun.cs` — портальная пушка: спавн двух
// порталов, проход через них, телепорт и синхронизация с рендерером.

use glam::{Vec3, Vec4};

use factoryzation_common::networking::PortalTeleportPacket;
use factoryzation_game::ecs::CameraSyncSystem;

use super::Game;

/// Цвета порталов (C#: `PortalBlueColor`/`PortalOrangeColor`).
const PORTAL_BLUE_COLOR: Vec4 = Vec4::new(0.2, 0.5, 1.0, 0.85);
const PORTAL_ORANGE_COLOR: Vec4 = Vec4::new(1.0, 0.5, 0.1, 0.85);

const PORTAL_COOLDOWN: f32 = 0.3;
const PORTAL_WIDTH: f32 = 1.0;
const PORTAL_HEIGHT: f32 = 2.0;
const PORTAL_THICKNESS: f32 = 0.3;

impl Game {
    pub(crate) fn handle_portal_gun_left_click(&mut self) {
        self.shoot_portal(true);
    }

    pub(crate) fn handle_portal_gun_right_click(&mut self) {
        self.shoot_portal(false);
    }

    fn shoot_portal(&mut self, is_blue: bool) {
        if self.ecs.is_none() || self.world.is_none() {
            return;
        }
        let ecs = self.ecs.clone().expect("ecs");
        let world = self.world.clone().expect("world");
        let eye = ecs.get_player_eye_position();
        let input = ecs.get_player_input();
        let grav = ecs.get_player_gravity();
        let forward = CameraSyncSystem::get_orientation(&input, -grav.dir).forward;
        const MAX_DISTANCE: f32 = 64.0;
        let Some(hit) = world.raycast(eye.value, forward, MAX_DISTANCE) else {
            return;
        };
        let normal = Vec3::new(
            hit.normal.x as f32,
            hit.normal.y as f32,
            hit.normal.z as f32,
        );
        let hit_point = hit.point;
        let portal_pos = hit_point + normal * 0.01;

        let tracer_start = eye.value + forward * 0.6;
        let color = if is_blue {
            PORTAL_BLUE_COLOR
        } else {
            PORTAL_ORANGE_COLOR
        };
        if let Some(tracer) = self.tracer_renderer.as_mut() {
            tracer.spawn(tracer_start, hit_point, color, 0.15);
        }

        if is_blue {
            self.portal_blue = Some(portal_pos);
            self.portal_blue_normal = normal;
        } else {
            self.portal_orange = Some(portal_pos);
            self.portal_orange_normal = normal;
        }
        self.sync_portals_to_renderer();
    }

    fn sync_portals_to_renderer(&mut self) {
        let Some(portal_renderer) = self.portal_renderer.as_mut() else {
            return;
        };
        portal_renderer.clear_all();
        if let Some(blue) = self.portal_blue {
            portal_renderer.set_portal(0, blue, self.portal_blue_normal, PORTAL_BLUE_COLOR);
        }
        if let Some(orange) = self.portal_orange {
            portal_renderer.set_portal(
                1,
                orange,
                self.portal_orange_normal,
                PORTAL_ORANGE_COLOR,
            );
        }
    }

    pub(crate) fn check_portal_walkthrough(&mut self) {
        if self.ecs.is_none() || self.portal_cooldown_timer > 0.0 {
            return;
        }
        let (Some(blue), Some(orange)) = (self.portal_blue, self.portal_orange) else {
            return;
        };
        let ecs = self.ecs.clone().expect("ecs");
        let local_id = if self.is_multiplayer && self.multiplayer.is_some() {
            self.multiplayer.as_ref().unwrap().local_player_id()
        } else {
            0
        };
        let velocity = ecs.get_player_velocity(local_id);
        let gravity_dir = ecs.get_player_gravity().dir;
        let player_box = ecs.get_player_bounding_box();
        let blue_normal = self.portal_blue_normal;
        let orange_normal = self.portal_orange_normal;
        let blue_box = get_portal_aabb(blue, blue_normal);
        let orange_box = get_portal_aabb(orange, orange_normal);
        if player_box.intersects(&blue_box)
            && (velocity.dot(blue_normal) < 0.0 || gravity_dir.dot(blue_normal) < 0.0)
        {
            self.teleport_to_portal(orange, orange_normal, blue, blue_normal);
            self.portal_cooldown_timer = PORTAL_COOLDOWN;
        } else if player_box.intersects(&orange_box)
            && (velocity.dot(orange_normal) < 0.0 || gravity_dir.dot(orange_normal) < 0.0)
        {
            self.teleport_to_portal(blue, blue_normal, orange, orange_normal);
            self.portal_cooldown_timer = PORTAL_COOLDOWN;
        }
    }

    fn teleport_to_portal(
        &mut self,
        destination: Vec3,
        dest_normal: Vec3,
        source_portal_pos: Vec3,
        source_normal: Vec3,
    ) {
        if self.ecs.is_none() {
            return;
        }
        let ecs = self.ecs.clone().expect("ecs");
        let local_id = if self.is_multiplayer && self.multiplayer.is_some() {
            self.multiplayer.as_ref().unwrap().local_player_id()
        } else {
            0
        };
        let current_pos = ecs.get_player_position();
        let velocity = ecs.get_player_velocity(local_id);
        let eye_height = CameraSyncSystem::eye_height();
        let eye_pos = current_pos + Vec3::Y * eye_height;
        let to_source = eye_pos - source_portal_pos;
        let dist_from_source = to_source.dot(source_normal);
        let min_exit_dist = PORTAL_THICKNESS / 2.0 + 0.2;
        let exit_dist = dist_from_source.max(min_exit_dist);
        let exit_dir = dest_normal * exit_dist;
        let new_eye_pos = destination + exit_dir;
        let new_feet_pos = new_eye_pos - Vec3::Y * eye_height;
        ecs.set_player_position(local_id, new_feet_pos);
        let exit_speed = velocity.length();
        ecs.set_player_velocity(local_id, dest_normal * exit_speed);
        let yaw_rad = self.yaw.to_radians();
        let pitch_rad = self.pitch.to_radians();
        let forward =
            CameraSyncSystem::orientation_forward_from_yaw_pitch(yaw_rad, pitch_rad, Vec3::Y);
        let new_forward = reflect_velocity(forward, source_normal, dest_normal);
        let (new_yaw, new_pitch) = CameraSyncSystem::yaw_pitch_from_direction(new_forward, Vec3::Y);
        self.yaw = new_yaw;
        self.pitch = new_pitch;
        if self.is_multiplayer && self.multiplayer.is_some() && !self.is_host {
            if let Some(mp) = self.multiplayer.as_mut() {
                let packet = PortalTeleportPacket::new(
                    local_id,
                    new_feet_pos,
                    dest_normal * exit_speed,
                );
                mp.send_portal_teleport(&packet);
            }
        }
    }

    pub(crate) fn update_portal_cooldown(&mut self, delta_time: f32) {
        if self.portal_cooldown_timer > 0.0 {
            self.portal_cooldown_timer -= delta_time;
        }
        if let Some(portal_renderer) = self.portal_renderer.as_mut() {
            portal_renderer.update(delta_time);
        }
    }

    pub(crate) fn process_portal_teleports(&mut self) {
        if self.multiplayer.is_none() || self.ecs.is_none() {
            return;
        }
        let mut teleports = Vec::new();
        if let Some(mp) = self.multiplayer.as_mut() {
            while let Some(t) = mp.try_dequeue_portal_teleport() {
                teleports.push(t);
            }
        }
        let ecs = self.ecs.clone().expect("ecs");
        for teleport in teleports {
            if self.is_host {
                let local_id = self
                    .multiplayer
                    .as_ref()
                    .map(|m| m.local_player_id())
                    .unwrap_or(0);
                if teleport.player_id == local_id {
                    continue;
                }
                if !ecs.player_exists(teleport.player_id) {
                    continue;
                }
                if ecs.is_player_dead_by_id(teleport.player_id) {
                    continue;
                }
                ecs.set_player_position(teleport.player_id, teleport.destination);
                ecs.set_player_velocity(teleport.player_id, teleport.velocity);
            } else {
                let local_id = self
                    .multiplayer
                    .as_ref()
                    .map(|m| m.local_player_id())
                    .unwrap_or(-1);
                if teleport.player_id == local_id {
                    ecs.set_player_position(teleport.player_id, teleport.destination);
                    ecs.set_player_velocity(teleport.player_id, teleport.velocity);
                }
            }
        }
    }
}

/// Отражение направления от грани источника к грани назначения.
fn reflect_velocity(velocity: Vec3, src_normal: Vec3, dest_normal: Vec3) -> Vec3 {
    let src_dot = velocity.dot(src_normal);
    let src_component = src_normal * src_dot;
    let src_tangent = velocity - src_component;
    src_tangent + dest_normal * (-src_dot)
}

/// Хитбокс портала: ориентирован по нормали (Y-грань — горизонтальная
/// плашка, X-грань — вертикальная в плоскости XZ, иначе — XY).
fn get_portal_aabb(center: Vec3, normal: Vec3) -> factoryzation_common::math::Aabb {
    let hw = PORTAL_WIDTH / 2.0;
    let hh = PORTAL_HEIGHT / 2.0;
    let ht = PORTAL_THICKNESS / 2.0;
    let abs_n = normal.abs();
    let (min, max) = if abs_n.y > 0.5 {
        (
            Vec3::new(center.x - hw, center.y - ht, center.z - hw),
            Vec3::new(center.x + hw, center.y + ht, center.z + hw),
        )
    } else if abs_n.x > 0.5 {
        (
            Vec3::new(center.x - ht, center.y - hh, center.z - hw),
            Vec3::new(center.x + ht, center.y + hh, center.z + hw),
        )
    } else {
        (
            Vec3::new(center.x - hw, center.y - hh, center.z - ht),
            Vec3::new(center.x + hw, center.y + hh, center.z + ht),
        )
    };
    factoryzation_common::math::Aabb::new(min, max)
}
