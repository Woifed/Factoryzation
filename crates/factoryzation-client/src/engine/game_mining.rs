#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Перенос `Engine/Game.Mining.cs` — добыча блоков ЛКМ и установка РКМ
// (варианты дверей/плит/кристаллов/ступенек, предсказание + запрос
// серверу через RequestBlockChange).

use glam::Vec3;

use factoryzation_common::items::BlockId;
use factoryzation_common::world::{
    multiblock, BlockClassifier, BlockRegistry, ChunkMesher, Vector3Int,
};
use factoryzation_game::content::GameMode;
use factoryzation_game::ecs::CameraSyncSystem;
use factoryzation_game::world::VoxelWorld;

use super::Game;

/// C#: `Ray` (origin, direction, maxDistance).
struct Ray {
    origin: Vec3,
    direction: Vec3,
    max_distance: f32,
}

/// Результат raycast'а мира (C#: `out hitBlock, out normal, out point`).
struct RayHit {
    block: Vector3Int,
    normal: Vec3,
    point: Vec3,
}

impl Game {
    pub(crate) fn process_mining(&mut self, delta_time: f32) {
        if !self.mouse_captured || self.ecs.is_none() || self.world.is_none() {
            return;
        }
        if self.game_mode == GameMode::Spectator {
            self.mining_target = None;
            self.mining_progress = 0.0;
            return;
        }
        let left_down = self.mouse_buttons_down.contains(&winit::event::MouseButton::Left);
        let left_clicked = left_down && !self.last_left_button;
        self.last_left_button = left_down;
        let right_down = self.mouse_buttons_down.contains(&winit::event::MouseButton::Right);
        let right_clicked = right_down && !self.last_right_button;
        self.last_right_button = right_down;

        let holding_weapon = self.is_holding_weapon();
        CameraSyncSystem::set_aim_active(holding_weapon && right_down);
        if holding_weapon && self.weapon_renderer.is_some() {
            if self.is_holding_portal_gun() {
                if left_clicked {
                    self.handle_portal_gun_left_click();
                    self.fire_cooldown = 0.3;
                }
                if right_clicked {
                    self.handle_portal_gun_right_click();
                    self.fire_cooldown = 0.3;
                }
                return;
            }
            self.handle_weapon_actions(delta_time, left_down, left_clicked, right_down, right_clicked);
            return;
        }

        let ecs = self.ecs.clone().expect("ecs");
        let world = self.world.clone().expect("world");
        let eye = ecs.get_player_eye_position();
        let player_input = ecs.get_player_input();
        let player_gravity = ecs.get_player_gravity();
        let orientation =
            CameraSyncSystem::get_orientation(&player_input, -player_gravity.dir);
        let aim_dir = orientation.forward;

        if left_down {
            let ray = Ray {
                origin: eye.value,
                direction: aim_dir,
                max_distance: 6.0,
            };
            let hit = world.raycast(ray.origin, ray.direction, ray.max_distance);
            if let Some(hit) = hit {
                // Мультиблоки хранятся якорем: добыча/ломание по любой части
                // адресуются к якорю (например, верхняя половина двери → низ).
                let hit_block = world.resolve_multiblock_anchor(
                    hit.block.x,
                    hit.block.y,
                    hit.block.z,
                );
                if self
                    .pending_blocks
                    .is_pending(hit_block, self.total_time)
                {
                    self.mining_target = None;
                    self.mining_progress = 0.0;
                    return;
                }
                let block = world.get_block(hit_block.x, hit_block.y, hit_block.z);
                if !BlockRegistry::is_breakable(block) {
                    self.mining_target = None;
                    self.mining_progress = 0.0;
                    return;
                }
                if BlockClassifier::is_root(block) && self.game_mode != GameMode::Creative {
                    self.mining_target = None;
                    self.mining_progress = 0.0;
                    return;
                }
                if self.game_mode != GameMode::Creative
                    && BlockClassifier::is_tree_wood(block)
                    && self.has_adjacent_roots(hit_block.x, hit_block.y, hit_block.z)
                {
                    self.mining_target = None;
                    self.mining_progress = 0.0;
                    return;
                }
                if self.mining_target != Some(hit_block) {
                    self.mining_target = Some(hit_block);
                    self.mining_progress = 0.0;
                }

                if self.game_mode == GameMode::Creative {
                    if left_clicked {
                        if self.is_remote_client() {
                            self.send_action_break();
                            self.pending_blocks.track(hit_block, self.total_time);
                            // Предсказание: блок сразу в Air, серверное эхо лишь
                            // подтвердит (тем же Air) — без «моргания» до посылки.
                            self.apply_block_change_direct(
                                hit_block.x,
                                hit_block.y,
                                hit_block.z,
                                BlockId::Air,
                                0,
                                false,
                            );
                        } else {
                            self.break_block_with_tree_fall(hit_block.x, hit_block.y, hit_block.z);
                        }
                        self.mining_progress = 0.0;
                    } else {
                        self.mining_progress += delta_time;
                        if self.mining_progress >= Self::CREATIVE_INSTANT_MINE_TIME {
                            if self.is_remote_client() {
                                self.send_action_break();
                                self.pending_blocks.track(hit_block, self.total_time);
                                self.apply_block_change_direct(
                                    hit_block.x,
                                    hit_block.y,
                                    hit_block.z,
                                    BlockId::Air,
                                    0,
                                    false,
                                );
                            } else {
                                self.break_block_with_tree_fall(
                                    hit_block.x,
                                    hit_block.y,
                                    hit_block.z,
                                );
                            }
                            self.mining_progress = 0.0;
                        }
                    }
                } else {
                    let mut mining_time = world.get_block_mining_time(
                        hit_block.x,
                        hit_block.y,
                        hit_block.z,
                        ecs.get_player_tool_speed_multiplier(),
                    );
                    if mining_time <= 0.0 {
                        mining_time = Self::SURVIVAL_FALLBACK_MINE_TIME;
                    }
                    self.mining_progress += delta_time;
                    if self.mining_progress >= mining_time {
                        if self.is_remote_client() {
                            self.send_action_break();
                            self.pending_blocks.track(hit_block, self.total_time);
                            self.apply_block_change_direct(
                                hit_block.x,
                                hit_block.y,
                                hit_block.z,
                                BlockId::Air,
                                0,
                                false,
                            );
                        } else {
                            let broken_block =
                                world.get_block(hit_block.x, hit_block.y, hit_block.z);
                            let material =
                                world.get_material(hit_block.x, hit_block.y, hit_block.z);
                            self.break_block_with_tree_fall(hit_block.x, hit_block.y, hit_block.z);
                            let falling_active = self
                                .falling_tree
                                .as_ref()
                                .map(|f| f.active_count() > 0)
                                .unwrap_or(false);
                            if !falling_active {
                                let center = Vec3::new(
                                    hit_block.x as f32 + 0.5,
                                    hit_block.y as f32 + 0.5,
                                    hit_block.z as f32 + 0.5,
                                );
                                if !self.is_multiplayer || self.is_host {
                                    self.server_spawn_item_drop(broken_block, center, 1);
                                    if BlockClassifier::is_cover_target(broken_block)
                                        && material != BlockId::Air
                                    {
                                        self.server_spawn_item_drop(material, center, 1);
                                    }
                                }
                            }
                        }
                        self.mining_target = None;
                        self.mining_progress = 0.0;
                    }
                }
            } else {
                self.mining_target = None;
                self.mining_progress = 0.0;
            }
        } else {
            self.mining_target = None;
            self.mining_progress = 0.0;
        }

        if !right_clicked || self.inventory.is_none() {
            return;
        }
        // Установка блоков в мультиплеере НЕ отправляется как «Use»-действие:
        // раньше сервер пытался исполнить её через копию инвентаря клиента,
        // которая у него пуста и всегда survival — установка клиентом вообще
        // не работала. Теперь размещение вычисляется здесь и уходит через
        // RequestBlockChange (предсказание + надёжный запрос), а СЕРВЕР
        // валидирует каждое изменение: дистанция ≤8 м от своей позиции
        // игрока, границы мира, тип блока, заменяемость цели, защита корней.
        // Расход инвентаря — локальный по настоящему инвентарю клиента.
        let place_ray = Ray {
            origin: eye.value,
            direction: aim_dir,
            max_distance: 6.0,
        };
        let Some(place_hit) = world.raycast(place_ray.origin, place_ray.direction, place_ray.max_distance)
        else {
            return;
        };
        let hit_block_type = world.get_block(place_hit.block.x, place_hit.block.y, place_hit.block.z);
        if BlockClassifier::is_door(hit_block_type) {
            // Дверь — единый мультиблок-якорь: переключаем открытость одной
            // записью в якорь, обе половины открываются/закрываются вместе.
            let anchor = world.resolve_multiblock_anchor(
                place_hit.block.x,
                place_hit.block.y,
                place_hit.block.z,
            );
            let variant = world.get_variant(anchor.x, anchor.y, anchor.z);
            let toggled_variant = factoryzation_common::world::toggle_variant(
                hit_block_type,
                variant,
            );
            self.request_block_change(
                anchor.x,
                anchor.y,
                anchor.z,
                hit_block_type,
                toggled_variant,
                false,
                None,
            );
            return;
        }

        let selected_block = self
            .inventory
            .as_ref()
            .map(|inv| inv.get_block(self.selected_slot))
            .unwrap_or(BlockId::Air);
        if BlockClassifier::is_cover_target(hit_block_type) {
            let shift_held = self.is_key_pressed(winit::keyboard::KeyCode::ShiftLeft);
            if !shift_held {
                let has_block = self
                    .inventory
                    .as_ref()
                    .is_some_and(|inv| inv.has_block(self.selected_slot));
                if !has_block {
                    return;
                }
                if !BlockClassifier::is_cover_target(selected_block) {
                    if BlockClassifier::is_cover_material(selected_block)
                        && world.get_material(
                            place_hit.block.x,
                            place_hit.block.y,
                            place_hit.block.z,
                        ) == BlockId::Air
                    {
                        self.request_block_change(
                            place_hit.block.x,
                            place_hit.block.y,
                            place_hit.block.z,
                            selected_block,
                            0,
                            true,
                            Some(self.selected_slot),
                        );
                        if let Some(inv) = self.inventory.as_mut() {
                            inv.consume_block(self.selected_slot); // предсказание
                        }
                    }
                    return;
                }
            }
        }

        let place_x = place_hit.block.x + place_hit.normal.x as i32;
        let place_y = place_hit.block.y + place_hit.normal.y as i32;
        let place_z = place_hit.block.z + place_hit.normal.z as i32;
        let player_bounding_box = ecs.get_player_bounding_box();
        let mut would_intersect_player = false;
        let mut variant: u16 = 0;
        if selected_block != BlockId::Air
            && self
                .inventory
                .as_ref()
                .is_some_and(|inv| inv.has_block(self.selected_slot))
        {
            let hitbox = BlockRegistry::get_hitbox(selected_block);
            match selected_block {
                BlockId::Door => {
                    variant = multiblock::placement_variant(
                        selected_block,
                        place_hit.normal,
                        place_hit.point,
                        place_hit.block,
                    );
                }
                BlockId::HorizontalPlate => {
                    let ny = place_hit.normal.y as f32;
                    if ny > 0.5 {
                        variant = 0;
                    } else if ny < -0.5 {
                        variant = 1;
                    } else {
                        let top_offset = place_hit.point.y - place_hit.block.y as f32;
                        variant = if top_offset > 0.5 { 1 } else { 0 };
                    }
                }
                BlockId::VerticalPlate => {
                    let (nx, nz) = (place_hit.normal.x as f32, place_hit.normal.z as f32);
                    if nx > 0.5 {
                        variant = 0;
                    } else if nx < -0.5 {
                        variant = 1;
                    } else if nz > 0.5 {
                        variant = 2;
                    } else if nz < -0.5 {
                        variant = 3;
                    } else {
                        let offset_x = place_hit.point.x - (place_hit.block.x as f32 + 0.5);
                        let offset_z = place_hit.point.z - (place_hit.block.z as f32 + 0.5);
                        variant = if offset_x.abs() >= offset_z.abs() {
                            if offset_z < 0.0 {
                                2
                            } else {
                                3
                            }
                        } else if offset_x < 0.0 {
                            0
                        } else {
                            1
                        };
                    }
                }
                BlockId::Stair => {
                    let stair_upside_down = factoryzation_game::content::StairHelper::determine_stair_upside_down(
                        place_hit.normal,
                        place_hit.point,
                        place_hit.block,
                    );
                    let stair_dir = factoryzation_game::content::StairHelper::determine_stair_direction(
                        &world,
                        place_x,
                        place_y,
                        place_z,
                        aim_dir,
                        stair_upside_down,
                    );
                    variant = stair_dir | if stair_upside_down { 16 } else { 0 };
                }
                BlockId::Wedge => {
                    let wedge_upside_down = factoryzation_game::content::WedgeHelper::determine_wedge_upside_down(
                        place_hit.normal,
                        place_hit.point,
                        place_hit.block,
                    );
                    let wedge_dir = factoryzation_game::content::WedgeHelper::determine_wedge_direction(aim_dir);
                    variant = wedge_dir | if wedge_upside_down { 16 } else { 0 };
                }
                _ => {}
            }
            if multiblock::is_multiblock(selected_block) {
                let origin = Vector3Int::new(place_x, place_y, place_z);
                if multiblock::intersects_box(
                    selected_block,
                    variant,
                    origin,
                    &player_bounding_box,
                ) {
                    would_intersect_player = true;
                }
            } else {
                let placed_center = Vec3::new(place_x as f32, place_y as f32, place_z as f32);
                if let Some(shape) = hitbox.get_local_prism(variant) {
                    let local_player = factoryzation_common::world::AABB::new(
                        player_bounding_box.min - placed_center,
                        player_bounding_box.max - placed_center,
                    );
                    if shape.intersects_aabb(&local_player) {
                        would_intersect_player = true;
                    }
                } else {
                    let sub_boxes = hitbox.get_local_aabbs(variant);
                    for sub_box in sub_boxes {
                        let other = VoxelWorld::aabb_from_min_max(
                            placed_center + sub_box.min,
                            placed_center + sub_box.max,
                        );
                        if player_bounding_box.intersects(&other) {
                            would_intersect_player = true;
                            break;
                        }
                    }
                }
            }
        }
        let has_block = self
            .inventory
            .as_ref()
            .is_some_and(|inv| inv.has_block(self.selected_slot));
        let place_allowed = if multiblock::is_multiblock(selected_block) {
            let origin = Vector3Int::new(place_x, place_y, place_z);
            multiblock::all_parts_replaceable(selected_block, origin, |x, y, z| {
                world.get_block(x, y, z)
            })
        } else {
            BlockClassifier::is_replaceable(world.get_block(place_x, place_y, place_z))
        };
        if would_intersect_player
            || selected_block == BlockId::Air
            || !has_block
            || !place_allowed
        {
            return;
        }

        match selected_block {
            BlockId::Door => {
                self.request_block_change(
                    place_x,
                    place_y,
                    place_z,
                    selected_block,
                    variant,
                    false,
                    Some(self.selected_slot),
                );
            }
            BlockId::HorizontalPlate => {
                let ny = place_hit.normal.y as f32;
                let plate_variant = if ny > 0.5 {
                    0
                } else if ny < -0.5 {
                    1
                } else {
                    let top_offset = place_hit.point.y - place_hit.block.y as f32;
                    if top_offset > 0.5 {
                        1
                    } else {
                        0
                    }
                };
                self.request_block_change(
                    place_x,
                    place_y,
                    place_z,
                    selected_block,
                    plate_variant,
                    false,
                    Some(self.selected_slot),
                );
            }
            BlockId::VerticalPlate => {
                let (nx, nz) = (place_hit.normal.x as f32, place_hit.normal.z as f32);
                let plate_variant = if nx > 0.5 {
                    0
                } else if nx < -0.5 {
                    1
                } else if nz > 0.5 {
                    2
                } else if nz < -0.5 {
                    3
                } else {
                    let offset_x = place_hit.point.x - (place_hit.block.x as f32 + 0.5);
                    let offset_z = place_hit.point.z - (place_hit.block.z as f32 + 0.5);
                    if offset_x.abs() >= offset_z.abs() {
                        if offset_z < 0.0 {
                            2
                        } else {
                            3
                        }
                    } else if offset_x < 0.0 {
                        0
                    } else {
                        1
                    }
                };
                self.request_block_change(
                    place_x,
                    place_y,
                    place_z,
                    selected_block,
                    plate_variant,
                    false,
                    Some(self.selected_slot),
                );
            }
            BlockId::Crystal => {
                // Кристалл крепится к той грани, на которую кликнули: вариант =
                // направление нормали (0:+Y пол, 1:-Y потолок, 2/3:±X, 4/5:±Z).
                let crystal_variant = if place_hit.normal.y > 0 {
                    0
                } else if place_hit.normal.y < 0 {
                    1
                } else if place_hit.normal.x > 0 {
                    2
                } else if place_hit.normal.x < 0 {
                    3
                } else if place_hit.normal.z > 0 {
                    4
                } else if place_hit.normal.z < 0 {
                    5
                } else {
                    // Диагональное попадание — грань по ближайшей оси точки клика.
                    let off_x = place_hit.point.x - (place_hit.block.x as f32 + 0.5);
                    let off_y = place_hit.point.y - place_hit.block.y as f32;
                    let off_z = place_hit.point.z - (place_hit.block.z as f32 + 0.5);
                    let (ax, ay, az) = (off_x.abs(), off_y.abs(), off_z.abs());
                    if ay >= ax && ay >= az {
                        if off_y < 0.0 {
                            1
                        } else {
                            0
                        }
                    } else if ax >= az {
                        if off_x < 0.0 {
                            3
                        } else {
                            2
                        }
                    } else if off_z < 0.0 {
                        5
                    } else {
                        4
                    }
                };
                self.request_block_change(
                    place_x,
                    place_y,
                    place_z,
                    selected_block,
                    crystal_variant,
                    false,
                    Some(self.selected_slot),
                );
            }
            BlockId::Stair => {
                let stair_upside_down = factoryzation_game::content::StairHelper::determine_stair_upside_down(
                    place_hit.normal,
                    place_hit.point,
                    place_hit.block,
                );
                let stair_dir = factoryzation_game::content::StairHelper::determine_stair_direction(
                    &world,
                    place_x,
                    place_y,
                    place_z,
                    aim_dir,
                    stair_upside_down,
                );
                let stair_variant = stair_dir | if stair_upside_down { 16 } else { 0 };
                self.request_block_change(
                    place_x,
                    place_y,
                    place_z,
                    selected_block,
                    stair_variant,
                    false,
                    Some(self.selected_slot),
                );
            }
            BlockId::Wedge => {
                let wedge_upside_down = factoryzation_game::content::WedgeHelper::determine_wedge_upside_down(
                    place_hit.normal,
                    place_hit.point,
                    place_hit.block,
                );
                let wedge_dir = factoryzation_game::content::WedgeHelper::determine_wedge_direction(aim_dir);
                let wedge_variant = wedge_dir | if wedge_upside_down { 16 } else { 0 };
                self.request_block_change(
                    place_x,
                    place_y,
                    place_z,
                    selected_block,
                    wedge_variant,
                    false,
                    Some(self.selected_slot),
                );
            }
            _ => {
                self.request_block_change(
                    place_x,
                    place_y,
                    place_z,
                    selected_block,
                    0,
                    false,
                    Some(self.selected_slot),
                );
            }
        }
        if let Some(inv) = self.inventory.as_mut() {
            inv.consume_block(self.selected_slot); // предсказание: сервер подтвердит или откатит снапшотом
        }
    }

    /// Валидная цель установки мультиблока под прицелом: те же проверки,
    /// что и у ПКМ (заменяемость всех клеток, пересечение игрока, приоритет
    /// переключения двери/покрытия). Возвращает (позиция якоря, блок, variant).
    pub(crate) fn compute_block_preview_target(&self) -> Option<(Vector3Int, BlockId, u16)> {
        if !self.mouse_captured || self.ecs.is_none() || self.world.is_none() {
            return None;
        }
        if self.game_mode == GameMode::Spectator || self.is_holding_weapon() {
            return None;
        }
        let inv = self.inventory.as_ref()?;
        let selected_block = inv.get_block(self.selected_slot);
        if !multiblock::is_multiblock(selected_block) || !inv.has_block(self.selected_slot) {
            return None;
        }
        let world = self.world.as_ref()?;
        let ecs = self.ecs.as_ref()?;
        let eye = ecs.get_player_eye_position();
        let player_input = ecs.get_player_input();
        let player_gravity = ecs.get_player_gravity();
        let orientation =
            CameraSyncSystem::get_orientation(&player_input, -player_gravity.dir);
        let aim_dir = orientation.forward;
        let place_hit = world.raycast(eye.value, aim_dir, 6.0)?;
        let hit_block_type =
            world.get_block(place_hit.block.x, place_hit.block.y, place_hit.block.z);
        // ПКМ по двери переключает её, а не ставит новый блок.
        if BlockClassifier::is_door(hit_block_type) {
            return None;
        }
        if BlockClassifier::is_cover_target(hit_block_type) {
            let shift_held = self.is_key_pressed(winit::keyboard::KeyCode::ShiftLeft);
            if !shift_held && !BlockClassifier::is_cover_target(selected_block) {
                return None;
            }
        }
        let place_x = place_hit.block.x + place_hit.normal.x;
        let place_y = place_hit.block.y + place_hit.normal.y;
        let place_z = place_hit.block.z + place_hit.normal.z;
        let origin = Vector3Int::new(place_x, place_y, place_z);
        let variant = multiblock::placement_variant(
            selected_block,
            place_hit.normal,
            place_hit.point,
            place_hit.block,
        );
        if !multiblock::all_parts_replaceable(selected_block, origin, |x, y, z| {
            world.get_block(x, y, z)
        }) {
            return None;
        }
        let player_bounding_box = ecs.get_player_bounding_box();
        if multiblock::intersects_box(selected_block, variant, origin, &player_bounding_box) {
            return None;
        }
        Some((origin, selected_block, variant))
    }

    pub(crate) fn update_block_preview(&mut self) {
        let target = self.compute_block_preview_target();
        match target {
            None => self.clear_block_preview(),
            Some((pos, block, variant)) => {
                let key = (pos, block, variant);
                if self.block_preview_key == Some(key) {
                    return;
                }
                let Some(renderer) = self.renderer.clone() else {
                    return;
                };
                let Some(world) = self.world.clone() else {
                    return;
                };
                let get_world_block = |x: i32, y: i32, z: i32| world.get_block(x, y, z);
                let mesh =
                    ChunkMesher::generate_block_mesh(block, variant, &get_world_block);
                renderer.upload_block_preview(
                    &mesh,
                    Vec3::new(pos.x as f32, pos.y as f32, pos.z as f32),
                );
                self.block_preview_key = Some(key);
            }
        }
    }

    pub(crate) fn clear_block_preview(&mut self) {
        if self.block_preview_key.take().is_some() {
            if let Some(renderer) = self.renderer.as_ref() {
                renderer.clear_block_preview();
            }
        }
    }

    pub(crate) fn is_remote_client(&self) -> bool {
        self.is_multiplayer && self.multiplayer.is_some() && !self.is_host
    }
}
