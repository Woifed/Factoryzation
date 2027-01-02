#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Перенос `Engine/Game.Multiplayer.cs` — спавн/ресайкл, выстрелы,
// BlockChange-пайплайн (предсказание → запрос → авторитет), старт/выход
// мультиплеера, режимы игроков и валидация ломания.

use std::collections::VecDeque;

use glam::{Vec3, Vec4};

use factoryzation_common::ecs::components::{CHealth, CMoveInput, CPlayerScale, CPosition};
use factoryzation_common::items::BlockId;
use factoryzation_common::networking::{
    BlockChangePacket, PlayerActionType, PlayerActionPacket, RespawnPacket,
};
use factoryzation_common::world::{BlockClassifier, CrystalAttachment, Vector3Int};
use factoryzation_game::content::GameMode;
use factoryzation_game::ecs::CameraSyncSystem;
use factoryzation_game::world::VoxelWorld;
use factoryzation_server::networking::MultiplayerPeer;

use super::Game;

const TRACER_COLOR: Vec4 = Vec4::new(1.0, 0.85, 0.35, 0.9);

impl Game {
    pub(crate) fn tick_respawn(&mut self, delta_time: f32) {
        if self.ecs.is_none() {
            return;
        }

        // Обработка запросов на спавн от клиентов (хост только)
        if self.is_host && self.multiplayer.is_some() {
            let mut requests = Vec::new();
            if let Some(mp) = self.multiplayer.as_mut() {
                while let Some(r) = mp.try_dequeue_spawn_request() {
                    requests.push(r);
                }
            }
            for request in requests {
                let spawn = self.get_deterministic_spawn(request.player_id);
                if !self.ecs().player_exists(request.player_id) {
                    let mode = self.get_player_game_mode(request.player_id);
                    self.ecs().create_player(spawn, request.player_id, mode);
                    // Авторитетная инициализация инвентаря нового игрока
                    // (режим по умолчанию / креатив-набор) + снапшот клиенту.
                    self.setup_player_inventory(request.player_id, mode);
                }
                self.ecs().respawn_player(request.player_id, spawn);
                if let Some(mp) = self.multiplayer.as_mut() {
                    mp.send_respawn(request.player_id, spawn);
                }
                // Игрок в новом месте: мир хоста мог ещё не иметь там чанков
                // (gen-стриминг крутился вокруг старой позиции). Сбрасываем его
                // «уже всё отослано» фингерпринт и кэш «весь круг загружен» —
                // иначе поток чанков не рестартнёт и клиент упадёт в пустоту.
                self.chunk_broadcast.reset_player(request.player_id);
                if let Some(world) = self.world.as_ref() {
                    world.reset_streaming_cursors();
                }
            }
        }

        for id in self.ecs().player_ids() {
            if !self.ecs().is_entity_alive_player(id) {
                continue;
            }
            if !self.ecs().is_player_dead_by_id(id) {
                continue;
            }
            let mut timer = self.ecs().get_player_respawn_timer(id);
            timer -= delta_time;
            if timer <= 0.0 {
                let spawn = self.get_deterministic_spawn(id);
                self.ecs().respawn_player(id, spawn);
                if let Some(mp) = self.multiplayer.as_mut() {
                    mp.send_respawn(id, spawn);
                }
            } else {
                self.ecs().set_player_respawn_timer(id, timer);
            }
        }
    }

    pub(crate) fn record_player_history(&mut self, time: f32) {
        if self.ecs.is_none() || self.shot_resolver.is_none() {
            return;
        }
        let mut records = Vec::new();
        {
            let ecs = self.ecs.as_ref().expect("ecs");
            for id in ecs.player_ids() {
                if ecs.is_player_dead_by_id(id) {
                    continue;
                }
                let player_pos = ecs.get_player_position_by_id(id);
                let input = ecs.get_player_input_by_id(id);
                let scale = ecs.get_player_scale_by_id(id);
                let scale_factor = scale.value;
                let height = (if input.crouch_held {
                    collision_crouch_height()
                } else {
                    collision_default_height()
                }) * scale_factor;
                let width = collision_default_width() * scale_factor;
                records.push((id, player_pos, height, width));
            }
        }
        if let Some(resolver) = self.shot_resolver.as_mut() {
            for (id, player_pos, height, width) in records {
                resolver.record(id, time, player_pos, height, width);
            }
        }
    }

    pub(crate) fn resolve_shots(&mut self) {
        if self.ecs.is_none() || self.multiplayer.is_none() {
            return;
        }
        let mut shots = Vec::new();
        if let Some(mp) = self.multiplayer.as_mut() {
            while let Some(s) = mp.try_dequeue_shot() {
                shots.push(s);
            }
        }
        let local_id = self
            .multiplayer
            .as_ref()
            .map(|m| m.local_player_id())
            .unwrap_or(0);
        for shot in shots {
            if self.is_host {
                let total_time = self.total_time;
                let Some(resolver) = self.shot_resolver.as_mut() else {
                    continue;
                };
                let Some(ecs) = self.ecs.as_ref() else {
                    continue;
                };
                let Some(peer) = self.multiplayer.as_ref() else {
                    continue;
                };
                let world = self.world.as_deref();
                // Авторитетное разрешение: сервер строит луч из своего
                // состояния стрелка, отматывает жертв на момент выстрела и
                // применяет урон.
                let resolution = resolver.resolve(ecs, world, peer, &shot, total_time);
                if !resolution.alive {
                    continue;
                }
                let start = resolution.origin + resolution.direction * 0.6;

                // Don't redraw the local shooter's own tracer (already drawn
                // in SpawnShotTracer).
                if self.tracer_renderer.is_some() && shot.shooter_id != local_id {
                    if let Some(tracer) = self.tracer_renderer.as_mut() {
                        tracer.spawn(start, resolution.trace_end, TRACER_COLOR, 0.09);
                    }
                }
                continue;
            }

            // Клиент: рисуем трассер по присланному выстрелу для всех
            // наблюдателей.
            let client_start = shot.origin + shot.direction * 0.6;
            let client_end = shot.origin + shot.direction * 1000.0;
            if self.tracer_renderer.is_some() && shot.shooter_id != local_id {
                if let Some(tracer) = self.tracer_renderer.as_mut() {
                    tracer.spawn(client_start, client_end, TRACER_COLOR, 0.09);
                }
            }
        }
    }

    pub(crate) fn on_world_block_changed(
        &mut self,
        x: i32,
        y: i32,
        z: i32,
        block: BlockId,
        variant: u16,
        is_material: bool,
    ) {
        if self.applying_remote_block_change {
            return;
        }
        if self.is_multiplayer && self.multiplayer.is_some() && self.is_host {
            // Рассылаем только локальные изменения мира на хосте (падающие
            // деревья, взрывы, рост саженцев и т.д.). Блоки, сломанные по
            // запросу клиента, уже были отправлены ему через
            // SendBlockChange внутри ApplyClientBlockChange — не дублируем.
            if self.broadcast_suppressor.try_consume(x, y, z) {
                return;
            }
            if let Some(mp) = self.multiplayer.as_mut() {
                let local_id = mp.local_player_id();
                let packet = BlockChangePacket::new(
                    local_id, x, y, z, block, variant, is_material, -1,
                );
                mp.send_block_change(&packet);
            }
        }
    }

    // ХОСТ: применить BlockChange от клиента — вся авторитетная логика
    // (валидация координат, подавление эха, ретрансляция, дропы) живёт в
    // Factoryzation.Server.Hosting.HostBlockChangeService.
    pub(crate) fn apply_client_block_change(&mut self, block: &BlockChangePacket) {
        if self.host_block_changes.is_none() {
            return;
        }
        self.pending_blocks.clear(Vector3Int::new(block.x, block.y, block.z));
        let drops = {
            let world = self.world.as_deref().expect("world");
            let peer = self.multiplayer.as_ref().expect("multiplayer");
            self.host_block_changes
                .as_mut()
                .unwrap()
                .apply(world, peer, &mut self.broadcast_suppressor, block)
        };
        for (b, pos, count) in drops {
            self.server_spawn_item_drop(b, pos, count);
        }
    }

    pub(crate) fn apply_remote_block_change(&mut self, block: &BlockChangePacket) {
        if self.world.is_none() {
            return;
        }
        // Клиент: применяет пакет от хоста. Хост: применяет своё локальное
        // изменение (fallback для кода, который не различает направление).
        self.applying_remote_block_change = true;
        let resolved_coord = {
            let world = self.world.as_ref().expect("world");
            let (wx, wy, wz, variant) = resolve_block_change_target(
                world,
                block.x,
                block.y,
                block.z,
                block.block,
                block.variant,
                block.is_material,
            );
            if block.is_material {
                world.set_block_material(wx, wy, wz, block.block);
            } else if variant != 0 || block.block == BlockId::Air {
                world.set_block_with_variant(wx, wy, wz, block.block, variant);
            } else {
                world.set_block(wx, wy, wz, block.block);
            }
            Vector3Int::new(wx, wy, wz)
        };
        self.applying_remote_block_change = false;
        self.pending_blocks
            .clear(Vector3Int::new(block.x, block.y, block.z));
        self.pending_blocks.clear(resolved_coord);
    }

    pub(crate) fn request_block_change(
        &mut self,
        x: i32,
        y: i32,
        z: i32,
        block: BlockId,
        variant: u16,
        is_material: bool,
        consume_slot: Option<i32>,
    ) {
        if self.is_multiplayer && self.multiplayer.is_some() && !self.is_host {
            // Клиент → хост: предсказание локально (чтобы блок не «моргал» в
            // ожидании эха) + надёжный запрос серверу в нашем обфусцированном
            // пространстве. Если сервер отклонит — придёт новый чанк и
            // перезапишет слот (ApplyServerChunk идемпотентен). consumeSlot
            // заставит сервер списать предмет из АВТОРИТЕТНОГО инвентаря при
            // принятии; локальное потребление — лишь предсказание.
            self.apply_block_change_direct(x, y, z, block, variant, is_material);
            self.pending_blocks
                .track(Vector3Int::new(x, y, z), self.total_time);
            if let Some(mp) = self.multiplayer.as_mut() {
                let local_id = mp.local_player_id();
                let packet = BlockChangePacket::new(
                    local_id,
                    x,
                    y,
                    z,
                    block,
                    variant,
                    is_material,
                    consume_slot.unwrap_or(-1) as i8,
                );
                mp.send_block_change_request(&packet);
            }
            return;
        }
        self.apply_block_change_direct(x, y, z, block, variant, is_material);
    }

    pub(crate) fn apply_block_change_direct(
        &mut self,
        x: i32,
        y: i32,
        z: i32,
        block: BlockId,
        variant: u16,
        is_material: bool,
    ) {
        if self.world.is_none() {
            return;
        }
        {
            let world = self.world.clone().expect("world");
            let (wx, wy, wz, variant) = resolve_block_change_target(
                &world,
                x,
                y,
                z,
                block,
                variant,
                is_material,
            );
            // Какие клетки занимал старый мультиблок (до записи) — нужен
            // каскад кристаллов со всех его частей.
            let old_block = if is_material {
                BlockId::Air
            } else {
                world.get_block(wx, wy, wz)
            };
            let mut occupied_cells = vec![Vector3Int::new(wx, wy, wz)];
            if !is_material && factoryzation_common::world::multiblock::is_multiblock(old_block) {
                occupied_cells = factoryzation_common::world::multiblock::parts(old_block)
                    .iter()
                    .map(|part| {
                        Vector3Int::new(
                            wx + part.offset.x,
                            wy + part.offset.y,
                            wz + part.offset.z,
                        )
                    })
                    .collect();
            }

            if is_material {
                world.set_block_material(wx, wy, wz, block);
            } else if variant != 0 || block == BlockId::Air {
                world.set_block_with_variant(wx, wy, wz, block, variant);
            } else {
                world.set_block(wx, wy, wz, block);
            }

            // Обвал кристаллов, крепившихся к удалённому блоку (локальные
            // пути: сингл, сам хост, предсказание клиента). В мультиплеере
            // хост дополнительно каскадирует у себя авторитетно через
            // HostBlockChangeService.
            if !is_material && block == BlockId::Air {
                let spawn_drops = (!self.is_multiplayer || self.is_host)
                    && self.game_mode != GameMode::Creative;
                let mut pending: VecDeque<Vector3Int> = VecDeque::new();
                for cell in occupied_cells {
                    pending.push_back(cell);
                }
                while let Some(removed_cell) = pending.pop_front() {
                    let crystals = CrystalAttachment::find_supported_crystals(
                        removed_cell.x,
                        removed_cell.y,
                        removed_cell.z,
                        &|bx: i32, by: i32, bz: i32| world.get_block(bx, by, bz),
                        &|bx: i32, by: i32, bz: i32| world.get_variant(bx, by, bz),
                    );
                    for c in crystals {
                        let old_crystal = world.get_block(c.x, c.y, c.z);
                        world.set_block(c.x, c.y, c.z, BlockId::Air);
                        if spawn_drops {
                            let center = Vec3::new(
                                c.x as f32 + 0.5,
                                c.y as f32 + 0.5,
                                c.z as f32 + 0.5,
                            );
                            self.server_spawn_item_drop(old_crystal, center, 1);
                        }
                        pending.push_back(c);
                    }
                }
            }
        }
    }

    pub(crate) fn start_multiplayer(&mut self, host: bool, ip: &str, port: u16) {
        self.multiplayer = None;
        self.is_multiplayer = true;
        self.is_host = host;
        self.known_players.clear();
        self.player_avatars.clear();
        // Реестр режимов и серверный дефолт — на новую сессию.
        self.player_game_modes.clear();
        self.server_default_game_mode = GameMode::Survival;
        if host {
            self.known_players.insert(0);
        }
        self.pending_remote_jumps.clear();
        self.pending_local_jump = false;
        self.client_waiting_for_world = false;

        let mut peer = MultiplayerPeer::new(host);
        // Глобальные моды уходят в сетевое рукопожатие: хост сверяет свой
        // список с клиентским до выдачи id (несовпадение → ModReject).
        peer.set_mod_list(self.mods.global_mod_list());
        // Сервер раздаёт SimulationDistance каждому подключившемуся клиенту.
        // OnPeerConnected работает на сетевом потоке — только кладём в
        // очередь, реальную отправку делает TickServerConfigBroadcast с
        // главного. (Колбэки настраиваются на этапе ошибок.)
        if host {
            if !peer.start_host(port) {
                if let Some(menu) = self.menu.as_mut() {
                    menu.multiplayer_status = peer.status().to_string();
                }
                self.is_multiplayer = false;
                self.multiplayer = None;
                return;
            }
            self.multiplayer = Some(peer);
            self.start_game(42, GameMode::Survival);
            return;
        }

        // КЛИЕНТ: мир НЕ запускаем сразу — до получения реального ID и первой
        // позиции от хоста любые наши локальные координаты будут в
        // пространстве «(0,0,0)+нет offset'а», и игрок провалится в
        // бесконечное падение, пока хост стримит чанки вокруг фантомного
        // игрока с ID 0.
        if !peer.connect(ip, port) {
            // Таймаут или отказ хоста (например, несовпадение глобальных
            // модов) — показываем причину и остаёмся в меню.
            if let Some(menu) = self.menu.as_mut() {
                menu.multiplayer_status = peer.status().to_string();
            }
            self.is_multiplayer = false;
            self.multiplayer = None;
            return;
        }
        // Клиент: мир приходит с сервера, а чанки сбрасываем на диск, чтобы
        // LOD-экстраполяция бралась из реальных полученных данных (без seed).
        self.world_cache_session_id = format!("{ip}:{port}");
        self.client_waiting_for_world = true;
        self.multiplayer = Some(peer);
    }

    pub(crate) fn return_to_menu_from_disconnect(&mut self) {
        let status = self
            .multiplayer
            .as_ref()
            .map(|m| m.status().to_string())
            .unwrap_or_else(|| "Disconnected from host".to_string());
        self.multiplayer = None;
        self.is_multiplayer = false;
        self.is_host = false;
        self.known_players.clear();
        self.player_avatars.clear();
        self.player_game_modes.clear();
        self.pending_remote_jumps.clear();
        self.pending_local_jump = false;
        if let Some(audio) = self.audio.as_mut() {
            audio.stop_playlist();
        }
        if let Some(menu) = self.menu.as_mut() {
            menu.multiplayer_status = status;
        }
        self.force_ui_mode(super::ui_state::UiMode::MainMenu);
    }

    pub(crate) fn process_player_actions(&mut self) {
        if self.multiplayer.is_none() || !self.is_host || self.ecs.is_none() || self.world.is_none()
        {
            return;
        }
        let mut actions = Vec::new();
        if let Some(mp) = self.multiplayer.as_mut() {
            while let Some(a) = mp.try_dequeue_action() {
                actions.push(a);
            }
        }
        for action in actions {
            if !self.ecs().player_exists(action.player_id) {
                continue;
            }
            if self.ecs().is_player_dead_by_id(action.player_id) {
                continue;
            }
            match action.action {
                PlayerActionType::Break => {
                    self.server_process_break(action.player_id);
                }
                PlayerActionType::Use => {}
            }
        }
    }

    // Клиент → хост: обработать просьбы о смене режима. Сервер единственный,
    // кто РЕШАЕТ: здесь позже добавляются права/политики (сейчас режим может
    // запросить любой живой игрок). Клиент применяет только ответный
    // GameModeSet — локальная смена режима у клиента не допускается.
    pub(crate) fn process_game_mode_requests(&mut self) {
        if self.multiplayer.is_none() || !self.is_host {
            return;
        }
        let mut requests = Vec::new();
        if let Some(mp) = self.multiplayer.as_mut() {
            while let Some(r) = mp.try_dequeue_game_mode_request() {
                requests.push(r);
            }
        }
        for request in requests {
            if !self.ecs().player_exists(request.player_id) {
                continue;
            }
            if self.ecs().is_player_dead_by_id(request.player_id) {
                continue;
            }
            self.set_player_game_mode(request.player_id, request.mode);
        }
    }

    /// СЕРВЕР — АВТОРИТЕТ режимов: делегирует в
    /// Factoryzation.Server.Hosting.HostGameModeAuthority.
    fn set_player_game_mode(&mut self, player_id: i32, mode: GameMode) {
        if self.multiplayer.is_none() || self.game_mode_authority.is_none() {
            return;
        }
        let local_id = self
            .multiplayer
            .as_ref()
            .map(|m| m.local_player_id())
            .unwrap_or(0);
        let Some(mut authority) = self.game_mode_authority.take() else {
            return;
        };
        if let Some(ecs) = self.ecs.as_ref() {
            if let Some(peer) = self.multiplayer.as_ref() {
                authority.change(ecs, peer, player_id, mode, self.game_mode, local_id);
            }
        }
        self.game_mode_authority = Some(authority);
    }

    // Режим игрока с точки зрения ЭТОЙ машины. На хосте это авторитетное
    // значение; на клиенте — справочная копия для тех же проверок.
    pub(crate) fn get_player_game_mode(&self, player_id: i32) -> GameMode {
        if self.multiplayer.is_none() {
            return self.game_mode;
        }
        match self.game_mode_authority.as_ref() {
            Some(authority) => {
                let local_id = self
                    .multiplayer
                    .as_ref()
                    .map(|m| m.local_player_id())
                    .unwrap_or(0);
                authority.resolve(player_id, self.game_mode, local_id)
            }
            None => GameMode::Survival,
        }
    }

    // Защита «мировых» блоков (корни/дерево с корнями) — общая для пути
    // Action(Break) и прямых BlockChange-пакетов, чтобы клиент не мог
    // обойти её обходным каналом.
    pub(crate) fn is_block_protected_for_player(
        &self,
        block: BlockId,
        x: i32,
        y: i32,
        z: i32,
        actor_mode: GameMode,
    ) -> bool {
        if actor_mode == GameMode::Creative {
            return false;
        }
        if BlockClassifier::is_root(block) {
            return true;
        }
        BlockClassifier::is_tree_wood(block) && self.has_adjacent_roots(x, y, z)
    }

    fn server_process_break(&mut self, player_id: i32) {
        if self.host_breaks.is_none() {
            return;
        }
        // Сервер валидирует ломание по СВОЕЙ позиции/прицелу игрока и по
        // СЕРВЕРНОМУ режиму актёра (HostBreakValidator в Factoryzation.Server).
        let result = {
            let ecs = self.ecs.as_ref().expect("ecs");
            let world = self.world.as_deref();
            let validator = self.host_breaks.as_ref().expect("host breaks");
            validator.validate_and_break(
                ecs,
                world,
                |id| self.get_player_game_mode(id),
                |b, x, y, z, mode| self.is_block_protected_for_player(b, x, y, z, mode),
                player_id,
            )
        };
        if result.did_break {
            self.break_block_with_tree_fall(result.x, result.y, result.z);
        }
        if !result.allowed {
            return;
        }
        // Креатив не создаёт дропы — как и в одиночной игре.
        let falling_active = self
            .falling_tree
            .as_ref()
            .map(|f| f.active_count() > 0)
            .unwrap_or(false);
        if !falling_active {
            let center = Vec3::new(result.x as f32 + 0.5, result.y as f32 + 0.5, result.z as f32 + 0.5);
            self.server_spawn_item_drop(result.block, center, 1);
            if BlockClassifier::is_cover_target(result.block) && result.material != BlockId::Air {
                self.server_spawn_item_drop(result.material, center, 1);
            }
        }
    }

    /// Клиент: отправить Action(Break) хосту (предсказание локально уже
    /// сделано в ProcessMining).
    pub(crate) fn send_action_break(&mut self) {
        if let Some(mp) = self.multiplayer.as_mut() {
            let local_id = mp.local_player_id();
            let slot = self.selected_slot as u8;
            let packet = PlayerActionPacket::new(local_id, PlayerActionType::Break, slot);
            mp.send_action(&packet);
        }
    }
}

/// Мультиблоки адресуются якорем: возвращает реальные координаты записи
/// и нормализованный variant (без битов виртуальных частей).
fn resolve_block_change_target(
    world: &VoxelWorld,
    x: i32,
    y: i32,
    z: i32,
    block: BlockId,
    variant: u16,
    is_material: bool,
) -> (i32, i32, i32, u16) {
    let anchor = world.resolve_multiblock_anchor(x, y, z);
    let mut tx = x;
    let mut ty = y;
    let mut tz = z;
    if anchor.x != x || anchor.y != y || anchor.z != z {
        let existing = world.get_block(anchor.x, anchor.y, anchor.z);
        if is_material || block == BlockId::Air || block == existing {
            tx = anchor.x;
            ty = anchor.y;
            tz = anchor.z;
        }
    }
    let variant = if is_material {
        0
    } else {
        factoryzation_common::world::multiblock::normalize_anchor_variant(block, variant)
    };
    (tx, ty, tz, variant)
}

/// C#: `CollisionSystem` константы (для record_player_history).
fn collision_default_width() -> f32 {
    0.6
}
fn collision_default_height() -> f32 {
    1.8
}
fn collision_crouch_height() -> f32 {
    1.2
}
