#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Перенос `Engine/Game.Weather.cs` — параметры дождя/ветра по погоде и
// таймер молний. В C# это вложенный класс `Game.WeatherManager` со ссылкой
// на Game; здесь — ассоциативные функции (поля погоды живут в Game).

use glam::Vec2;

use super::{Game, WeatherType};

/// Агрегатор погодных параметров (C#: `Game.WeatherManager`).
pub struct WeatherManager;

impl WeatherManager {
    pub fn new() -> Self {
        Self
    }

    pub fn update_rain_weather(game: &mut Game, dt: f32) {
        let total_time = game.total_time;
        let wind_phase_a =
            0.5 + 0.5 * (total_time * 0.27).sin() * (total_time * 0.13 + 1.3).sin();
        let wind_phase_b = 0.5 + 0.5 * (total_time * 0.19 + 0.7).sin();
        let wind_angle = total_time * 0.05;
        let wind_speed_base = 5.0 + 11.0 * (0.5 + 0.5 * (total_time * 0.11 + 2.1).sin());

        match game.weather {
            WeatherType::Thunder => {
                game.rain_speed = 50.0 + 34.0 * wind_phase_a;
                game.rain_density = (13000.0 + 2000.0 * wind_phase_b) / 20000.0;
                game.rain_wind = Vec2::new(wind_angle.cos(), wind_angle.sin())
                    * (wind_speed_base + 28.0 + 16.0 * wind_phase_b);
                if game.prev_weather != WeatherType::Thunder {
                    game.lightning_timer = 120.0 + game.spray_rng.next_f32() * 120.0;
                }
                if game.lightning_timer <= 0.0 && game.lightning_flash <= 0.0 {
                    game.lightning_flash = 1.0;
                    game.lightning_timer = 120.0 + game.spray_rng.next_f32() * 120.0;
                }
                game.lightning_timer -= dt;
                game.lightning_flash = (0.0f32).max(game.lightning_flash - dt * 4.0);
            }
            WeatherType::SuperRain => {
                game.rain_speed = 110.0 + 60.0 * wind_phase_a;
                game.rain_density = 1.0;
                game.rain_wind = Vec2::new(wind_angle.cos(), wind_angle.sin())
                    * (wind_speed_base + 40.0 + 20.0 * wind_phase_b);
                game.lightning_flash = 0.0;
                game.lightning_timer = 0.0;
            }
            WeatherType::Rain => {
                game.rain_speed = 28.0 + 26.0 * wind_phase_a;
                game.rain_density = (6000.0 + 2000.0 * wind_phase_b) / 20000.0;
                game.rain_wind =
                    Vec2::new(wind_angle.cos(), wind_angle.sin()) * wind_speed_base;
                game.lightning_flash = 0.0;
                game.lightning_timer = 0.0;
            }
            WeatherType::Clear => {
                game.lightning_flash = 0.0;
                game.lightning_timer = 0.0;
            }
        }
        game.prev_weather = game.weather;
    }
}

impl Default for WeatherManager {
    fn default() -> Self {
        Self::new()
    }
}
