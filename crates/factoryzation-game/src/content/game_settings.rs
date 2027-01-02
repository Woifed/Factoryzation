use std::path::PathBuf;

use serde::{Deserialize, Serialize};

/// Настройки игры (аналог `GameSettings` из C#): JSON `settings.json`
/// рядом с бинарником, автосохранение полей с дефолтами.
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(default)]
pub struct GameSettings {
    pub fullscreen: bool,
    pub vsync: bool,
    pub fov: f32,
    pub simulation_distance: i32,
    pub mouse_sensitivity: f32,
    pub master_volume: f32,
    pub grass_distance: i32,
    pub lod_distance: i32,
    pub world_saturation: f32,
    /// Имя выбранного аватара (файл `Avatars/<avatar>`).
    pub avatar: String,
}

impl Default for GameSettings {
    fn default() -> Self {
        Self {
            fullscreen: false,
            vsync: true,
            fov: 70.0,
            simulation_distance: 8,
            mouse_sensitivity: 0.2,
            master_volume: 1.0,
            grass_distance: 0,
            lod_distance: 6,
            world_saturation: 1.4,
            avatar: "LucasDust.bbmodel".to_string(),
        }
    }
}

impl GameSettings {
    fn settings_path() -> PathBuf {
        std::env::current_exe()
            .ok()
            .and_then(|p| p.parent().map(|d| d.join("settings.json")))
            .unwrap_or_else(|| PathBuf::from("settings.json"))
    }

    pub fn load() -> Self {
        let path = Self::settings_path();
        if let Ok(json) = std::fs::read_to_string(&path) {
            if let Ok(mut settings) = serde_json::from_str::<GameSettings>(&json) {
                if settings.grass_distance > settings.simulation_distance {
                    settings.grass_distance = settings.simulation_distance;
                }
                return settings;
            }
        }
        GameSettings::default()
    }

    pub fn reset_to_defaults(&mut self) {
        *self = GameSettings::default();
    }

    pub fn save(&self) {
        if let Ok(json) = serde_json::to_string_pretty(self) {
            let _ = std::fs::write(Self::settings_path(), json);
        }
    }
}
