#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Перенос `Engine/Game.CombatMining.cs` — оружие (стрельба, отдача,
// магазин, перезарядка), трассеры/дыры от пуль, дроп предметов (Q),
// нацеливание на блок и обновление модели оружия.

use glam::{Vec2, Vec3, Vec4};

use factoryzation_common::ecs::components::CMoveInput;
use factoryzation_common::items::{
    BlockId, ItemCategory, ItemId, ItemRegistry, Storage, StorageKind,
};
use factoryzation_common::networking::{ItemDropPacket, ShotPacket};
use factoryzation_common::world::hitbox::BlockHitbox;
use factoryzation_common::world::{BlockClassifier, BlockRegistry, Vector3Int};
use factoryzation_game::content::{GameMode, SprayPattern};
use factoryzation_game::content::spray_pattern::RngF32;
use factoryzation_game::ecs::CameraSyncSystem;

use super::BulletHoles;
use super::Rng;
use super::Game;

/// C#: `_pendingOwnDrops` — предсказанные клиентом дропы до эха сервера.
pub(crate) struct PendingOwnDrop {
    pub(crate) position: Vec3,
    pub(crate) block: BlockId,
    pub(crate) item: ItemId,
    pub(crate) count: i32,
    pub(crate) entity: arch::Entity,
    pub(crate) time: f32,
}

impl Game {
    pub(crate) fn is_holding_weapon(&self) -> bool {
        let Some(inventory) = self.inventory.as_ref() else {
            return false;
        };
        if !inventory.is_item(self.selected_slot) {
            return false;
        }
        let held_item = inventory.get_item(self.selected_slot);
        let category = ItemRegistry::get(held_item).category;
        category == ItemCategory::Weapon || category == ItemCategory::Gun
    }

    pub(crate) fn is_holding_portal_gun(&self) -> bool {
        let Some(inventory) = self.inventory.as_ref() else {
            return false;
        };
        if !inventory.is_item(self.selected_slot) {
            return false;
        }
        inventory.get_item(self.selected_slot) == ItemId::PortalGun
    }

    fn get_held_weapon_attack_speed(&self) -> f32 {
        let Some(inventory) = self.inventory.as_ref() else {
            return 4.0;
        };
        if !inventory.is_item(self.selected_slot) {
            return 4.0;
        }
        ItemRegistry::get(inventory.get_item(self.selected_slot)).attack_speed
    }

    pub(crate) fn handle_weapon_actions(
        &mut self,
        delta_time: f32,
        left_down: bool,
        _left_clicked: bool,
        right_down: bool,
        _right_clicked: bool,
    ) {
        if let Some(weapon) = self.weapon_renderer.as_mut() {
            weapon.trigger_aim(right_down);
        }
        let held_weapon_id = self.get_held_weapon_id();
        if self.is_reloading && held_weapon_id != self.reload_weapon_id {
            self.is_reloading = false;
        }
        let magazine_size = if held_weapon_id != ItemId::None {
            ItemRegistry::get_magazine_size(held_weapon_id)
        } else {
            0
        };
        let ammo_count = if held_weapon_id != ItemId::None {
            self.get_ammo(held_weapon_id)
        } else {
            0
        };
        self.fire_cooldown -= delta_time;
        if left_down && !self.is_reloading {
            if magazine_size > 0 && ammo_count <= 0 {
                self.start_reload();
            } else if magazine_size > 0 && self.fire_cooldown <= 0.0 && ammo_count > 0 {
                self.fire_weapon(held_weapon_id);
            } else if magazine_size == 0 && self.fire_cooldown <= 0.0 {
                if let Some(weapon) = self.weapon_renderer.as_mut() {
                    weapon.trigger_shoot();
                }
                let attack_speed = self.get_held_weapon_attack_speed();
                self.fire_cooldown = if attack_speed > 0.0 {
                    1.0 / attack_speed
                } else {
                    0.25
                };
            }
        }
    }

    fn fire_weapon(&mut self, weapon_id: ItemId) {
        if self.is_multiplayer
            && self.multiplayer.is_some()
            && self.ecs().is_player_dead()
        {
            return;
        }
        if let Some(weapon) = self.weapon_renderer.as_mut() {
            weapon.trigger_shoot();
        }
        let ammo = self.get_ammo(weapon_id);
        self.set_ammo(weapon_id, ammo - 1);
        self.apply_recoil();
        self.spawn_shot_tracer();
        let attack_speed = self.get_held_weapon_attack_speed();
        self.fire_cooldown = if attack_speed > 0.0 {
            1.0 / attack_speed
        } else {
            0.25
        };
        if self.get_ammo(weapon_id) <= 0 {
            self.start_reload();
        }
    }

    fn spawn_shot_tracer(&mut self) {
        if self.ecs.is_none() || self.world.is_none() || self.tracer_renderer.is_none() {
            return;
        }
        let ecs = self.ecs.clone().expect("ecs");
        let world = self.world.clone().expect("world");
        let eye = ecs.get_player_eye_position();
        let (forward, right, up) = self.get_effective_orientation();
        let start = eye.value + forward * 0.6 + right * 0.22 - up * 0.18;
        let ray_origin = eye.value;
        let ray_dir = forward;
        const MAX_DISTANCE: f32 = 1000.0;

        // Client-side block raycast is only used for the local visual tracer
        // and bullet holes. Player hit detection is done authoritatively on
        // the host.
        let end = if let Some(hit) = world.raycast(ray_origin, ray_dir, MAX_DISTANCE) {
            let block = world.get_block(hit.block.x, hit.block.y, hit.block.z);
            if block != BlockId::Air
                && !BlockClassifier::is_fluid(block)
                && block != BlockId::Glass
            {
                BulletHoles::add(
                    hit.point,
                    Vec3::new(
                        hit.normal.x as f32,
                        hit.normal.y as f32,
                        hit.normal.z as f32,
                    ),
                );
            }
            hit.point
        } else {
            eye.value + forward * MAX_DISTANCE
        };

        if let Some(tracer) = self.tracer_renderer.as_mut() {
            tracer.spawn(start, end, Vec4::new(1.0, 0.85, 0.35, 0.9), Self::TRACER_LIFE);
        }

        // Send the shot to the server so it can resolve player hits
        // authoritatively.
        if self.is_multiplayer && self.multiplayer.is_some() {
            let shooter_id = self
                .multiplayer
                .as_ref()
                .map(|m| m.local_player_id())
                .unwrap_or(0);
            let weapon_id = self.get_held_weapon_id();
            if let Some(mp) = self.multiplayer.as_mut() {
                let packet = ShotPacket::new(shooter_id, ray_origin, ray_dir, weapon_id);
                mp.send_shot(&packet);
            }
        }
    }

    pub(crate) fn start_reload(&mut self) {
        if self.is_reloading {
            return;
        }
        let held_weapon_id = self.get_held_weapon_id();
        if held_weapon_id != ItemId::None {
            let magazine_size = ItemRegistry::get_magazine_size(held_weapon_id);
            if magazine_size > 0 && self.get_ammo(held_weapon_id) < magazine_size {
                self.is_reloading = true;
                self.reload_timer = Self::RELOAD_DURATION;
                self.reload_weapon_id = held_weapon_id;
                self.recoil_shots = 0;
                if let Some(weapon) = self.weapon_renderer.as_mut() {
                    weapon.trigger_reload();
                }
            }
        }
    }

    pub(crate) fn update_combat_state(&mut self, delta_time: f32) {
        self.time_since_last_shot += delta_time;
        if self.is_reloading {
            self.reload_timer -= delta_time;
            if self.reload_timer <= 0.0 {
                self.is_reloading = false;
                if self.reload_weapon_id != ItemId::None {
                    let magazine_size = ItemRegistry::get_magazine_size(self.reload_weapon_id);
                    if magazine_size > 0 {
                        self.set_ammo(self.reload_weapon_id, magazine_size);
                    }
                }
            }
        }
        if self.recoil_hold > 0.0 {
            self.recoil_hold -= delta_time;
        } else if self.recoil_pitch != 0.0 || self.recoil_yaw != 0.0 {
            let t = 1.0 - (-Self::RECOIL_RECOVER * delta_time).exp();
            self.recoil_pitch = lerp(self.recoil_pitch, 0.0, t);
            self.recoil_yaw = lerp(self.recoil_yaw, 0.0, t);
            if self.recoil_pitch.abs() < 0.01 && self.recoil_yaw.abs() < 0.01 {
                self.recoil_pitch = 0.0;
                self.recoil_yaw = 0.0;
                self.recoil_shots = 0;
            }
        }
        if let Some(tracer) = self.tracer_renderer.as_mut() {
            tracer.update(delta_time);
        }
    }

    fn apply_recoil(&mut self) {
        let attack_speed = self.get_held_weapon_attack_speed();
        let auto_interval = if attack_speed > 0.0 {
            1.0 / attack_speed
        } else {
            0.25
        };
        // The longer the pause since the previous shot, the less the spray
        // pattern applies. Continuous (full-auto) fire stays at full strength;
        // slow (semi-auto) clicks are scaled down but still kick. Only a very
        // long pause fully recovers the muzzle and restarts the pattern.
        if self.time_since_last_shot > auto_interval * Self::RECOIL_BURST_RESET {
            self.recoil_shots = 0;
        }
        let over = (self.time_since_last_shot - auto_interval).max(0.0);
        let spray_factor = Self::RECOIL_SPRAY_FLOOR
            + (1.0 - Self::RECOIL_SPRAY_FLOOR) * (-over / (auto_interval * 1.5)).exp();

        let spray_pattern = self.get_spray_pattern(self.get_held_weapon_id());
        let shot_index = self.recoil_shots;
        let kick_scale = (if CameraSyncSystem::aim_active() {
            Self::RECOIL_AIM_KICK / Self::RECOIL_KICK
        } else {
            1.0
        }) * spray_factor
            * spray_pattern.recoil_scale;
        let spray_offset = spray_pattern.get_shot_offset(shot_index, Some(&mut self.spray_rng));
        self.recoil_pitch = spray_offset.y * kick_scale;
        self.recoil_yaw = spray_offset.x * kick_scale;
        self.recoil_shots += 1;
        self.recoil_hold = Self::RECOIL_HOLD_TIME;
        self.time_since_last_shot = 0.0;
    }

    fn get_spray_pattern(&self, id: ItemId) -> SprayPattern {
        if let Some(set) = self.spray_patterns.as_ref() {
            if let Some(pattern) = set.weapons.get(id.to_string().as_str()) {
                return pattern.clone();
            }
        }
        SprayPattern::default()
    }

    fn get_ammo(&mut self, id: ItemId) -> i32 {
        if let Some(&ammo) = self.mag_ammo.get(&id) {
            return ammo;
        }
        let ammo = ItemRegistry::get_magazine_size(id);
        self.mag_ammo.insert(id, ammo);
        ammo
    }

    fn set_ammo(&mut self, id: ItemId, ammo: i32) {
        self.mag_ammo.insert(id, ammo);
    }

    fn get_held_weapon_id(&self) -> ItemId {
        let Some(inventory) = self.inventory.as_ref() else {
            return ItemId::None;
        };
        if !inventory.is_item(self.selected_slot) {
            return ItemId::None;
        }
        let held_item = inventory.get_item(self.selected_slot);
        let category = ItemRegistry::get(held_item).category;
        if category == ItemCategory::Weapon || category == ItemCategory::Gun {
            held_item
        } else {
            ItemId::None
        }
    }

    fn get_effective_orientation(&self) -> (Vec3, Vec3, Vec3) {
        let yaw = self.yaw + self.recoil_yaw;
        let pitch = self.pitch + self.recoil_pitch;
        let input = CMoveInput {
            yaw,
            pitch,
            ..Default::default()
        };
        let gravity_dir = self.ecs().get_player_gravity().dir;
        let orientation = CameraSyncSystem::get_orientation(&input, -gravity_dir);
        (orientation.forward, orientation.right, orientation.up)
    }

    pub(crate) fn break_block_with_tree_fall(&mut self, x: i32, y: i32, z: i32) {
        let world = self.world.clone().expect("world");
        let block = world.get_block(x, y, z);
        if self.is_remote_client() {
            // Клиент: предсказание. Блок (и вторая половина двери) уходит в
            // Air немедленно; серверное эхо потом лишь подтвердит тем же Air
            // (apply_remote_block_change идемпотентен). Falling tree / дроп —
            // только на хосте, клиент ничего сам не спавнит.
            self.request_block_change(x, y, z, BlockId::Air, 0, false, None);
            if BlockClassifier::is_door(block) {
                let block_id = if block == BlockId::DoorDown {
                    BlockId::DoorUp
                } else {
                    BlockId::DoorDown
                };
                let wy = if block == BlockId::DoorDown { y + 1 } else { y - 1 };
                if world.get_block(x, wy, z) == block_id {
                    self.request_block_change(x, wy, z, BlockId::Air, 0, false, None);
                }
            }
            return;
        }
        if BlockClassifier::is_door(block) {
            self.request_block_change(x, y, z, BlockId::Air, 0, false, None);
            let block_id = if block == BlockId::DoorDown {
                BlockId::DoorUp
            } else {
                BlockId::DoorDown
            };
            let wy = if block == BlockId::DoorDown { y + 1 } else { y - 1 };
            if world.get_block(x, wy, z) == block_id {
                self.request_block_change(x, wy, z, BlockId::Air, 0, false, None);
            }
        } else if BlockClassifier::is_root(block) {
            self.request_block_change(x, y, z, BlockId::Air, 0, false, None);
        } else if !BlockClassifier::is_tree_wood(block) || !self.has_adjacent_roots(x, y, z) {
            if BlockClassifier::is_tree_wood(block) {
                if let Some(falling) = self.falling_tree.as_mut() {
                    falling.trigger_tree_fall(x, y, z, &world);
                }
            } else {
                self.request_block_change(x, y, z, BlockId::Air, 0, false, None);
            }
        }
    }

    pub(crate) fn handle_drop_key(&mut self) {
        if self.inventory.is_none() || self.ecs.is_none() {
            return;
        }
        let drop_all = self.is_key_pressed(winit::keyboard::KeyCode::ControlLeft)
            || self.is_key_pressed(winit::keyboard::KeyCode::ControlRight);
        if self.inventory_open {
            let (win_w, win_h) = self.window_size();
            let slot_info =
                self.try_get_inventory_slot_at(self.last_mouse_pos.x, self.last_mouse_pos.y, win_w, win_h);
            if let Some((mut storage, slot)) = slot_info {
                if storage.has_content(slot) {
                    let slot_count = storage.get_count(slot);
                    let drop_count = if !drop_all { 1 } else { slot_count };
                    let (block, item, count) = if storage.kind() == StorageKind::Player {
                        if let Some(inv) = self.inventory.as_mut() {
                            inv.grid_mut().remove_from_slot(slot, drop_count)
                        } else {
                            return;
                        }
                    } else {
                        let removed = storage.remove_from_slot(slot, drop_count);
                        self.open_storage = Some(storage);
                        removed
                    };
                    self.drop_to_world(block, item, count);
                } else {
                    self.drop_from_held(drop_all);
                }
            } else {
                self.drop_from_held(drop_all);
            }
        } else {
            let selected_slot = self.selected_slot;
            let inv = self.inventory.as_mut().expect("inventory");
            if inv.has_content(selected_slot) {
                let slot_count = inv.get_count(selected_slot);
                let drop_count = if !drop_all { 1 } else { slot_count };
                let (block, item, count) =
                    inv.grid_mut().remove_from_slot(selected_slot, drop_count);
                self.drop_to_world(block, item, count);
            }
        }
    }

    fn drop_from_held(&mut self, drop_all: bool) {
        let inv = self.inventory.as_mut().expect("inventory");
        let drop_count = if !drop_all {
            1
        } else {
            inv.held_count()
        };
        let (block, item, count) = inv.take_from_held(drop_count);
        self.drop_to_world(block, item, count);
    }

    fn drop_to_world(&mut self, block: BlockId, item: ItemId, count: i32) {
        if count <= 0 || self.ecs.is_none() || (block == BlockId::Air && item == ItemId::None) {
            return;
        }
        let ecs = self.ecs.clone().expect("ecs");
        let eye_pos = ecs.get_player_eye_position().value;
        let player_forward = self.get_player_forward();
        let position = eye_pos + player_forward * 0.8;
        let x = player_forward.x * 2.5 + (self.spray_rng.next_f32() - 0.5) * 1.5;
        let z = player_forward.z * 2.5 + (self.spray_rng.next_f32() - 0.5) * 1.5;
        let y = 3.5;
        let velocity = Vec3::new(x, y, z);
        if self.is_multiplayer && self.multiplayer.is_some() && !self.is_host {
            // Клиент: ПРЕДСКАЗАНИЕ (спавн без сетевого id) + заявка серверу.
            // Сервер проверит авторитетный инвентарь, спишет предметы и
            // разошлёт эхо спавна с настоящим id — по нему мы «усыновим»
            // это существо. Отказ (дюп-попытка) — эха не будет, призрак
            // вычистится через purge_expired_pending_drops.
            let predicted = self.spawn_networked_item(position, block, item, count, velocity, -1);
            self.pending_own_drops.push(PendingOwnDrop {
                position,
                block,
                item,
                count,
                entity: predicted,
                time: self.total_time,
            });
            if let Some(mp) = self.multiplayer.as_mut() {
                let packet = ItemDropPacket::new(position, block, item, count, velocity, 0);
                mp.send_item_drop(&packet);
            }
            return;
        }
        let mut net_id = 0;
        if self.is_multiplayer && self.multiplayer.is_some() && self.is_host {
            // Хост: его дроп уже авторитетен — списывать нечего (его
            // локальный инвентарь и есть серверная копия), выдаём id и
            // рассылаем клиентам.
            net_id = self
                .multiplayer
                .as_mut()
                .map(|m| m.next_net_item_id())
                .unwrap_or(0);
            self.spawn_networked_item(position, block, item, count, velocity, net_id);
            if let Some(mp) = self.multiplayer.as_mut() {
                let packet = ItemDropPacket::new(
                    position, block, item, count, velocity, net_id,
                );
                mp.send_item_drop(&packet);
            }
            return;
        }
        self.spawn_networked_item(position, block, item, count, velocity, net_id);
    }

    fn get_player_forward(&self) -> Vec3 {
        if self.ecs.is_none() {
            return Vec3::new(0.0, 0.0, -1.0);
        }
        let player_input = self.ecs().get_player_input();
        let gravity_dir = self.ecs().get_player_gravity().dir;
        let forward = CameraSyncSystem::get_orientation(&player_input, -gravity_dir).forward;
        forward.normalize()
    }

    pub(crate) fn has_adjacent_roots(&self, x: i32, y: i32, z: i32) -> bool {
        let Some(world) = self.world.as_ref() else {
            return false;
        };
        for i in -1..=1 {
            for j in -1..=1 {
                if i != 0 || j != 0 {
                    let block = world.get_block(x + i, y, z + j);
                    if BlockClassifier::is_root(block) {
                        return true;
                    }
                }
            }
        }
        false
    }

    pub(crate) fn update_targeted_block(&mut self) {
        if self.ecs.is_none() || self.world.is_none() {
            self.targeted_block = None;
            return;
        }
        let ecs = self.ecs.clone().expect("ecs");
        let world = self.world.clone().expect("world");
        let eye = ecs.get_player_eye_position();
        let player_input = ecs.get_player_input();
        let gravity_dir = ecs.get_player_gravity().dir;
        let forward = CameraSyncSystem::get_orientation(&player_input, -gravity_dir).forward;
        const MAX_DISTANCE: f32 = 6.0;
        if let Some(hit) = world.raycast(eye.value, forward, MAX_DISTANCE) {
            let hit_block = hit.block;
            self.targeted_block = Some(hit_block);
            self.targeted_block_id = world.get_block(hit_block.x, hit_block.y, hit_block.z);
            self.targeted_block_variant =
                world.get_variant(hit_block.x, hit_block.y, hit_block.z);
            let hitbox = BlockRegistry::get_hitbox(self.targeted_block_id);
            let variant = self.targeted_block_variant;
            let wireframe = hitbox.get_wireframe_vertices_world(
                &|x, y, z| world.get_block(x, y, z),
                hit_block.x,
                hit_block.y,
                hit_block.z,
                variant,
            );
            self.targeted_wireframe = wireframe;
        } else {
            self.targeted_block = None;
            self.targeted_wireframe = Vec::new();
        }
    }

    pub(crate) fn update_weapon(&mut self, delta_time: f32) {
        if self.inventory.is_some() && self.weapon_renderer.is_some() {
            let held_item = self
                .inventory
                .as_ref()
                .filter(|inv| inv.is_item(self.selected_slot))
                .map(|inv| inv.get_item(self.selected_slot))
                .unwrap_or(ItemId::None);
            if let Some(weapon) = self.weapon_renderer.as_mut() {
                weapon.set_current_weapon(held_item);
                weapon.set_camera_rotation(self.yaw + self.recoil_yaw, self.pitch + self.recoil_pitch);
                weapon.update(delta_time);
            }
        }
    }
}

/// C#: `MathHelper.Lerp`.
fn lerp(a: f32, b: f32, t: f32) -> f32 {
    a + (b - a) * t
}
