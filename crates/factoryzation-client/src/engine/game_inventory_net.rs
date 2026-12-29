#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Перенос `Engine/Game.InventoryNet.cs` — сервер-авторитет инвентаря:
// операции UI клиента исполняются хостом на своей копии, дропы/подборы
// валидируются, реестр сетевых предметов (netId → сущность).

use std::collections::HashMap;

use glam::Vec3;

use factoryzation_common::ecs::components::{CItem, CNetItemId, CPosition};
use factoryzation_common::items::{
    BlockId, CreativeStorage, Inventory, InventoryActionPacket, InventoryOpType, ItemId, Storage,
};
use factoryzation_common::networking::{InventorySnapshotPacket, ItemDropPacket};
use factoryzation_game::content::GameMode;
use factoryzation_game::ecs::ItemSystem;

use super::Game;

/// Сколько секунд предсказанный дроп ждёт «усыновления» эхом от хоста.
const PENDING_DROP_ADOPT_SECONDS: f32 = 5.0;

impl Game {
    // ===================== ИНВЕНТАРЬ: СЕРВЕР — АВТОРИТЕТ =====================
    // Клиент не имеет права добавлять/убирать предметы напрямую. Любая его
    // правка — ПРЕДСКАЗАНИЕ, которое живёт до прихода InventorySnapshot от
    // сервера (перезаписывает всё содержимое). Все реальные изменения
    // (операции UI, списание при установке блоков, дропы, подбор) выполняет
    // только хост над своей копией инвентаря игрока.

    pub(crate) fn process_inventory_authority(&mut self) {
        if self.multiplayer.is_none() || !self.is_host {
            return;
        }
        self.process_inventory_actions();
        self.process_item_drop_requests();
        self.process_item_pickup_claims();
    }

    /// Операции UI клиента над СВОИМ инвентарём. Сервер исполняет те же
    /// методы на своей копии (детерминизм Storage гарантирует одинаковый
    /// результат), затем всегда высылает снапшот — он же является откатом,
    /// если операция была невалидна.
    fn process_inventory_actions(&mut self) {
        let mut actions = Vec::new();
        if let Some(mp) = self.multiplayer.as_mut() {
            while let Some((player_id, action)) = mp.try_dequeue_inventory_action() {
                actions.push((player_id, action));
            }
        }
        for (player_id, action) in actions {
            let Some(mut inv) = self.ecs().get_player_inventory_by_id(player_id) else {
                continue;
            };
            let mode = self.get_player_game_mode(player_id);
            let creative = mode == GameMode::Creative;
            match action.op {
                InventoryOpType::ClickSlot => {
                    if action.right {
                        inv.pick_up_slot_right(action.slot as i32);
                    } else {
                        inv.pick_up_slot(action.slot as i32);
                    }
                }
                InventoryOpType::TakeCreative => {
                    if !creative {
                        continue; // каталог открыт только в креативе
                    }
                    if self.server_creative_catalog.is_none() {
                        self.server_creative_catalog = Some(CreativeStorage::create());
                    }
                    let mut catalog = self.server_creative_catalog.clone().unwrap();
                    inv.take_from_storage(&mut catalog, action.slot as usize, action.right);
                }
                InventoryOpType::DragPlace => {
                    let mut grid = inv.grid().clone();
                    inv.place_drag(&mut grid, action.slot as i32, action.count as i32);
                }
                InventoryOpType::Gather => {
                    inv.gather_held();
                    if creative {
                        if self.server_creative_catalog.is_none() {
                            self.server_creative_catalog = Some(CreativeStorage::create());
                        }
                        let mut catalog = self.server_creative_catalog.clone().unwrap();
                        inv.gather_from_other(&mut catalog);
                    }
                }
                InventoryOpType::ClearHeld => {
                    if creative {
                        inv.clear_held();
                    }
                }
            }
            self.ecs().set_player_inventory_by_id(player_id, inv);
            self.send_player_inventory_snapshot(player_id);
        }
    }

    /// Клиентская ЗАЯВКА на выброс предметов: проверяем по авторитетному
    /// инвентарю, что игрок реально ими располагает, списываем ровно столько,
    /// сколько есть, и только потом спавним предмет в мире.
    fn process_item_drop_requests(&mut self) {
        let mut requests = Vec::new();
        if let Some(mp) = self.multiplayer.as_mut() {
            while let Some((dropper_id, request)) = mp.try_dequeue_item_drop_request() {
                requests.push((dropper_id, request));
            }
        }
        for (dropper_id, request) in requests {
            if !self.ecs().player_exists(dropper_id) {
                continue;
            }
            let count = request.count.clamp(1, 64);
            let Some(mut inv) = self.ecs().get_player_inventory_by_id(dropper_id) else {
                continue;
            };
            let creative = self.get_player_game_mode(dropper_id) == GameMode::Creative;
            if creative {
                // Креатив: предметы бесконечны, списывать нечего — но и
                // дропать бесконечные стеки в мир запрещаем (как и в одиночке).
                continue;
            }
            let available = inv.count_of(request.block, request.item);
            if available <= 0 {
                continue; // дюп-атака: предмета нет — отказ, эха не будет
            }
            let granted = count.min(available);
            inv.deduct_items(request.block, request.item, granted);
            self.ecs().set_player_inventory_by_id(dropper_id, inv);
            self.send_player_inventory_snapshot(dropper_id);

            let mut velocity = request.velocity;
            let rx = (self.spray_rng.next_f32() - 0.5) * 0.3;
            let rz = (self.spray_rng.next_f32() - 0.5) * 0.3;
            velocity = Vec3::new(velocity.x + rx, velocity.y, velocity.z + rz);
            let net_id = self
                .multiplayer
                .as_mut()
                .map(|m| m.next_net_item_id())
                .unwrap_or(0);
            self.spawn_networked_item(
                request.position,
                request.block,
                request.item,
                granted,
                velocity,
                net_id,
            );
            if let Some(mp) = self.multiplayer.as_mut() {
                let packet = ItemDropPacket::new(
                    request.position,
                    request.block,
                    request.item,
                    granted,
                    velocity,
                    net_id,
                );
                mp.send_item_drop(&packet);
            }
        }
    }

    /// Заявка на подбор: предмет должен ещё существовать и лежать рядом с
    /// СЕРВЕРНОЙ позицией подобравшего. Начисление делается в авторитетную
    /// копию, всем рассылается удаление, подобравшему — свежий снапшот.
    fn process_item_pickup_claims(&mut self) {
        let mut claims = Vec::new();
        if let Some(mp) = self.multiplayer.as_mut() {
            while let Some((claimer_id, net_id)) = mp.try_dequeue_item_pickup_claim() {
                claims.push((claimer_id, net_id));
            }
        }
        for (claimer_id, net_id) in claims {
            let Some(mut inv) = self.ecs().get_player_inventory_by_id(claimer_id) else {
                continue;
            };
            let entity = match self.net_items.get(&net_id).copied() {
                Some(e) if self.ecs().is_entity_alive(e) => e,
                _ => {
                    self.send_player_inventory_snapshot(claimer_id); // откат предсказания
                    continue;
                }
            };
            let item = self.ecs().get_entity_component::<CItem>(entity);
            let pos = self.ecs().get_entity_component::<CPosition>(entity).value;
            let max_claim_dist = ItemSystem::PICKUP_RANGE * 2.5;
            let player_pos = self.ecs().get_player_position_by_id(claimer_id);
            let dy = pos.y - (player_pos.y + 0.9);
            let dist_sq = pos.distance_squared(player_pos);
            // Дистанция по горизонтали + допуск по вертикали (у клиента центр
            // подбора поднят на 0.9 м, а предмет мог уже сдвинуться физикой).
            let close = dist_sq < max_claim_dist * max_claim_dist && dy.abs() < max_claim_dist;
            if !close || item.age < ItemSystem::PICKUP_DELAY {
                self.send_player_inventory_snapshot(claimer_id); // слишком далеко — отказ
                continue;
            }
            self.net_items.remove(&net_id);
            self.ecs().destroy_entity(entity);
            if item.item != ItemId::None {
                inv.add_item(item.item, item.count);
            } else {
                inv.add_block(item.block, item.count);
            }
            self.ecs().set_player_inventory_by_id(claimer_id, inv);
            self.send_player_inventory_snapshot(claimer_id);
            if let Some(mp) = self.multiplayer.as_mut() {
                mp.send_item_remove(net_id);
            }
        }
    }

    /// Выслать игроку авторитетное состояние его инвентаря.
    pub(crate) fn send_player_inventory_snapshot(&mut self, player_id: i32) {
        if self.multiplayer.is_none() || !self.is_host {
            return;
        }
        let Some(inv) = self.ecs().get_player_inventory_by_id(player_id) else {
            return;
        };
        let snapshot = InventorySnapshotPacket::new(
            inv.get_grid_blocks(),
            inv.get_grid_items(),
            inv.get_grid_counts(),
            inv.held_block(),
            inv.held_item(),
            inv.held_count(),
        );
        if let Some(mp) = self.multiplayer.as_mut() {
            mp.send_inventory_snapshot(player_id, &snapshot);
        }
    }

    /// Инициализация/пересоздание инвентаря игрока на сервере при смене
    /// режима или первом спавне. Зеркалит то, что StartGame делает
    /// локальному игроку в одиночной игре.
    pub(crate) fn setup_player_inventory(&mut self, player_id: i32, mode: GameMode) {
        let Some(mut inv) = self.ecs().get_player_inventory_by_id(player_id) else {
            return;
        };
        inv.set_mode(mode);
        if mode == GameMode::Creative && !inv.has_content(0) {
            // Первый вход в креатив с пустой сеткой — стандартный набор.
            inv.set_hotbar_blocks(&[
                BlockId::Dustone,
                BlockId::Dirt,
                BlockId::Grass,
                BlockId::Wood,
                BlockId::Leaves,
                BlockId::Sand,
                BlockId::Glass,
                BlockId::Water,
                BlockId::DoorDown,
            ]);
            inv.set_slot_item(0, ItemId::MP5, 1);
        }
        self.ecs().set_player_inventory_by_id(player_id, inv);
        self.send_player_inventory_snapshot(player_id);
    }

    // ========================= ПРЕДМЕТЫ В МИРЕ =========================

    /// Спавн предмета с сетевым id. Хост: регистрирует в реестре. Клиент:
    /// предсказанный спавн без id — настоящий придёт эхом от хоста.
    /// Возвращает созданную сущность (для отслеживания предсказаний).
    pub(crate) fn spawn_networked_item(
        &mut self,
        position: Vec3,
        block: BlockId,
        item: ItemId,
        count: i32,
        velocity: Vec3,
        net_id: i32,
    ) -> arch::Entity {
        if self.ecs.is_none() || count <= 0 {
            return arch::Entity::DANGLING;
        }
        let e = if block != BlockId::Air {
            self.ecs().create_item_block(position, block, count, velocity)
        } else if item != ItemId::None {
            self.ecs().create_item_item(position, item, count, velocity)
        } else {
            return arch::Entity::DANGLING;
        };
        self.ecs().add_net_item_id(e, net_id);
        if net_id > 0 {
            self.net_items.insert(net_id, e);
        }
        e
    }

    /// Хост-версия блочного дропа (поломанные блоки, деревья).
    pub(crate) fn server_spawn_item_drop(&mut self, block: BlockId, center: Vec3, count: i32) {
        if block == BlockId::Air || self.ecs.is_none() {
            return;
        }
        let x = (self.spray_rng.next_f32() - 0.5) * 2.5;
        let z = (self.spray_rng.next_f32() - 0.5) * 2.5;
        let y = 3.0 + self.spray_rng.next_f32() * 1.5;
        let velocity = Vec3::new(x, y, z);
        if self.is_multiplayer && self.multiplayer.is_some() && !self.is_host {
            return; // клиенты никогда не спавнят дропы сами
        }
        let mut net_id = 0;
        if self.is_multiplayer && self.multiplayer.is_some() {
            net_id = self
                .multiplayer
                .as_mut()
                .map(|m| m.next_net_item_id())
                .unwrap_or(0);
            self.spawn_networked_item(center, block, ItemId::None, count, velocity, net_id);
            if let Some(mp) = self.multiplayer.as_mut() {
                let packet = ItemDropPacket::new(
                    center,
                    block,
                    ItemId::None,
                    count,
                    velocity,
                    net_id,
                );
                mp.send_item_drop(&packet);
            }
            return;
        }
        self.spawn_networked_item(center, block, ItemId::None, count, velocity, net_id);
    }

    /// Клиент: применить авторитетный спавн предмета — «усыновить» своё
    /// предсказанное существо или создать новое.
    pub(crate) fn adopt_or_spawn_authoritative_item(&mut self, drop: &ItemDropPacket) {
        if self.ecs.is_none() {
            return;
        }
        if drop.net_id <= 0 {
            return;
        }
        if self.net_items.contains_key(&drop.net_id) {
            return; // дубль пакета
        }

        let mut adopt_index = None;
        for (i, p) in self.pending_own_drops.iter().enumerate() {
            if self.total_time - p.time > PENDING_DROP_ADOPT_SECONDS {
                continue;
            }
            if p.block != drop.block || p.item != drop.item || p.count != drop.count {
                continue;
            }
            if p.position.distance_squared(drop.position) > 1.5 * 1.5 {
                continue;
            }
            if !self.ecs().is_entity_alive(p.entity) {
                continue;
            }
            adopt_index = Some(i);
            break;
        }
        if let Some(i) = adopt_index {
            let p = self.pending_own_drops.remove(i);
            self.ecs().add_net_item_id(p.entity, drop.net_id);
            self.net_items.insert(drop.net_id, p.entity);
            return;
        }
        self.spawn_networked_item(
            drop.position,
            drop.block,
            drop.item,
            drop.count,
            drop.velocity,
            drop.net_id,
        );
    }

    /// Клиент: отправить операцию над своим инвентарём серверу. Локальная
    /// правка уже сделана как предсказание; снапшот от сервера подтвердит
    /// её или откатит. Хост/одиночка ничего не шлют — его копия и так
    /// авторитетна.
    pub(crate) fn send_inventory_op(&mut self, action: InventoryActionPacket) {
        if self.multiplayer.is_none() || self.is_host {
            return;
        }
        if let Some(mp) = self.multiplayer.as_mut() {
            mp.send_inventory_action(&action);
        }
    }

    /// Удалить сетевой предмет по id (эхо чужого подбора).
    pub(crate) fn destroy_networked_item_entity(&mut self, net_id: i32) {
        let Some(e) = self.net_items.remove(&net_id) else {
            return;
        };
        if self.ecs.is_some() && self.ecs().is_entity_alive(e) {
            self.ecs().destroy_entity(e);
        }
    }

    // ===================== КЛИЕНТ: ПРЕДСКАЗАНИЕ ПОДБОРА =====================

    pub(crate) fn collect_picked_net_ids(&mut self) -> Vec<i32> {
        if self.multiplayer.is_none() {
            return Vec::new();
        }
        self.picked_net_ids.clear();
        std::mem::take(&mut self.picked_net_ids)
    }

    pub(crate) fn require_net_id_for_pickup(&self) -> bool {
        self.multiplayer.is_some() && !self.is_host
    }

    pub(crate) fn process_picked_items(&mut self, picked: &[i32]) {
        if picked.is_empty() || self.multiplayer.is_none() {
            return;
        }
        for &net_id in picked {
            if self.is_host {
                // Хост подобрал сам — его инвентарь и так авторитетен,
                // остаётся изъять id из реестра и сообщить клиентам.
                if self.net_items.remove(&net_id).is_some() {
                    if let Some(mp) = self.multiplayer.as_mut() {
                        mp.send_item_remove(net_id);
                    }
                }
            } else {
                // Клиент: начисление уже предсказано локально, шлём заявку.
                // Если сервер отклонит (предмет забрали раньше) — снапшот
                // откатит содержимое инвентаря.
                if let Some(mp) = self.multiplayer.as_mut() {
                    mp.send_item_pickup_claim(net_id);
                }
            }
        }
    }

    /// Клиент: чистить предсказанные дропы, которые сервер так и не
    /// подтвердил (отказ по инвентарю/креатив) — иначе «призраки» навсегда
    /// остаются лежать в мире.
    pub(crate) fn purge_expired_pending_drops(&mut self) {
        if self.pending_own_drops.is_empty() || self.ecs.is_none() {
            return;
        }
        let mut expired = Vec::new();
        self.pending_own_drops.retain(|p| {
            if self.total_time - p.time <= PENDING_DROP_ADOPT_SECONDS {
                true
            } else {
                expired.push(p.entity);
                false
            }
        });
        for entity in expired {
            if self.ecs().is_entity_alive(entity) {
                self.ecs().destroy_entity(entity);
            }
        }
    }
}

/// Чтобы типы из game_combat_mining были видны (поля PendingOwnDrop).
#[allow(unused_imports)]
use super::game_combat_mining::PendingOwnDrop as _;

/// Локальная заглушка: `Storage` из game_inventory (для каталога).
#[allow(dead_code)]
fn _storage_type(_: &Storage) {}
