#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Перенос `Engine/Game.Input.cs` — обработчики ввода. В winit события
// приходят в event-loop (см. `Game::run`), состояние клавиш хранится в
// `keys_down`/`mouse_buttons_down`.

use glam::Vec2;

use factoryzation_game::content::{ChatCommands, GameMode, GameSettings, GameState};
use factoryzation_game::ecs::CameraSyncSystem;

use winit::keyboard::KeyCode;
use winit::window::CursorGrabMode;

use super::Game;

impl Game {
    // ===================== Клавиатура =====================

    pub(crate) fn on_key_down(&mut self, key: KeyCode) {
        self.keys_down.insert(key);

        if self.menu.is_some() {
            self.game_state = self.menu.as_ref().unwrap().state;
        }
        if key == KeyCode::F9 {
            if self.profiler.enabled() {
                self.profiler.disable();
                println!("[Profiler] disabled.");
            } else {
                self.profiler.enable();
                println!("[Profiler] enabled.");
            }
        }
        if self.game_state != GameState::Playing {
            if key == KeyCode::Escape
                && self.game_state == GameState::WorldSelect
                && self.menu.is_some()
                && self.menu.as_mut().unwrap().cancel_pending_delete()
            {
                // Окно подтверждения удаления закрыто — остаёмся на экране
                // выбора мира.
            } else if key == KeyCode::Escape
                && matches!(
                    self.game_state,
                    GameState::CreateWorld | GameState::WorldSelect | GameState::MultiplayerConnect
                )
            {
                self.game_state = GameState::MainMenu;
                if let Some(menu) = self.menu.as_mut() {
                    menu.state = GameState::MainMenu;
                }
            }
            if key == KeyCode::Escape && self.game_state == GameState::Settings {
                self.game_state = GameState::Paused;
                if let Some(menu) = self.menu.as_mut() {
                    menu.state = GameState::Paused;
                }
            }
            if key == KeyCode::Escape && self.game_state == GameState::Paused {
                self.game_state = GameState::Playing;
                if let Some(menu) = self.menu.as_mut() {
                    menu.state = GameState::Playing;
                }
                self.capture_mouse();
            }
            if self.game_state == GameState::MultiplayerConnect
                && self.menu.is_some()
                && key == KeyCode::Backspace
            {
                let menu = self.menu.as_mut().unwrap();
                if menu.connect_ip_focused && !menu.connect_ip.is_empty() {
                    menu.connect_ip.pop();
                } else if menu.connect_port_focused && !menu.connect_port.is_empty() {
                    menu.connect_port.pop();
                }
            }
            if self.game_state == GameState::CreateWorld
                && self.menu.is_some()
                && self.menu.as_ref().unwrap().seed_focused
            {
                let menu = self.menu.as_mut().unwrap();
                if key == KeyCode::Backspace && !menu.seed_input.is_empty() {
                    menu.seed_input.pop();
                    menu.apply_seed_input();
                } else if key == KeyCode::Enter || key == KeyCode::NumpadEnter {
                    menu.apply_seed_input();
                    menu.seed_focused = false;
                }
            }
            if self.game_state == GameState::CreateWorld
                && self.menu.is_some()
                && self.menu.as_ref().unwrap().name_focused
            {
                let menu = self.menu.as_mut().unwrap();
                if key == KeyCode::Backspace && !menu.name_input.is_empty() {
                    menu.name_input.pop();
                } else if key == KeyCode::Enter || key == KeyCode::NumpadEnter {
                    menu.apply_name_input();
                    menu.name_input = menu.world_name.clone();
                    menu.name_focused = false;
                }
            }
            return;
        }

        if self.chat.is_open() {
            let ctrl = self.is_key_pressed(KeyCode::ControlLeft)
                || self.is_key_pressed(KeyCode::ControlRight);
            match key {
                KeyCode::Escape => {
                    self.chat.close();
                    self.capture_mouse();
                }
                KeyCode::Enter => {
                    let submitted_text = self.chat.submit();
                    self.capture_mouse();
                    if !submitted_text.trim().is_empty() {
                        let text = submitted_text.clone();
                        self.add_chat_history(&text);
                        self.execute_chat_command(&text);
                    }
                    self.chat_history_index = -1;
                }
                KeyCode::NumpadEnter => {}
                KeyCode::Backspace => {
                    if ctrl {
                        self.chat.backspace_word();
                    } else {
                        self.chat.backspace();
                    }
                    self.chat_suggestion_index = 0;
                }
                KeyCode::Tab => {
                    self.insert_selected_suggestion();
                }
                KeyCode::ArrowLeft => {
                    if ctrl {
                        self.chat.move_cursor_left_word();
                    } else {
                        self.chat.move_cursor_left();
                    }
                }
                KeyCode::ArrowRight => {
                    if ctrl {
                        self.chat.move_cursor_right_word();
                    } else {
                        self.chat.move_cursor_right();
                    }
                }
                KeyCode::Home => self.chat.move_cursor_home(),
                KeyCode::End => self.chat.move_cursor_end(),
                KeyCode::ArrowUp => {
                    if !self.chat_player_typing {
                        if !self.chat_history.is_empty() {
                            if self.chat_history_index == -1 {
                                self.chat_history_draft = self.chat.input().to_string();
                                self.chat_history_index = self.chat_history.len() as i32 - 1;
                            } else if self.chat_history_index > 0 {
                                self.chat_history_index -= 1;
                            }
                            let entry =
                                self.chat_history[self.chat_history_index as usize].clone();
                            self.chat.set_input(&entry);
                            self.chat_player_typing = false;
                        }
                    } else {
                        let suggestions =
                            ChatCommands::get_suggestions(&self.chat.input());
                        if !suggestions.is_empty() {
                            self.chat_suggestion_index -= 1;
                            if self.chat_suggestion_index < 0 {
                                self.chat_suggestion_index = suggestions.len() as i32 - 1;
                            }
                        }
                    }
                }
                KeyCode::ArrowDown => {
                    if !self.chat_player_typing {
                        if self.chat_history_index != -1 {
                            if (self.chat_history_index as usize) < self.chat_history.len() - 1 {
                                self.chat_history_index += 1;
                                let entry =
                                    self.chat_history[self.chat_history_index as usize].clone();
                                self.chat.set_input(&entry);
                            } else {
                                self.chat_history_index = -1;
                                let draft = self.chat_history_draft.clone();
                                self.chat.set_input(&draft);
                            }
                            self.chat_player_typing = false;
                        }
                    } else {
                        let suggestions =
                            ChatCommands::get_suggestions(&self.chat.input());
                        if !suggestions.is_empty() {
                            self.chat_suggestion_index += 1;
                            if self.chat_suggestion_index as usize >= suggestions.len() {
                                self.chat_suggestion_index = 0;
                            }
                        }
                    }
                }
                _ => {}
            }
            return;
        }

        match key {
            KeyCode::Escape => {
                if self.inventory_open {
                    self.cancel_drag();
                    if let Some(inv) = self.inventory.as_mut() {
                        inv.drop_held();
                    }
                    self.inventory_open = false;
                    self.capture_mouse();
                } else if self.game_state == GameState::Paused {
                    self.game_state = GameState::Playing;
                    if let Some(menu) = self.menu.as_mut() {
                        menu.state = GameState::Playing;
                    }
                    self.capture_mouse();
                } else {
                    self.game_state = GameState::Paused;
                    if let Some(menu) = self.menu.as_mut() {
                        menu.state = GameState::Paused;
                    }
                    self.release_mouse();
                }
                return;
            }
            KeyCode::KeyE => {
                self.inventory_open = !self.inventory_open;
                if self.inventory_open {
                    self.release_mouse();
                    return;
                }
                self.cancel_drag();
                if let Some(inv) = self.inventory.as_mut() {
                    inv.drop_held();
                }
                self.capture_mouse();
                return;
            }
            KeyCode::KeyQ => {
                self.handle_drop_key();
                return;
            }
            _ => {}
        }
        if self.inventory_open {
            return;
        }
        if key == KeyCode::F1 {
            self.mouse_captured = !self.mouse_captured;
            if self.mouse_captured {
                self.capture_mouse();
            } else {
                self.release_mouse();
            }
        }
        if key == KeyCode::F11 {
            self.toggle_fullscreen();
        }
        match key {
            KeyCode::F3 => {
                if self.is_key_pressed(KeyCode::KeyV) {
                    // F3+V (wireframe) доступно только в креативе.
                    if self.game_mode != GameMode::Creative {
                        // break
                    } else {
                        self.wireframe_mode = !self.wireframe_mode;
                        let mode = self.wireframe_mode;
                        if let Some(r) = self.renderer.as_ref() {
                            r.set_wireframe_mode(mode);
                        }
                        if let Some(weapon) = self.weapon_renderer.as_mut() {
                            weapon.set_wireframe_mode(mode);
                        }
                    }
                } else {
                    self.show_fps = !self.show_fps;
                }
            }
            KeyCode::KeyV => {
                if self.is_key_pressed(KeyCode::F3) && self.game_mode == GameMode::Creative {
                    self.wireframe_mode = !self.wireframe_mode;
                    let mode = self.wireframe_mode;
                    if let Some(r) = self.renderer.as_ref() {
                        r.set_wireframe_mode(mode);
                    }
                    if let Some(weapon) = self.weapon_renderer.as_mut() {
                        weapon.set_wireframe_mode(mode);
                    }
                }
            }
            _ => {}
        }
        let slot_from_key = match key {
            KeyCode::Digit1 => 0,
            KeyCode::Digit2 => 1,
            KeyCode::Digit3 => 2,
            KeyCode::Digit4 => 3,
            KeyCode::Digit5 => 4,
            KeyCode::Digit6 => 5,
            KeyCode::Digit7 => 6,
            KeyCode::Digit8 => 7,
            KeyCode::Digit9 => 8,
            _ => -1,
        };
        if slot_from_key >= 0 {
            self.selected_slot = slot_from_key;
        }
        if key == KeyCode::KeyR && self.is_holding_weapon() {
            self.start_reload();
        }
        if key == KeyCode::KeyF && self.is_holding_weapon() {
            if let Some(weapon) = self.weapon_renderer.as_mut() {
                weapon.trigger_inspect();
            }
        }
        if key == KeyCode::KeyT {
            self.chat.open();
            self.chat_suggestion_index = 0;
            self.chat_history_index = -1;
            self.chat_player_typing = false;
            self.chat_suppress_next_char = true;
            self.release_mouse();
        }
    }

    pub(crate) fn on_key_up(&mut self, key: KeyCode) {
        self.keys_down.remove(&key);
    }

    pub(crate) fn on_key_char(&mut self, c: char) {
        if self.game_state == GameState::Playing && self.chat.is_open() {
            if self.chat_suppress_next_char {
                self.chat_suppress_next_char = false;
            } else if c >= ' ' && c != '\u{ffff}' {
                self.chat.append_char(c);
                self.chat_suggestion_index = 0;
                self.chat_history_index = -1;
                self.chat_player_typing = true;
            }
        } else if self.game_state == GameState::MultiplayerConnect && self.menu.is_some() {
            if c >= ' ' {
                let menu = self.menu.as_mut().unwrap();
                if menu.connect_ip_focused {
                    menu.connect_ip.push(c);
                } else if menu.connect_port_focused {
                    menu.connect_port.push(c);
                }
            }
        } else if self.game_state == GameState::CreateWorld
            && self.menu.is_some()
            && self.menu.as_ref().unwrap().seed_focused
        {
            if (c.is_ascii_digit() || c == '-') && self.menu.as_ref().unwrap().seed_input.len() < 12
            {
                let menu = self.menu.as_mut().unwrap();
                menu.seed_input.push(c);
                menu.apply_seed_input();
            }
        } else if self.game_state == GameState::CreateWorld
            && self.menu.is_some()
            && self.menu.as_ref().unwrap().name_focused
        {
            if c >= ' ' && self.menu.as_ref().unwrap().name_input.len() < 24 {
                let menu = self.menu.as_mut().unwrap();
                menu.name_input.push(c);
            }
        }
    }

    // ===================== Мышь =====================

    pub(crate) fn on_mouse_down(&mut self, button: winit::event::MouseButton) {
        self.mouse_buttons_down.insert(button);
        if self.menu.is_some() {
            self.game_state = self.menu.as_ref().unwrap().state;
        }
        if self.game_state != GameState::Playing {
            if button != winit::event::MouseButton::Left {
                return;
            }
            let position = self.last_mouse_pos;
            let (win_w, win_h) = self.window_size();
            if let Some(menu) = self.menu.as_mut() {
                menu.handle_mouse_down(position.x, position.y, win_w, win_h);
            }
            if self.menu.is_some() && self.menu.as_ref().unwrap().quit_requested {
                self.quit_requested = true;
                return;
            }
            if self.menu.is_some() && self.menu.as_ref().unwrap().start_game_requested {
                if let Some(menu) = self.menu.as_mut() {
                    menu.start_game_requested = false;
                }
                let seed = self
                    .menu
                    .as_ref()
                    .and_then(|m| m.start_game_seed)
                    .unwrap_or(42);
                let mode = self.menu.as_ref().map(|m| m.selected_game_mode);
                if let Some(mode) = mode {
                    self.start_game(seed, mode);
                }
            }
            if self.menu.is_some() && self.menu.as_ref().unwrap().load_save_requested {
                if let Some(menu) = self.menu.as_mut() {
                    menu.load_save_requested = false;
                }
                let save_name = self
                    .menu
                    .as_ref()
                    .and_then(|m| m.load_save_name.clone())
                    .unwrap_or_default();
                self.load_game(&save_name);
            }
            if self.menu.is_some() && self.menu.as_ref().unwrap().multiplayer_requested {
                if let Some(menu) = self.menu.as_mut() {
                    menu.multiplayer_requested = false;
                }
                let ip = self
                    .menu
                    .as_ref()
                    .map(|m| m.connect_ip.clone())
                    .unwrap_or_default();
                let port_text = self
                    .menu
                    .as_ref()
                    .map(|m| m.connect_port.clone())
                    .unwrap_or_default();
                let port = Self::parse_port(&port_text);
                self.start_multiplayer(false, &ip, port);
            }
            if self.menu.is_some() && self.menu.as_ref().unwrap().host_game_requested {
                if let Some(menu) = self.menu.as_mut() {
                    menu.host_game_requested = false;
                }
                let ip = self
                    .menu
                    .as_ref()
                    .map(|m| m.connect_ip.clone())
                    .unwrap_or_default();
                let port_text = self
                    .menu
                    .as_ref()
                    .map(|m| m.connect_port.clone())
                    .unwrap_or_default();
                let port = Self::parse_port(&port_text);
                self.start_multiplayer(true, &ip, port);
            }
            if self.menu.is_some() && self.menu.as_ref().unwrap().resume_requested {
                if let Some(menu) = self.menu.as_mut() {
                    menu.resume_requested = false;
                }
                self.game_state = GameState::Playing;
                if let Some(menu) = self.menu.as_mut() {
                    menu.state = GameState::Playing;
                }
                self.capture_mouse();
            }
            if self.menu.is_some() && self.menu.as_ref().unwrap().return_to_main_menu_requested {
                if let Some(menu) = self.menu.as_mut() {
                    menu.return_to_main_menu_requested = false;
                }
                self.save_game();
                if let Some(audio) = self.audio.as_mut() {
                    audio.stop_playlist();
                }
                self.game_state = GameState::MainMenu;
                if let Some(menu) = self.menu.as_mut() {
                    menu.state = GameState::MainMenu;
                }
                self.release_mouse();
            }
            if self.menu.is_some() && self.menu.as_ref().unwrap().settings_requested {
                if let Some(menu) = self.menu.as_mut() {
                    menu.settings_requested = false;
                }
                self.game_state = GameState::Settings;
                if let Some(menu) = self.menu.as_mut() {
                    menu.state = GameState::Settings;
                }
            }
            if self.menu.is_some() && self.menu.as_ref().unwrap().settings_back_requested {
                if let Some(menu) = self.menu.as_mut() {
                    menu.settings_back_requested = false;
                }
                self.game_state = GameState::Paused;
                if let Some(menu) = self.menu.as_mut() {
                    menu.state = GameState::Paused;
                }
            }
            if self.menu.is_some() && self.menu.as_ref().unwrap().settings_changed {
                if let Some(menu) = self.menu.as_mut() {
                    menu.settings_changed = false;
                }
                let settings = self.menu.as_ref().map(|m| m.settings.clone());
                if let Some(settings) = settings {
                    self.apply_settings(settings);
                }
            }
        } else if self.inventory_open && button == winit::event::MouseButton::Left {
            let mouse_pos = self.last_mouse_pos;
            let (win_w, win_h) = self.window_size();
            let last_click_started_empty_handed = self
                .inventory
                .as_ref()
                .is_some_and(|inv| !inv.has_held_item());
            let is_double_click = self.last_inventory_click_time >= 0.0
                && self.total_time - self.last_inventory_click_time <= 0.25
                && self.last_click_started_empty_handed;
            self.last_inventory_click_time = self.total_time;
            self.last_click_started_empty_handed = last_click_started_empty_handed;

            if is_double_click
                && self
                    .inventory
                    .as_ref()
                    .is_some_and(|inv| inv.has_held_item())
            {
                if let Some(inv) = self.inventory.as_mut() {
                    inv.gather_held();
                    if let Some(mut storage) = self.open_storage.clone() {
                        inv.gather_from_other(&mut storage);
                        self.open_storage = Some(storage);
                    }
                }
            } else if self
                .inventory
                .as_ref()
                .is_some_and(|inv| inv.has_held_item())
            {
                let slot_info =
                    self.try_get_inventory_slot_at(mouse_pos.x, mouse_pos.y, win_w, win_h);
                if let Some((storage, slot)) = slot_info {
                    let (held_block, held_item) = self
                        .inventory
                        .as_ref()
                        .map(|inv| (inv.held_block(), inv.held_item()))
                        .unwrap_or((Default::default(), Default::default()));
                    if storage.can_accept(slot, held_block, held_item) {
                        self.is_dragging = true;
                        self.drag_storage = Some(storage);
                        self.drag_slots.clear();
                        self.drag_slots.push(slot);
                        return;
                    }
                }
                // Нет цели для перетаскивания — обычный клик.
                self.handle_inventory_click(
                    mouse_pos.x,
                    mouse_pos.y,
                    win_w,
                    win_h,
                    false,
                    is_double_click,
                );
            } else {
                self.handle_inventory_click(
                    mouse_pos.x,
                    mouse_pos.y,
                    win_w,
                    win_h,
                    false,
                    is_double_click,
                );
            }
        } else if self.inventory_open && button == winit::event::MouseButton::Right {
            let mouse_pos = self.last_mouse_pos;
            let (win_w, win_h) = self.window_size();
            self.handle_inventory_click(mouse_pos.x, mouse_pos.y, win_w, win_h, true, false);
        }
    }

    pub(crate) fn on_mouse_up(&mut self, button: winit::event::MouseButton) {
        self.mouse_buttons_down.remove(&button);
        if self.menu.is_some() {
            self.game_state = self.menu.as_ref().unwrap().state;
        }
        if self.game_state != GameState::Playing {
            if let Some(menu) = self.menu.as_mut() {
                menu.handle_mouse_up();
            }
        } else if self.is_dragging
            && button == winit::event::MouseButton::Left
            && self.inventory.is_some()
            && self.drag_storage.is_some()
        {
            self.finalize_drag();
        }
    }

    /// Сырое смещение мыши (winit `DeviceEvent::MouseMotion`, Windows WM_INPUT).
    pub(crate) fn on_raw_mouse_motion(&mut self, dx: f32, dy: f32) {
        if self.menu.is_some() {
            self.game_state = self.menu.as_ref().unwrap().state;
        }
        if self.game_state != GameState::Playing || !self.mouse_captured {
            return;
        }
        let sens = self.game_settings.mouse_sensitivity;
        self.yaw += dx * sens;
        self.pitch -= dy * sens;
        self.pitch = self.pitch.clamp(-89.0, 89.0);
    }

    pub(crate) fn on_mouse_move(&mut self, x: f32, y: f32) {
        let position = Vec2::new(x, y);
        if self.menu.is_some() {
            self.game_state = self.menu.as_ref().unwrap().state;
        }
        if self.game_state != GameState::Playing {
            self.last_mouse_pos = position;
            return;
        }
        // При захвате мыши поворот камеры идёт от raw input
        // (`on_raw_mouse_motion`), а не от CursorMoved, иначе на Windows
        // (Locked = курсор в 1px) поворот дублируется/дёргается.
        self.last_mouse_pos = position;
        if self.is_dragging && self.drag_storage.is_some() {
            let has_held = self
                .inventory
                .as_ref()
                .is_some_and(|inv| inv.has_held_item());
            if has_held {
                let (win_w, win_h) = self.window_size();
                if let Some((storage, slot)) =
                    self.try_get_inventory_slot_at(position.x, position.y, win_w, win_h)
                {
                    // C#: ссылочное сравнение `storage == _dragStorage` —
                    // здесь сравнение по id (Storage клонируется).
                    let same_storage = self
                        .drag_storage
                        .as_ref()
                        .is_some_and(|drag| drag.id() == storage.id());
                    let drag_accepts = self.drag_storage.as_ref().is_some_and(|drag| {
                        let (held_block, held_item) = self
                            .inventory
                            .as_ref()
                            .map(|inv| (inv.held_block(), inv.held_item()))
                            .unwrap_or((Default::default(), Default::default()));
                        drag.can_accept(slot, held_block, held_item)
                    });
                    if same_storage && drag_accepts && !self.drag_slots.contains(&slot) {
                        self.drag_slots.push(slot);
                    }
                }
            }
        }
    }

    pub(crate) fn on_mouse_scroll(&mut self, scroll_y: f32) {
        if self.menu.is_some() {
            self.game_state = self.menu.as_ref().unwrap().state;
        }
        if self.game_state != GameState::Playing {
            if let Some(menu) = self.menu.as_mut() {
                menu.handle_scroll(scroll_y);
            }
            return;
        }
        if self.chat.is_open() {
            return;
        }
        if self.inventory_open && self.open_storage.is_some() {
            let scroll_step = if scroll_y > 0.0 {
                -1
            } else if scroll_y < 0.0 {
                1
            } else {
                0
            };
            self.open_scroll_offset += scroll_step;
            if self.open_scroll_offset < 0 {
                self.open_scroll_offset = 0;
            }
        } else {
            let slot_step = if scroll_y > 0.0 {
                1
            } else if scroll_y < 0.0 {
                -1
            } else {
                0
            };
            if slot_step != 0 {
                let size = Game::HOTBAR_SIZE as i32;
                self.selected_slot = ((self.selected_slot - slot_step) % size + size) % size;
            }
        }
    }

    // ===================== Окно/настройки =====================

    pub(crate) fn toggle_fullscreen(&mut self) {
        self.is_fullscreen = !self.is_fullscreen;
        if let Some(window) = self.window.as_ref() {
            window.set_fullscreen(if self.is_fullscreen {
                Some(winit::window::Fullscreen::Borderless(None))
            } else {
                None
            });
        }
        self.update_viewport();
    }

    pub(crate) fn apply_settings(&mut self, settings: GameSettings) {
        let mut settings = settings;
        if self.is_fullscreen != settings.fullscreen {
            self.is_fullscreen = settings.fullscreen;
            if let Some(window) = self.window.as_ref() {
                window.set_fullscreen(if self.is_fullscreen {
                    Some(winit::window::Fullscreen::Borderless(None))
                } else {
                    None
                });
            }
            self.update_viewport();
        }
        if let Some(audio) = self.audio.as_mut() {
            audio.update_volume(settings.master_volume);
        }
        CameraSyncSystem::set_base_fov(settings.fov);
        if let Some(world) = self.world.as_ref() {
            // В мультиплеере клиентская дистанция симуляции авторитетна за
            // сервером: она придёт ServerConfig'ом. Меняем локально только
            // на хосте/в одиночной.
            let server_owns_sim_distance = self.is_multiplayer && !self.is_host;
            if !server_owns_sim_distance {
                world.set_render_distance(settings.simulation_distance);
                world.set_simulation_distance(settings.simulation_distance);
                // Хост: рассылаем новую дистанцию всем подключённым клиентам.
                if self.is_multiplayer && self.is_host {
                    let local_id = self
                        .multiplayer
                        .as_ref()
                        .map(|m| m.local_player_id())
                        .unwrap_or(0);
                    let ids: Vec<i32> = self.known_players.iter().copied().collect();
                    for id in ids {
                        if id != local_id {
                            self.new_players.enqueue(id);
                        }
                    }
                }
            }
            world.set_lod_distance(settings.lod_distance);
            if self.is_multiplayer
                && !self.is_host
                && settings.grass_distance > world.simulation_distance()
            {
                settings.grass_distance = world.simulation_distance();
            }
        }
        if let Some(r) = self.renderer.as_ref() {
            r.set_grass_distance(settings.grass_distance);
            r.set_world_saturation(settings.world_saturation);
        }
        self.game_settings = settings;
        self.game_settings.save();
    }

    pub(crate) fn on_resize(&mut self, width: u32, height: u32) {
        self.update_viewport();
    }

    fn update_viewport(&mut self) {
        let (size_w, size_h) = self.window_size();
        if size_h > 0 {
            self.aspect_ratio = size_w as f32 / size_h as f32;
        }
        if let Some(r) = self.renderer.as_ref() {
            r.resize(size_w, size_h);
        }
    }

    // ===================== Утилиты =====================

    /// Текущий размер окна (C#: `_window.Size`).
    pub(crate) fn window_size(&self) -> (u32, u32) {
        self.window
            .as_ref()
            .map(|w| {
                let s = w.inner_size();
                (s.width, s.height)
            })
            .unwrap_or((Game::DEFAULT_WINDOW_WIDTH, Game::DEFAULT_WINDOW_HEIGHT))
    }

    /// Захват мыши: курсор скрыт и заперт (C#: CursorMode.Disabled).
    pub(crate) fn capture_mouse(&mut self) {
        self.mouse_captured = true;
        if let Some(window) = self.window.as_ref() {
            let _ = window
                .set_cursor_grab(CursorGrabMode::Locked)
                .or_else(|_| window.set_cursor_grab(CursorGrabMode::Confined));
            window.set_cursor_visible(false);
        }
    }

    /// Освобождение мыши (C#: CursorMode.Normal).
    pub(crate) fn release_mouse(&mut self) {
        self.mouse_captured = false;
        if let Some(window) = self.window.as_ref() {
            let _ = window.set_cursor_grab(CursorGrabMode::None);
            window.set_cursor_visible(true);
        }
    }

    /// C#: `ParsePort` (Game.Multiplayer.cs).
    fn parse_port(text: &str) -> u16 {
        text.trim().parse().unwrap_or(25565)
    }
}
