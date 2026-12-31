#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Состояние UI-меню (главное меню, выбор/создание мира, мультиплеер, пауза,
// настройки). Отрисовка и ввод выполняются React-приложением в WebView
// (см. `ui_bridge.rs` и каталог `ui/`), а этот модуль хранит авторитетное
// состояние и игровую логику экранов.

use factoryzation_game::content::{GameMode, GameSettings, GameState, WorldSaveManager};

use crate::engine::WorldPreview;

/// `MenuUI` — состояние экранов меню и превью мира.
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
    pub world_list_scroll: i32,

    pub gen_cave_scale: f32,

    pub selected_game_mode: GameMode,

    pub connect_ip: String,
    pub connect_port: String,
    pub connect_ip_focused: bool,
    pub connect_port_focused: bool,
    pub multiplayer_status: String,

    pub settings: GameSettings,

    pub preview: WorldPreview,

    pub confirm_delete_world: Option<String>,
    pub world_list_status: Option<String>,
}

/// Диапазоны слайдеров настроек генерации.
pub const SLIDER_MIN_FREQ: f32 = 0.001;
pub const SLIDER_MAX_FREQ: f32 = 0.02;
pub const SLIDER_MIN_HEIGHT: f32 = 16.0;
pub const SLIDER_MAX_HEIGHT: f32 = 128.0;
pub const SLIDER_MIN_CAVE: f32 = 0.0;
pub const SLIDER_MAX_CAVE: f32 = 3.0;
pub const SLIDER_MIN_PERSISTENCE: f32 = 0.1;
pub const SLIDER_MAX_PERSISTENCE: f32 = 0.9;
pub const SLIDER_MIN_LACUNARITY: f32 = 1.0;
pub const SLIDER_MAX_LACUNARITY: f32 = 4.0;
pub const SLIDER_MIN_OCTAVES: f32 = 1.0;
pub const SLIDER_MAX_OCTAVES: f32 = 10.0;
pub const SLIDER_MIN_SEA_LEVEL: f32 = 8.0;
pub const SLIDER_MAX_SEA_LEVEL: f32 = 64.0;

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
            selected_game_mode: GameMode::Survival,
            connect_ip: "127.0.0.1".to_string(),
            connect_port: "7777".to_string(),
            connect_ip_focused: false,
            connect_port_focused: false,
            multiplayer_status: String::new(),
            settings: GameSettings::default(),
            preview: WorldPreview::new(),
            confirm_delete_world: None,
            world_list_status: None,
        }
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

    // ===================== Выбор мира =====================

    /// Обновить список сохранённых миров с диска.
    pub fn refresh_saved_worlds(&mut self) {
        self.confirm_delete_world = None;
        self.world_list_status = None;
        let mut names = WorldSaveManager::get_save_names();
        names.sort_by(|a, b| a.to_lowercase().cmp(&b.to_lowercase()));
        self.saved_world_names = names;
        self.world_list_scroll = 0;
    }

    /// Закрыть окно подтверждения удаления. true, если оно было открыто.
    pub fn cancel_pending_delete(&mut self) -> bool {
        if self.confirm_delete_world.is_none() {
            return false;
        }
        self.confirm_delete_world = None;
        true
    }

    pub fn confirm_delete_world(&mut self) {
        let Some(name) = self.confirm_delete_world.take() else {
            return;
        };
        if name.is_empty() {
            return;
        }
        WorldSaveManager::delete_world(&name);
        self.refresh_saved_worlds();
        self.world_list_status = Some(format!("DELETED: {name}"));
    }

    // ===================== Создание мира =====================

    pub fn randomize_seed(&mut self) {
        let seed = fastrand::i32(..);
        self.seed_input = seed.to_string();
        self.apply_seed_input();
    }

    pub fn apply_seed_input(&mut self) -> bool {
        if let Ok(seed) = self.seed_input.trim().parse::<i32>() {
            self.world_seed = seed;
            self.preview.set_seed(seed);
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
        format!("{base_name} {}", fastrand::i32(1000..9999))
    }

    /// `ApplySliderValue` — слайдеры параметров генерации (0..6).
    pub fn apply_slider_value(&mut self, index: usize, value: f32) {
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

    /// Пересобрать превью, если параметры изменились.
    pub fn regenerate_preview(&mut self) {
        self.preview.regenerate_if_needed();
    }
}

impl Default for MenuUI {
    fn default() -> Self {
        Self::new()
    }
}
