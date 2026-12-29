#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Перенос `Engine/MenuUI.cs` — базовый partial меню: состояние экранов,
// ввод (клик/скролл/поля ввода), раскладка CreateWorld и рендер титульного
// экрана. Остальные экраны — в menu_ui_{widgets,pause,multiplayer,
// create_world,world_select}.rs.

use std::collections::HashSet;

use winit::event::MouseButton;

use factoryzation_game::content::{GameMode, GameSettings, GameState, WorldSaveManager};

use crate::engine::WorldPreview;

/// C#: `MenuUI` — UI главного меню/паузы/настроек.
pub struct MenuUI {
    pub state: GameState,

    pub world_name: String,
    pub world_seed: i32,
    pub seed_input: String,
    pub seed_focused: bool,
    pub name_input: String,
    pub name_focused: bool,

    /// Имена сохранённых миров для экрана выбора (обновляется при входе).
    pub saved_world_names: Vec<String>,
    pub(crate) world_list_scroll: i32,

    pub gen_cave_scale: f32,

    pub start_game_requested: bool,
    pub start_game_seed: Option<i32>,
    pub selected_game_mode: GameMode,
    pub load_save_requested: bool,
    pub load_save_name: Option<String>,
    pub quit_requested: bool,

    pub multiplayer_requested: bool,
    pub host_game_requested: bool,
    pub connect_ip: String,
    pub connect_port: String,
    pub connect_ip_focused: bool,
    pub connect_port_focused: bool,
    pub multiplayer_status: String,

    pub resume_requested: bool,
    pub return_to_main_menu_requested: bool,
    pub settings_requested: bool,
    pub settings_back_requested: bool,
    pub settings_changed: bool,

    pub settings: GameSettings,

    pub preview: WorldPreview,
    pub(crate) preview_texture_dirty: bool,

    pub(crate) text: Option<crate::engine::SharedText>,
    pub(crate) menu_mouse_down: HashSet<MouseButton>,

    pub(crate) confirm_delete_world: Option<String>,
    pub(crate) world_list_status: Option<String>,
}

/// C#: `Slider*` диапазоны настроек генерации.
pub(crate) const SLIDER_MIN_FREQ: f32 = 0.001;
pub(crate) const SLIDER_MAX_FREQ: f32 = 0.02;
pub(crate) const SLIDER_MIN_HEIGHT: f32 = 16.0;
pub(crate) const SLIDER_MAX_HEIGHT: f32 = 128.0;
pub(crate) const SLIDER_MIN_CAVE: f32 = 0.0;
pub(crate) const SLIDER_MAX_CAVE: f32 = 3.0;
pub(crate) const SLIDER_MIN_PERSISTENCE: f32 = 0.1;
pub(crate) const SLIDER_MAX_PERSISTENCE: f32 = 0.9;
pub(crate) const SLIDER_MIN_LACUNARITY: f32 = 1.0;
pub(crate) const SLIDER_MAX_LACUNARITY: f32 = 4.0;
pub(crate) const SLIDER_MIN_OCTAVES: f32 = 1.0;
pub(crate) const SLIDER_MAX_OCTAVES: f32 = 10.0;
pub(crate) const SLIDER_MIN_SEA_LEVEL: f32 = 8.0;
pub(crate) const SLIDER_MAX_SEA_LEVEL: f32 = 64.0;

/// C#: `WorldList*` константы (MenuUI.WorldSelect.cs).
pub(crate) const WORLD_LIST_ROW_H: f32 = 0.075;
pub(crate) const WORLD_LIST_X: f32 = -0.35;
pub(crate) const WORLD_LIST_W: f32 = 0.70;
pub(crate) const WORLD_LIST_MAX_VISIBLE: i32 = 12;
pub(crate) const WORLD_LIST_DEL_BTN_W: f32 = 0.10;
pub(crate) const WORLD_LIST_DEL_BTN_H: f32 = 0.055;
pub(crate) const WORLD_LIST_DEL_BTN_Y_OFF: f32 = 0.005;
pub(crate) const WORLD_LIST_DEL_BTN_X: f32 = WORLD_LIST_X + WORLD_LIST_W - WORLD_LIST_DEL_BTN_W - 0.006;

/// C#: модальное окно подтверждения удаления мира.
pub(crate) const CONFIRM_PANEL_X: f32 = -0.32;
pub(crate) const CONFIRM_PANEL_Y: f32 = -0.20;
pub(crate) const CONFIRM_PANEL_W: f32 = 0.64;
pub(crate) const CONFIRM_PANEL_H: f32 = 0.44;
pub(crate) const CONFIRM_DEL_BTN_X: f32 = -0.30;
pub(crate) const CONFIRM_CANCEL_BTN_X: f32 = 0.04;
pub(crate) const CONFIRM_BTN_Y: f32 = -0.12;
pub(crate) const CONFIRM_BTN_W: f32 = 0.26;
pub(crate) const CONFIRM_BTN_H: f32 = 0.08;

/// C#: `CreateWorldLayout` — единый источник раскладки для рендера и
/// хит-тестов экрана создания мира.
pub(crate) mod create_world_layout {
    use glam::Vec2;

    pub const PANEL_LEFT: f32 = -0.92;
    pub const PANEL_RIGHT: f32 = 0.92;
    pub const PANEL_TOP: f32 = 0.92;
    pub const PANEL_BOTTOM: f32 = -0.92;

    pub const MODE_BUTTONS: [Vec2; 2] = [Vec2::new(-0.90, 0.62), Vec2::new(-0.46, 0.62)];
    pub const MODE_BTN_W: f32 = 0.42;
    pub const MODE_BTN_H: f32 = 0.10;

    pub const NAME_FIELD: Vec2 = Vec2::new(-0.90, 0.28);
    pub const NAME_FIELD_W: f32 = 0.40;
    pub const FIELD_H: f32 = 0.09;

    pub const SEED_FIELD: Vec2 = Vec2::new(-0.46, 0.28);
    pub const SEED_FIELD_W: f32 = 0.26;
    pub const RND_BUTTON: Vec2 = Vec2::new(-0.17, 0.28);
    pub const RND_BTN_W: f32 = 0.10;

    pub const SLIDER_PANEL_X: f32 = -0.90;
    pub const SLIDER_PANEL_W: f32 = 0.90;
    pub const SLIDER_TRACK_X: f32 = -0.76;
    pub const SLIDER_TRACK_W: f32 = 0.56;
    pub const SLIDER_VALUE_X: f32 = -0.17;
    pub const SLIDER_STEP: f32 = 0.115;
    pub const SLIDER_TOP: f32 = 0.14;
    pub const SLIDER_BAR_H: f32 = 0.024;

    pub const PREVIEW_X: f32 = 0.12;
    pub const PREVIEW_TOP: f32 = 0.80;
    pub const PREVIEW_SIZE: f32 = 0.46;
    pub const PREVIEW_LABEL_Y: f32 = 0.84;

    pub const BACK_BTN: Vec2 = Vec2::new(-0.90, -0.86);
    pub const CREATE_BTN: Vec2 = Vec2::new(0.30, -0.86);
    pub const BIG_BTN_W: f32 = 0.26;
    pub const CREATE_BTN_W: f32 = 0.60;
    pub const BIG_BTN_H: f32 = 0.09;
}

impl MenuUI {
    pub fn new() -> Self {
        Self {
            state: GameState::MainMenu,
            world_name: "New World".to_string(),
            world_seed: 42,
            seed_input: "42".to_string(),
            seed_focused: false,
            name_input: "New World".to_string(),
            name_focused: false,
            saved_world_names: Vec::new(),
            world_list_scroll: 0,
            gen_cave_scale: 1.0,
            start_game_requested: false,
            start_game_seed: None,
            selected_game_mode: GameMode::Survival,
            load_save_requested: false,
            load_save_name: None,
            quit_requested: false,
            multiplayer_requested: false,
            host_game_requested: false,
            connect_ip: "127.0.0.1".to_string(),
            connect_port: "7777".to_string(),
            connect_ip_focused: false,
            connect_port_focused: false,
            multiplayer_status: String::new(),
            resume_requested: false,
            return_to_main_menu_requested: false,
            settings_requested: false,
            settings_back_requested: false,
            settings_changed: false,
            settings: GameSettings::default(),
            preview: WorldPreview::new(),
            preview_texture_dirty: true,
            text: None,
            menu_mouse_down: HashSet::new(),
            confirm_delete_world: None,
            world_list_status: None,
        }
    }

    pub fn initialize(
        &mut self,
        device: &std::sync::Arc<wgpu::Device>,
        queue: &std::sync::Arc<wgpu::Queue>,
        format: wgpu::TextureFormat,
    ) {
        let renderer = crate::engine::TextRenderer::new(device, queue, format);
        self.text = Some(crate::engine::SharedText::new(renderer));
    }

    // ===================== Настройки генерации (синхронизированы с превью) =====================

    pub fn gen_frequency(&self) -> f32 {
        self.preview.frequency as f32
    }
    pub fn gen_height(&self) -> f32 {
        self.preview.height as f32
    }
    pub fn gen_persistence(&self) -> f32 {
        self.preview.persistence as f32
    }
    pub fn gen_lacunarity(&self) -> f32 {
        self.preview.lacunarity as f32
    }
    pub fn gen_octaves(&self) -> i32 {
        self.preview.octaves
    }
    pub fn gen_sea_level(&self) -> i32 {
        self.preview.sea_level
    }

    // ===================== Ввод =====================

    pub fn handle_mouse_down(&mut self, x: f32, y: f32, screen_w: u32, screen_h: u32) -> bool {
        let nx = (x / screen_w as f32) * 2.0 - 1.0;
        let ny = 1.0 - (y / screen_h as f32) * 2.0;

        match self.state {
            GameState::MainMenu => {
                if hit_test(nx, ny, -0.18, 0.12, 0.36, 0.09) {
                    self.state = GameState::WorldSelect;
                    self.refresh_saved_worlds();
                    return true;
                }
                if hit_test(nx, ny, -0.18, 0.0, 0.36, 0.09) {
                    self.state = GameState::MultiplayerConnect;
                    self.multiplayer_status.clear();
                    return true;
                }
                if hit_test(nx, ny, -0.18, -0.12, 0.36, 0.09) {
                    self.quit_requested = true;
                    return true;
                }
            }
            GameState::WorldSelect => {
                // Модальное окно подтверждения удаления перехватывает все клики.
                if self.confirm_delete_world.is_some() {
                    if hit_test(
                        nx,
                        ny,
                        CONFIRM_DEL_BTN_X,
                        CONFIRM_BTN_Y,
                        CONFIRM_BTN_W,
                        CONFIRM_BTN_H,
                    ) {
                        self.confirm_delete_world();
                        return true;
                    }
                    if hit_test(
                        nx,
                        ny,
                        CONFIRM_CANCEL_BTN_X,
                        CONFIRM_BTN_Y,
                        CONFIRM_BTN_W,
                        CONFIRM_BTN_H,
                    ) {
                        self.confirm_delete_world = None;
                        return true;
                    }
                    return true;
                }

                if hit_test(nx, ny, -0.35, -0.7, 0.25, 0.07) {
                    self.world_list_status = None;
                    self.state = GameState::MainMenu;
                    return true;
                }
                if hit_test(nx, ny, 0.1, -0.7, 0.25, 0.07) {
                    self.state = GameState::CreateWorld;
                    // Всегда предлагаем свежее уникальное имя для нового мира.
                    self.world_name = Self::generate_unique_world_name("New World");
                    self.name_input = self.world_name.clone();
                    self.name_focused = false;
                    self.seed_focused = false;
                    self.preview.set_seed(self.world_seed);
                    self.preview.regenerate();
                    self.preview_texture_dirty = true;
                    return true;
                }

                // Клик по строке: кнопка DEL — подтверждение удаления,
                // иначе — загрузка мира.
                let visible = self.get_world_list_visible_count();
                let names = self.saved_world_names.clone();
                for i in 0..visible {
                    let idx = self.world_list_scroll as usize + i;
                    if idx >= names.len() {
                        break;
                    }
                    let name = names[idx].clone();
                    let row_y = 0.45 - WORLD_LIST_ROW_H * (i as f32 + 1.0);
                    if hit_test(
                        nx,
                        ny,
                        WORLD_LIST_DEL_BTN_X,
                        row_y + WORLD_LIST_DEL_BTN_Y_OFF,
                        WORLD_LIST_DEL_BTN_W,
                        WORLD_LIST_DEL_BTN_H,
                    ) {
                        self.confirm_delete_world = Some(name);
                        self.world_list_status = None;
                        return true;
                    }
                    if hit_test(
                        nx,
                        ny,
                        WORLD_LIST_X,
                        row_y,
                        WORLD_LIST_W,
                        WORLD_LIST_ROW_H - 0.008,
                    ) {
                        self.load_save_name = Some(name);
                        self.load_save_requested = true;
                        return true;
                    }
                }
                // Клик по пустому месту списка — убрать статусное сообщение.
                self.world_list_status = None;
            }
            GameState::CreateWorld => {
                use create_world_layout as L;
                // Кнопки режима игры.
                if hit_test(
                    nx,
                    ny,
                    L::MODE_BUTTONS[0].x,
                    L::MODE_BUTTONS[0].y,
                    L::MODE_BTN_W,
                    L::MODE_BTN_H,
                ) {
                    self.selected_game_mode = GameMode::Survival;
                    return true;
                }
                if hit_test(
                    nx,
                    ny,
                    L::MODE_BUTTONS[1].x,
                    L::MODE_BUTTONS[1].y,
                    L::MODE_BTN_W,
                    L::MODE_BTN_H,
                ) {
                    self.selected_game_mode = GameMode::Creative;
                    return true;
                }

                // Поле NAME.
                if hit_test(
                    nx,
                    ny,
                    L::NAME_FIELD.x,
                    L::NAME_FIELD.y,
                    L::NAME_FIELD_W,
                    L::FIELD_H,
                ) {
                    self.name_focused = true;
                    self.seed_focused = false;
                    return true;
                }
                // Поле SEED.
                if hit_test(
                    nx,
                    ny,
                    L::SEED_FIELD.x,
                    L::SEED_FIELD.y,
                    L::SEED_FIELD_W,
                    L::FIELD_H,
                ) {
                    self.seed_focused = true;
                    self.name_focused = false;
                    return true;
                }
                // Кнопка RND.
                if hit_test(
                    nx,
                    ny,
                    L::RND_BUTTON.x,
                    L::RND_BUTTON.y,
                    L::RND_BTN_W,
                    L::FIELD_H,
                ) {
                    self.seed_focused = true;
                    self.name_focused = false;
                    self.randomize_seed();
                    return true;
                }
                self.seed_focused = false;
                self.name_focused = false;

                // BACK.
                if hit_test(
                    nx,
                    ny,
                    L::BACK_BTN.x,
                    L::BACK_BTN.y,
                    L::BIG_BTN_W,
                    L::BIG_BTN_H,
                ) {
                    self.state = GameState::WorldSelect;
                    return true;
                }

                // CREATE WORLD.
                if hit_test(
                    nx,
                    ny,
                    L::CREATE_BTN.x,
                    L::CREATE_BTN.y,
                    L::CREATE_BTN_W,
                    L::BIG_BTN_H,
                ) {
                    self.apply_name_input();
                    // Гарантируем, что CREATE всегда создаёт НОВЫЙ мир.
                    let base = if self.world_name.trim().is_empty() {
                        "New World".to_string()
                    } else {
                        self.world_name.clone()
                    };
                    self.world_name = Self::generate_unique_world_name(&base);
                    self.name_input = self.world_name.clone();
                    self.start_game_requested = true;
                    self.start_game_seed = Some(self.world_seed);
                    return true;
                }

                // Слайдеры (совпадают с RenderCreateWorld).
                let slider_pad = 0.03f32;
                let slider_mins = [
                    SLIDER_MIN_FREQ,
                    SLIDER_MIN_HEIGHT,
                    SLIDER_MIN_CAVE,
                    SLIDER_MIN_PERSISTENCE,
                    SLIDER_MIN_LACUNARITY,
                    SLIDER_MIN_SEA_LEVEL,
                    SLIDER_MIN_OCTAVES,
                ];
                let slider_maxs = [
                    SLIDER_MAX_FREQ,
                    SLIDER_MAX_HEIGHT,
                    SLIDER_MAX_CAVE,
                    SLIDER_MAX_PERSISTENCE,
                    SLIDER_MAX_LACUNARITY,
                    SLIDER_MAX_SEA_LEVEL,
                    SLIDER_MAX_OCTAVES,
                ];
                for i in 0..7 {
                    let slider_y = L::SLIDER_TOP - i as f32 * L::SLIDER_STEP;
                    if hit_test(
                        nx,
                        ny,
                        L::SLIDER_TRACK_X - slider_pad,
                        slider_y - L::SLIDER_BAR_H / 2.0 - 0.025,
                        L::SLIDER_TRACK_W + slider_pad * 2.0,
                        L::SLIDER_BAR_H + 0.09,
                    ) {
                        let mut t = (nx - L::SLIDER_TRACK_X) / L::SLIDER_TRACK_W;
                        t = t.clamp(0.0, 1.0);
                        let val = slider_mins[i] + t * (slider_maxs[i] - slider_mins[i]);
                        self.apply_slider_value(i, val);
                        self.preview_texture_dirty = true;
                        return true;
                    }
                }
            }
            GameState::MultiplayerConnect => {
                if hit_test(nx, ny, -0.35, -0.7, 0.25, 0.07) {
                    self.state = GameState::MainMenu;
                    return true;
                }
                if hit_test(nx, ny, -0.35, 0.02, 0.7, 0.09) {
                    self.connect_ip_focused = true;
                    self.connect_port_focused = false;
                    return true;
                }
                if hit_test(nx, ny, -0.35, -0.09, 0.7, 0.09) {
                    self.connect_port_focused = true;
                    self.connect_ip_focused = false;
                    return true;
                }
                if hit_test(nx, ny, -0.2, -0.3, 0.4, 0.09) {
                    self.multiplayer_requested = true;
                    return true;
                }
                if hit_test(nx, ny, -0.2, -0.42, 0.4, 0.09) {
                    self.host_game_requested = true;
                    return true;
                }
            }
            GameState::Paused => {
                if hit_test(nx, ny, -0.18, 0.06, 0.36, 0.09) {
                    self.resume_requested = true;
                    return true;
                }
                if hit_test(nx, ny, -0.18, -0.06, 0.36, 0.09) {
                    self.settings_requested = true;
                    return true;
                }
                if hit_test(nx, ny, -0.18, -0.18, 0.36, 0.09) {
                    self.return_to_main_menu_requested = true;
                    return true;
                }
            }
            GameState::Settings => {
                let panel_x = -0.4f32;
                let row_h = 0.09f32;
                let row_start_y = 0.55f32;
                let row_gap = 0.11f32;
                let slider_x = 0.12f32;
                let slider_w = 0.45f32;
                let settings_slider_pad = 0.015f32;

                // VSync toggle (row 0).
                if hit_test(nx, ny, panel_x, row_start_y - 0.02, 0.72, row_h) {
                    self.settings.vsync = !self.settings.vsync;
                    self.settings_changed = true;
                    return true;
                }
                // FOV slider (row 1).
                {
                    let sy = row_start_y - row_gap;
                    if hit_test(
                        nx,
                        ny,
                        slider_x - settings_slider_pad,
                        sy - 0.03,
                        slider_w + settings_slider_pad * 2.0,
                        0.15,
                    ) {
                        let t = ((nx - slider_x) / slider_w).clamp(0.0, 1.0);
                        self.settings.fov = 60.0 + t * 60.0;
                        self.settings_changed = true;
                        return true;
                    }
                }
                // Render Distance slider (row 2).
                {
                    let sy = row_start_y - 2.0 * row_gap;
                    if hit_test(
                        nx,
                        ny,
                        slider_x - settings_slider_pad,
                        sy - 0.03,
                        slider_w + settings_slider_pad * 2.0,
                        0.15,
                    ) {
                        let t = ((nx - slider_x) / slider_w).clamp(0.0, 1.0);
                        self.settings.simulation_distance = (2.0 + t * 30.0) as i32;
                        self.settings.grass_distance = self
                            .settings
                            .grass_distance
                            .min(self.settings.simulation_distance);
                        self.settings_changed = true;
                        return true;
                    }
                }
                // Mouse Sensitivity slider (row 3).
                {
                    let sy = row_start_y - 3.0 * row_gap;
                    if hit_test(
                        nx,
                        ny,
                        slider_x - settings_slider_pad,
                        sy - 0.03,
                        slider_w + settings_slider_pad * 2.0,
                        0.15,
                    ) {
                        let t = ((nx - slider_x) / slider_w).clamp(0.0, 1.0);
                        self.settings.mouse_sensitivity = 0.05 + t * 0.95;
                        self.settings_changed = true;
                        return true;
                    }
                }
                // Master Volume slider (row 4).
                {
                    let sy = row_start_y - 4.0 * row_gap;
                    if hit_test(
                        nx,
                        ny,
                        slider_x - settings_slider_pad,
                        sy - 0.03,
                        slider_w + settings_slider_pad * 2.0,
                        0.15,
                    ) {
                        let t = ((nx - slider_x) / slider_w).clamp(0.0, 1.0);
                        self.settings.master_volume = t;
                        self.settings_changed = true;
                        return true;
                    }
                }
                // Grass Distance slider (row 5).
                {
                    let sy = row_start_y - 5.0 * row_gap;
                    if hit_test(
                        nx,
                        ny,
                        slider_x - settings_slider_pad,
                        sy - 0.03,
                        slider_w + settings_slider_pad * 2.0,
                        0.15,
                    ) {
                        let t = ((nx - slider_x) / slider_w).clamp(0.0, 1.0);
                        self.settings.grass_distance =
                            (t * self.settings.simulation_distance as f32) as i32;
                        self.settings_changed = true;
                        return true;
                    }
                }
                // LOD Distance slider (row 6).
                {
                    let sy = row_start_y - 6.0 * row_gap;
                    if hit_test(
                        nx,
                        ny,
                        slider_x - settings_slider_pad,
                        sy - 0.03,
                        slider_w + settings_slider_pad * 2.0,
                        0.15,
                    ) {
                        let t = ((nx - slider_x) / slider_w).clamp(0.0, 1.0);
                        self.settings.lod_distance = (2.0 + t * 126.0) as i32;
                        self.settings_changed = true;
                        return true;
                    }
                }
                // World Saturation slider (row 7).
                {
                    let sy = row_start_y - 7.0 * row_gap;
                    if hit_test(
                        nx,
                        ny,
                        slider_x - settings_slider_pad,
                        sy - 0.03,
                        slider_w + settings_slider_pad * 2.0,
                        0.15,
                    ) {
                        let t = ((nx - slider_x) / slider_w).clamp(0.0, 1.0);
                        self.settings.world_saturation = t * 2.0;
                        self.settings_changed = true;
                        return true;
                    }
                }
                // BACK button.
                if hit_test(nx, ny, panel_x + 0.02, -0.72, 0.2, 0.07) {
                    self.settings_back_requested = true;
                    return true;
                }
                // DEFAULTS button.
                if hit_test(nx, ny, panel_x + 0.26, -0.72, 0.2, 0.07) {
                    self.settings.reset_to_defaults();
                    self.settings_changed = true;
                    return true;
                }
            }
            _ => {}
        }
        false
    }

    pub fn handle_mouse_up(&mut self) {}

    pub fn handle_scroll(&mut self, delta: f32) {
        if self.state == GameState::WorldSelect
            && self.confirm_delete_world.is_none()
            && self.saved_world_names.len() as i32 > WORLD_LIST_MAX_VISIBLE
        {
            self.world_list_scroll -= delta.signum() as i32;
            self.world_list_scroll = self.world_list_scroll.clamp(
                0,
                self.saved_world_names.len() as i32 - WORLD_LIST_MAX_VISIBLE,
            );
        }
    }

    pub fn randomize_seed(&mut self) {
        let seed = fastrand::i32(..);
        self.seed_input = seed.to_string();
        self.apply_seed_input();
    }

    pub fn apply_seed_input(&mut self) -> bool {
        if let Ok(seed) = self.seed_input.trim().parse::<i32>() {
            self.world_seed = seed;
            self.preview.set_seed(seed);
            self.preview_texture_dirty = true;
            return true;
        }
        false
    }

    /// Применить введённое имя мира из текстового поля.
    pub fn apply_name_input(&mut self) {
        let trimmed = self.name_input.trim();
        self.world_name = if trimmed.is_empty() {
            "New World".to_string()
        } else {
            trimmed.to_string()
        };
    }

    /// Если имя уже занято — добавить суффикс " (2)", " (3)" и т.д.
    pub fn generate_unique_world_name(base_name: &str) -> String {
        let base_name = base_name.trim();
        let base_name = if base_name.is_empty() {
            "New World"
        } else {
            base_name
        };
        if !WorldSaveManager::save_exists(base_name) {
            return base_name.to_string();
        }
        for i in 2..1000 {
            let candidate = format!("{base_name} ({i})");
            if !WorldSaveManager::save_exists(&candidate) {
                return candidate;
            }
        }
        // fallback — случайный суффикс.
        format!("{base_name} {}", fastrand::i32(1000..9999))
    }

    // refresh_saved_worlds / confirm_delete_world / get_world_list_visible_count
    // перенесены в menu_ui_world_select.rs.

    /// C#: `ApplySliderValue` (MenuUI.Widgets.cs).
    pub(crate) fn apply_slider_value(&mut self, index: usize, value: f32) {
        match index {
            0 => self.preview.set_frequency(value),
            1 => self.preview.set_height(value),
            2 => {
                self.gen_cave_scale = value;
                self.preview.caves_enabled = value > 0.0;
            }
            3 => self.preview.set_persistence(value),
            4 => self.preview.set_lacunarity(value),
            5 => self.preview.set_sea_level(value as i32),
            6 => self.preview.set_octaves(value as i32),
            _ => {}
        }
    }

    // ===================== Рендер =====================

    pub fn render(&mut self, time: f32) {
        // Фон экранов (кроме паузы/настроек поверх сцены).
        if self.state != GameState::Paused && self.state != GameState::Settings {
            if let Some(text) = self.text.as_ref() {
                text.draw_quad(-1.0, -1.0, 2.0, 2.0, 0.12, 0.12, 0.18, 1.0);
            }
        }

        match self.state {
            GameState::MainMenu => self.render_main_menu(time),
            GameState::WorldSelect => self.render_world_select(time),
            GameState::CreateWorld => self.render_create_world(time),
            GameState::MultiplayerConnect => self.render_multiplayer_connect(time),
            GameState::Paused => self.render_pause_menu(time),
            GameState::Settings => self.render_settings(time),
            _ => {}
        }
    }

    fn render_main_menu(&mut self, time: f32) {
        let title_y = 0.75f32;
        let pulse = (time * 2.0).sin() * 0.03;
        let title = "FACTORYZATION";
        let title_scale = 0.028f32;
        let version = "v0.1";
        let version_scale = 0.012f32;
        let help1 = "WASD - MOVE   SPACE - JUMP   LMB - MINE   RMB - PLACE";
        let help2 = "F1 - MOUSE   F3 - FPS   F11 - FULLSCREEN";
        let help_scale = 0.009f32;

        let text = self.text.clone();
        let Some(text) = text.as_ref() else {
            return;
        };
        let title_w = crate::engine::text_helper::measure_width(title, title_scale);
        text.draw_text(
            title,
            -title_w / 2.0,
            title_y + pulse,
            title_scale,
            0.9,
            0.8,
            0.3,
        );
        text.draw_text(version, -0.95, -0.92, version_scale, 0.5, 0.5, 0.5);

        self.draw_button("PLAY", -0.18, 0.12, 0.36, 0.09, 0.2, 0.6, 0.3, time);
        self.draw_button("MULTIPLAYER", -0.18, 0.0, 0.36, 0.09, 0.4, 0.4, 0.8, time);
        self.draw_button("QUIT", -0.18, -0.12, 0.36, 0.09, 0.6, 0.2, 0.2, time);

        let help1_w = crate::engine::text_helper::measure_width(help1, help_scale);
        text.draw_text(
            help1,
            -help1_w / 2.0,
            -0.35,
            help_scale,
            0.4,
            0.4,
            0.5,
        );
        let help2_w = crate::engine::text_helper::measure_width(help2, help_scale);
        text.draw_text(
            help2,
            -help2_w / 2.0,
            -0.42,
            help_scale,
            0.4,
            0.4,
            0.5,
        );
    }
}

pub(crate) fn hit_test(nx: f32, ny: f32, x: f32, y: f32, w: f32, h: f32) -> bool {
    nx >= x && nx <= x + w && ny >= y && ny <= y + h
}

impl Default for MenuUI {
    fn default() -> Self {
        Self::new()
    }
}
