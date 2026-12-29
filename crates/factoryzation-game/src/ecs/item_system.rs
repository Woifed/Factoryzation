use std::collections::{HashMap, HashSet};

use glam::Vec3;

use factoryzation_common::ecs::components::{CItem, CNetItemId, CPosition, CVelocity};
use factoryzation_common::items::{Inventory, ItemId};
use factoryzation_common::world::{BlockId, BlockRegistry};

use crate::world::VoxelWorld;

pub const PICKUP_RANGE: f32 = 1.2;
pub const PICKUP_DELAY: f32 = 1.5;
const ITEM_HALF_SIZE: f32 = 0.125;
const GRAVITY: f32 = -30.0;
const TERMINAL_VELOCITY: f32 = -50.0;
const GROUND_FRICTION: f32 = 8.0;
const STOP_THRESHOLD: f32 = 0.05;

pub const ITEM_LIFETIME: f32 = 60.0;
pub const BLINK_START: f32 = 50.0;

/// Симуляция выпавших предметов: гравитация, столкновения с миром,
/// трение на земле, срок жизни и подбор в инвентарь.
///
/// `picked_net_ids` — куда складывать сетевые id подобранных предметов.
/// В мультиплеере подбор — это ЗАЯВКА серверу: клиент предсказывает
/// начисление, а хост подтверждает/отклоняет.
/// `require_net_id` — клиент: предметы без сетевого id (ещё не
/// подтверждённые сервером собственные дропы) подбирать нельзя — иначе
/// эхо спавна «воскресит» уже поднятый предмет.
#[allow(clippy::too_many_arguments)]
pub fn update(
    world: &mut archetypes::World,
    dt: f32,
    voxel_world: &VoxelWorld,
    player_pos: Vec3,
    inventory: &mut Inventory,
    mut picked_net_ids: Option<&mut Vec<i32>>,
    require_net_id: bool,
) {
    let pr = PICKUP_RANGE;
    let pickup_center_y = player_pos.y + 0.9;

    // Сетевые id предметов (для фильтрации неподтверждённых дропов).
    let net_ids: HashMap<archetypes::Entity, i32> = if require_net_id {
        let mut map = HashMap::new();
        let mut query = world.query::<&CNetItemId>();
        for (entity, net) in query.iter() {
            map.insert(entity, net.value);
        }
        map
    } else {
        HashMap::new()
    };

    let mut to_remove: HashSet<archetypes::Entity> = HashSet::new();
    // Отложенные подборы: обрабатываем после итерации (заем borrow мира).
    let mut pending_pickups: Vec<(archetypes::Entity, Option<ItemId>, BlockId, i32)> = Vec::new();

    {
        let mut query = world.query::<(&mut CItem, &mut CPosition, &mut CVelocity)>();
        for (entity, (item, pos, vel)) in query.iter() {
            item.age += dt;

            if item.age >= ITEM_LIFETIME {
                to_remove.insert(entity);
                continue;
            }

            vel.value = Vec3::new(vel.value.x, vel.value.y + GRAVITY * dt, vel.value.z);
            if vel.value.y < TERMINAL_VELOCITY {
                vel.value = Vec3::new(vel.value.x, TERMINAL_VELOCITY, vel.value.z);
            }

            let displacement = vel.value * dt;
            let mut steps = (displacement.length() / (ITEM_HALF_SIZE * 0.5)).ceil() as i32;
            if steps < 1 {
                steps = 1;
            }
            let step_disp = displacement / steps as f32;

            let mut grounded = false;
            for _ in 0..steps {
                pos.value = Vec3::new(pos.value.x + step_disp.x, pos.value.y, pos.value.z);
                if box_hits_world(pos.value, voxel_world) {
                    pos.value -= Vec3::new(step_disp.x, 0.0, 0.0);
                    vel.value = Vec3::new(0.0, vel.value.y, vel.value.z);
                }

                pos.value = Vec3::new(pos.value.x, pos.value.y + step_disp.y, pos.value.z);
                if box_hits_world(pos.value, voxel_world) {
                    if step_disp.y <= 0.0 {
                        let floor_y = (pos.value.y - ITEM_HALF_SIZE - 1e-4).floor() as i32;
                        pos.value =
                            Vec3::new(pos.value.x, floor_y as f32 + 1.0 + ITEM_HALF_SIZE, pos.value.z);
                        grounded = true;
                    } else {
                        pos.value = Vec3::new(pos.value.x, pos.value.y - step_disp.y, pos.value.z);
                    }
                    vel.value = Vec3::new(vel.value.x, 0.0, vel.value.z);
                }

                pos.value = Vec3::new(pos.value.x, pos.value.y, pos.value.z + step_disp.z);
                if box_hits_world(pos.value, voxel_world) {
                    pos.value -= Vec3::new(0.0, 0.0, step_disp.z);
                    vel.value = Vec3::new(vel.value.x, vel.value.y, 0.0);
                }
            }

            if grounded {
                let factor = (-GROUND_FRICTION * dt).exp();
                let mut vx = vel.value.x * factor;
                let mut vz = vel.value.z * factor;
                if vx * vx + vz * vz < STOP_THRESHOLD * STOP_THRESHOLD {
                    vx = 0.0;
                    vz = 0.0;
                }
                vel.value = Vec3::new(vx, vel.value.y, vz);
            }

            let dx = pos.value.x - player_pos.x;
            let dy = pos.value.y - pickup_center_y;
            let dz = pos.value.z - player_pos.z;
            if !inventory.is_creative()
                && item.age >= PICKUP_DELAY
                && dx * dx + dy * dy + dz * dz < pr * pr
            {
                if require_net_id {
                    let net_id = net_ids.get(&entity).copied().unwrap_or(-1);
                    if net_id < 0 {
                        continue; // ждём подтверждения спавна от сервера
                    }
                    if let Some(picked) = picked_net_ids.as_deref_mut() {
                        picked.push(net_id);
                    }
                }
                let item_id = if item.item != ItemId::None {
                    Some(item.item)
                } else {
                    None
                };
                pending_pickups.push((entity, item_id, item.block, item.count));
            }
        }
    }

    for (entity, item_id, block, count) in pending_pickups {
        match item_id {
            Some(id) => inventory.add_item(id, count),
            None => inventory.add_block(block, count),
        }
        to_remove.insert(entity);
    }

    for entity in to_remove {
        let _ = world.despawn(entity);
    }
}

fn box_hits_world(p: Vec3, world: &VoxelWorld) -> bool {
    let min_x = (p.x - ITEM_HALF_SIZE).floor() as i32;
    let min_y = (p.y - ITEM_HALF_SIZE).floor() as i32;
    let min_z = (p.z - ITEM_HALF_SIZE).floor() as i32;
    let max_x = (p.x + ITEM_HALF_SIZE).floor() as i32;
    let max_y = (p.y + ITEM_HALF_SIZE).floor() as i32;
    let max_z = (p.z + ITEM_HALF_SIZE).floor() as i32;

    for x in min_x..=max_x {
        for y in min_y..=max_y {
            for z in min_z..=max_z {
                let b = world.get_block(x, y, z);
                if BlockRegistry::has_collision(b) {
                    return true;
                }
            }
        }
    }
    false
}

/// C#: статический класс `ItemSystem` — обёртка над константами и
/// свободной функцией `update` этого модуля.
pub struct ItemSystem;

impl ItemSystem {
    pub const PICKUP_RANGE: f32 = crate::ecs::item_system::PICKUP_RANGE;
    pub const PICKUP_DELAY: f32 = crate::ecs::item_system::PICKUP_DELAY;
    pub const ITEM_LIFETIME: f32 = crate::ecs::item_system::ITEM_LIFETIME;
    pub const BLINK_START: f32 = crate::ecs::item_system::BLINK_START;

    #[allow(clippy::too_many_arguments)]
    pub fn update(
        world: &mut archetypes::World,
        dt: f32,
        voxel_world: &VoxelWorld,
        player_pos: Vec3,
        inventory: &mut Inventory,
        mut picked_net_ids: Option<&mut Vec<i32>>,
        require_net_id: bool,
    ) {
        update(
            world,
            dt,
            voxel_world,
            player_pos,
            inventory,
            picked_net_ids,
            require_net_id,
        );
    }
}
