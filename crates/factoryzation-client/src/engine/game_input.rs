#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Обработчики ввода winit. Пока WebView-оверлей видим (меню, пауза, настройки,
// инвентарь), ввод идёт в React; winit остаётся fallback для геймплея и
// системных клавиш (F9/F11), когда оверлей скрыт.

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

        if let Some(menu) = self.menu.as_ref() {
            self.game_state = menu.state;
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
        if key == KeyCode::F11 {
            self.toggle_fullscreen();
            return;
        }
        if self.ui_visible() {
            if key == KeyCode::Escape {
                crate::engine::ui_actions::handle_escape(self);
            }
            return;
        }
        if self.game_state != GameState::Playing {
            if key == KeyCode::Escape {
                crate::engine::ui_actions::handle_escape(self);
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
        if key == KeyCode::Escape {
            crate::engine::ui_actions::handle_escape(self);
            return;
        }

        match key {
            KeyCode::KeyE => {
                self.toggle_inventory();
                return;
            }
            KeyCode::KeyQ => {
                self.handle_drop_key();
                return;
            }
            _ => {}
        }
        if key == KeyCode::F1 {
            self.mouse_captured = !self.mouse_captured;
            if self.mouse_captured {
                self.capture_mouse();
            } else {
                self.release_mouse();
            }
        }
        match key {
            KeyCode::F3 => {
                if self.is_key_pressed(KeyCode::KeyV) {
                    // F3+V (wireframe) доступно только в креативе.
                    if self.game_mode == GameMode::Creative {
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
        if self.ui_visible() {
            return;
        }
        if self.game_state == GameState::Playing && self.chat.is_open() {
            if self.chat_suppress_next_char {
                self.chat_suppress_next_char = false;
            } else if c >= ' ' && c != '\u{ffff}' {
                self.chat.append_char(c);
                self.chat_suggestion_index = 0;
                self.chat_history_index = -1;
                self.chat_player_typing = true;
            }
        }
    }

    // ===================== Мышь =====================

    pub(crate) fn on_mouse_down(&mut self, button: winit::event::MouseButton) {
        self.mouse_buttons_down.insert(button);
        if let Some(menu) = self.menu.as_ref() {
            self.game_state = menu.state;
        }
        // Когда WebView показан, клики обрабатывает React.
    }

    pub(crate) fn on_mouse_up(&mut self, button: winit::event::MouseButton) {
        self.mouse_buttons_down.remove(&button);
    }

    /// Сырое смещение мыши (winit `DeviceEvent::MouseMotion`, Windows WM_INPUT).
    pub(crate) fn on_raw_mouse_motion(&mut self, dx: f32, dy: f32) {
        if let Some(menu) = self.menu.as_ref() {
            self.game_state = menu.state;
        }
        if self.ui_visible() || self.game_state != GameState::Playing || !self.mouse_captured {
            return;
        }
        let sens = self.game_settings.mouse_sensitivity;
        self.yaw += dx * sens;
        self.pitch -= dy * sens;
        self.pitch = self.pitch.clamp(-89.0, 89.0);
    }

    pub(crate) fn on_mouse_move(&mut self, x: f32, y: f32) {
        self.last_mouse_pos = Vec2::new(x, y);
    }

    pub(crate) fn on_mouse_scroll(&mut self, scroll_y: f32) {
        if self.ui_visible() {
            return;
        }
        if let Some(menu) = self.menu.as_ref() {
            self.game_state = menu.state;
        }
        if self.game_state != GameState::Playing {
            return;
        }
        if self.chat.is_open() {
            return;
        }
        self.inventory_scroll(scroll_y);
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
        self.game_settings.fullscreen = self.is_fullscreen;
        self.game_settings.save();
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
        if let Some(bridge) = self.ui_bridge.as_ref() {
            bridge.resize(width, height);
        }
    }

    fn update_viewport(&mut self) {
        let (size_w, size_h) = self.window_size();
        if size_h > 0 {
            self.aspect_ratio = size_w as f32 / size_h as f32;
        }
        if let Some(r) = self.renderer.as_ref() {
            r.resize(size_w, size_h);
        }
        if let Some(bridge) = self.ui_bridge.as_ref() {
            bridge.resize(size_w, size_h);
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
