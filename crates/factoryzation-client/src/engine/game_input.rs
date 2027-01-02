#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Обработчики ввода winit. Ввод допускается только в тех режимах `UiMode`,
// где он имеет смысл: в геймплее (Playing) — управление/действия, в Chat —
// текстовый fallback без WebView, в остальных режимах — только системные
// клавиши (F9/F11) и Escape. Взаимодействие с WebView-UI идёт через React/IPC.

use glam::Vec2;

use factoryzation_game::content::{GameMode, GameSettings};
use factoryzation_game::ecs::CameraSyncSystem;

use winit::keyboard::KeyCode;
use winit::window::CursorGrabMode;

use super::ui_state::{UiAction, UiMode};
use super::Game;

impl Game {
    // ===================== Клавиатура =====================

    pub(crate) fn on_key_down(&mut self, key: KeyCode) {
        self.keys_down.insert(key);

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

        let mode = self.ui_mode();
        if mode != UiMode::Playing {
            match key {
                KeyCode::Escape => crate::engine::ui_actions::handle_escape(self),
                // Fallback без WebView: E закрывает инвентарь.
                KeyCode::KeyE if mode == UiMode::Inventory => {
                    self.send_ui_action(UiAction::ToggleInventory);
                }
                _ if mode == UiMode::Chat => self.handle_chat_key_down(key),
                _ => {}
            }
            return;
        }

        match key {
            KeyCode::Escape => {
                crate::engine::ui_actions::handle_escape(self);
                return;
            }
            KeyCode::KeyE => {
                self.send_ui_action(UiAction::ToggleInventory);
                return;
            }
            KeyCode::KeyQ => {
                self.handle_drop_key();
                return;
            }
            KeyCode::KeyT => {
                self.send_ui_action(UiAction::OpenChat);
                return;
            }
            KeyCode::F5 => {
                self.third_person = !self.third_person;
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
            self.ui_dirty = true;
        }
        if key == KeyCode::KeyR && self.is_holding_weapon() {
            self.start_reload();
        }
        if key == KeyCode::KeyF && self.is_holding_weapon() {
            if let Some(weapon) = self.weapon_renderer.as_mut() {
                weapon.trigger_inspect();
            }
        }
    }

    /// Fallback-ввод чата через winit (когда WebView недоступен). При активном
    /// WebView текст вводится в React и приходит IPC-действиями `chat_*`.
    fn handle_chat_key_down(&mut self, key: KeyCode) {
        if self.ui_visible() {
            return;
        }
        let ctrl =
            self.is_key_pressed(KeyCode::ControlLeft) || self.is_key_pressed(KeyCode::ControlRight);
        match key {
            KeyCode::Enter => {
                let submitted_text = self.chat.submit();
                self.send_ui_action(UiAction::CloseChat);
                if !submitted_text.trim().is_empty() {
                    self.add_chat_history(&submitted_text);
                    self.execute_chat_command(&submitted_text);
                }
                self.chat_history_index = -1;
                self.chat_player_typing = false;
                self.ui_dirty = true;
            }
            KeyCode::NumpadEnter => {}
            KeyCode::Backspace => {
                if ctrl {
                    self.chat.backspace_word();
                } else {
                    self.chat.backspace();
                }
                self.chat_suggestion_index = 0;
                self.ui_dirty = true;
            }
            KeyCode::Tab => {
                self.insert_selected_suggestion();
                self.ui_dirty = true;
            }
            KeyCode::ArrowLeft => {
                if ctrl {
                    self.chat.move_cursor_left_word();
                } else {
                    self.chat.move_cursor_left();
                }
                self.ui_dirty = true;
            }
            KeyCode::ArrowRight => {
                if ctrl {
                    self.chat.move_cursor_right_word();
                } else {
                    self.chat.move_cursor_right();
                }
                self.ui_dirty = true;
            }
            KeyCode::Home => {
                self.chat.move_cursor_home();
                self.ui_dirty = true;
            }
            KeyCode::End => {
                self.chat.move_cursor_end();
                self.ui_dirty = true;
            }
            KeyCode::ArrowUp => {
                crate::engine::ui_actions::chat_history_or_suggestion_step(self, -1);
                self.ui_dirty = true;
            }
            KeyCode::ArrowDown => {
                crate::engine::ui_actions::chat_history_or_suggestion_step(self, 1);
                self.ui_dirty = true;
            }
            _ => {}
        }
    }

    pub(crate) fn on_key_up(&mut self, key: KeyCode) {
        self.keys_down.remove(&key);
    }

    pub(crate) fn on_key_char(&mut self, c: char) {
        if self.ui_visible() {
            return;
        }
        if self.ui_mode() == UiMode::Chat {
            if self.chat_suppress_next_char {
                self.chat_suppress_next_char = false;
            } else if c >= ' ' && c != '\u{ffff}' {
                self.chat.append_char(c);
                self.chat_suggestion_index = 0;
                self.chat_history_index = -1;
                self.chat_player_typing = true;
                self.ui_dirty = true;
            }
        }
    }

    // ===================== Мышь =====================

    pub(crate) fn on_mouse_down(&mut self, button: winit::event::MouseButton) {
        if self.ui_mode() != UiMode::Playing {
            return;
        }
        self.mouse_buttons_down.insert(button);
    }

    pub(crate) fn on_mouse_up(&mut self, button: winit::event::MouseButton) {
        // Снятие кнопки безопасно в любом режиме — очищает возможные залипания.
        self.mouse_buttons_down.remove(&button);
    }

    /// Сырое смещение мыши (winit `DeviceEvent::MouseMotion`, Windows WM_INPUT).
    pub(crate) fn on_raw_mouse_motion(&mut self, dx: f32, dy: f32) {
        if self.ui_mode() != UiMode::Playing || !self.mouse_captured {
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
        if self.ui_mode() != UiMode::Playing {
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
