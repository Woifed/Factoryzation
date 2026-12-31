#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Перенос `Engine/Game.Chat.cs` — чат и команды (/weather /time /gm
// /scale /speed /gravity /genworld /tp).

use glam::Vec3;

use factoryzation_common::ecs::components::GravityDirection;
use factoryzation_common::items::CreativeStorage;
use factoryzation_common::world::Vector3Int;
use factoryzation_game::content::{ChatCommands, GameMode};
use factoryzation_game::world::VoxelWorld;

use super::WeatherType;
use super::Game;

const PREGEN_CHAT_KEY: &str = "genworld";

/// Разобрать значение `/time set`: `HH:MM`, именованный период или `HHMM`.
fn parse_time_of_day(value: &str) -> Option<(i32, i32)> {
    let lower = value.to_ascii_lowercase();
    match lower.as_str() {
        "day" | "noon" => return Some((12, 0)),
        "night" | "midnight" => return Some((0, 0)),
        "sunrise" => return Some((6, 0)),
        "sunset" => return Some((18, 0)),
        _ => {}
    }

    let (hours, minutes) = if let Some((h, m)) = value.split_once(':') {
        if h.is_empty() || m.is_empty() || m.contains(':') {
            return None;
        }
        (h.parse::<i32>().ok()?, m.parse::<i32>().ok()?)
    } else if value.len() == 4 && value.bytes().all(|b| b.is_ascii_digit()) {
        let t = value.parse::<i32>().ok()?;
        (t / 100, t % 100)
    } else {
        return None;
    };

    if (0..24).contains(&hours) && (0..60).contains(&minutes) {
        Some((hours, minutes))
    } else {
        None
    }
}

impl Game {
    pub(crate) fn add_chat_history(&mut self, command: &str) {
        if self
            .chat_history
            .last()
            .is_some_and(|last| last == command)
        {
            return;
        }
        self.chat_history.push(command.to_string());
    }

    pub(crate) fn insert_selected_suggestion(&mut self) {
        let input = self.chat.input().to_string();
        let suggestions = ChatCommands::get_suggestions(&input);
        if suggestions.is_empty() {
            return;
        }
        let mut suggestion_index = self.chat_suggestion_index;
        if suggestion_index < 0 || suggestion_index as usize >= suggestions.len() {
            suggestion_index = 0;
        }
        let suggestion = &suggestions[suggestion_index as usize];
        let prefix = match input.rfind(' ') {
            Some(i) => &input[..=i],
            None => "",
        };
        self.chat.set_input(&format!("{prefix}{suggestion}"));
        self.chat_suggestion_index = 0;
    }

    pub(crate) fn execute_chat_command(&mut self, raw: &str) {
        let command = raw.trim();
        if command.is_empty() {
            return;
        }
        let total_time = self.total_time;
        let chat_color = Vec3::new(0.7, 0.7, 0.35);
        let ok_color = Vec3::new(0.4, 1.0, 0.4);
        let error_color = Vec3::new(1.0, 0.35, 0.35);
        let system_color = Vec3::new(0.85, 0.85, 0.85);

        if !command.starts_with('/') {
            self.chat.add_message(command, system_color, total_time);
            if self.is_multiplayer && self.multiplayer.is_some() {
                let id = self.multiplayer.as_ref().unwrap().local_player_id();
                if let Some(mp) = self.multiplayer.as_mut() {
                    mp.send_chat(command, id);
                }
            }
            return;
        }
        self.chat.add_message(command, chat_color, total_time);
        let tokens: Vec<&str> = command.split_whitespace().collect();
        if tokens.is_empty() {
            return;
        }
        let command_name = tokens[0].to_lowercase();

        // try/catch в C# ловил паники парсеров и показывал "Error: ..." —
        // в Rust обработчики возвращают сообщения об ошибках сами.
        match command_name.as_str() {
            "/weather" => self.handle_weather_command(&tokens, ok_color, error_color, total_time),
            "/time" => self.handle_time_command(&tokens, ok_color, error_color, total_time),
            "/gm" => self.handle_gm_command(&tokens, ok_color, error_color, total_time),
            "/scale" => self.handle_scale_command(&tokens, ok_color, error_color, total_time),
            "/speed" => self.handle_speed_command(&tokens, ok_color, error_color, total_time),
            "/gravity" => self.handle_gravity_command(&tokens, ok_color, error_color, total_time),
            "/genworld" => self.handle_gen_world_command(&tokens, ok_color, error_color, total_time),
            "/tp" => self.handle_teleport_command(&tokens, ok_color, error_color, total_time),
            _ => {
                self.chat.add_message(
                    &format!("Unknown command: {command_name}"),
                    error_color,
                    total_time,
                );
            }
        }
    }

    fn handle_weather_command(
        &mut self,
        parts: &[&str],
        ok_color: Vec3,
        err_color: Vec3,
        time: f32,
    ) {
        if parts.len() < 2 {
            self.chat
                .add_message("Usage: /weather <clear|rain|thunder>", err_color, time);
            return;
        }
        let weather_name = parts[1].to_lowercase();
        self.weather = match weather_name.as_str() {
            "clear" => WeatherType::Clear,
            "rain" => WeatherType::Rain,
            "thunder" => WeatherType::Thunder,
            "superrain" => WeatherType::SuperRain,
            _ => {
                self.chat.add_message(
                    &format!("Unknown weather: {weather_name}"),
                    err_color,
                    time,
                );
                return;
            }
        };
        let text = match self.weather {
            WeatherType::Clear => "Weather set to clear",
            WeatherType::Rain => "Weather set to rain",
            WeatherType::Thunder => "Weather set to thunder",
            WeatherType::SuperRain => "Weather set to super rain",
        };
        self.chat.add_message(text, ok_color, time);
    }

    fn handle_time_command(
        &mut self,
        parts: &[&str],
        ok_color: Vec3,
        err_color: Vec3,
        time: f32,
    ) {
        if parts.len() < 3 {
            self.chat
                .add_message("Usage: /time <speed|set> <value>", err_color, time);
            return;
        }
        let subcommand = parts[1].to_lowercase();
        if subcommand == "speed" {
            let Ok(parsed_speed) = parts[2].parse::<f32>() else {
                self.chat.add_message(
                    "Invalid speed. Use a positive number, e.g. /time speed 2",
                    err_color,
                    time,
                );
                return;
            };
            if parsed_speed <= 0.0 {
                self.chat.add_message(
                    "Invalid speed. Use a positive number, e.g. /time speed 2",
                    err_color,
                    time,
                );
                return;
            }
            self.day_time_multiplier = parsed_speed;
            self.chat
                .add_message(&format!("Time speed set to {parsed_speed}x"), ok_color, time);
        } else if subcommand == "set" {
            let time_string = parts[2];
            match parse_time_of_day(time_string) {
                Some((hours, minutes)) => {
                    self.day_time = hours as f32 + minutes as f32 / 60.0;
                    self.chat.add_message(
                        &format!("Time set to {hours:02}:{minutes:02}"),
                        ok_color,
                        time,
                    );
                }
                None => {
                    self.chat.add_message(
                        "Invalid time. Use HH:MM (e.g. 12:00), day/night or HHMM (e.g. 1000)",
                        err_color,
                        time,
                    );
                }
            }
        } else {
            self.chat.add_message(
                &format!("Unknown time subcommand: {subcommand}"),
                err_color,
                time,
            );
        }
    }

    fn handle_gm_command(
        &mut self,
        parts: &[&str],
        ok_color: Vec3,
        err_color: Vec3,
        time: f32,
    ) {
        if parts.len() < 2 {
            self.chat
                .add_message("Usage: /gm <0|1|2>", err_color, time);
            return;
        }
        let mode_arg = parts[1].to_lowercase();
        let target = match mode_arg.as_str() {
            "1" | "creative" => GameMode::Creative,
            "0" | "survival" => GameMode::Survival,
            "2" | "spectator" | "spec" => GameMode::Spectator,
            _ => {
                self.chat.add_message(
                    &format!("Unknown game mode: {mode_arg}"),
                    err_color,
                    time,
                );
                return;
            }
        };
        if self.is_multiplayer && self.multiplayer.is_some() && !self.is_host {
            // Клиент НЕ меняет режим сам: только просит сервер.
            if let Some(mp) = self.multiplayer.as_mut() {
                mp.send_game_mode_request(target);
            }
            self.chat.add_message(
                &format!("Requested game mode {target} from server"),
                ok_color,
                time,
            );
            return;
        }
        self.set_game_mode(target);
        self.chat
            .add_message(&format!("Game mode set to {target}"), ok_color, time);
    }

    pub(crate) fn set_game_mode(&mut self, mode: GameMode) {
        if self.game_mode == mode {
            return;
        }
        self.game_mode = mode;
        // Wireframe (F3+V) разрешён только в креативе.
        if mode != GameMode::Creative && self.wireframe_mode {
            self.wireframe_mode = false;
            if let Some(r) = self.renderer.as_ref() {
                r.set_wireframe_mode(false);
            }
            if let Some(weapon) = self.weapon_renderer.as_mut() {
                weapon.set_wireframe_mode(false);
            }
        }
        if let Some(inventory) = self.inventory.as_mut() {
            inventory.set_mode(mode);
        }
        self.open_storage = if mode == GameMode::Creative {
            Some(CreativeStorage::create())
        } else {
            None
        };
        if self.ecs.is_some() {
            let local_id = if self.is_multiplayer {
                self.multiplayer
                    .as_ref()
                    .map(|m| m.local_player_id())
                    .unwrap_or(0)
            } else {
                0
            };
            if mode == GameMode::Spectator {
                self.ecs().set_player_flying(true);
            } else if mode == GameMode::Survival {
                self.ecs().set_player_flying(false);
            }
            self.ecs()
                .set_player_no_clip(local_id, mode == GameMode::Spectator);
            // Хост — владелец режимов: рассылает авторитетное значение.
            if self.is_multiplayer && self.is_host && self.multiplayer.is_some() {
                if let Some(authority) = self.game_mode_authority.as_mut() {
                    authority.assign_initial(local_id, mode);
                }
                if let Some(mp) = self.multiplayer.as_mut() {
                    mp.send_game_mode_set(local_id, mode);
                }
            }
        }
    }

    fn handle_scale_command(
        &mut self,
        parts: &[&str],
        ok_color: Vec3,
        err_color: Vec3,
        time: f32,
    ) {
        if parts.len() < 3 || !parts[1].eq_ignore_ascii_case("set") {
            self.chat.add_message(
                "Usage: /scale set <value>  (cm, e.g. 180  |  multiplier, e.g. 2x)",
                err_color,
                time,
            );
            return;
        }
        let value_text = parts[2];
        let scale_mult = if value_text
            .get(..1)
            .is_some_and(|c| c.eq_ignore_ascii_case("x"))
            || value_text.to_lowercase().ends_with('x')
        {
            let num_text = &value_text[..value_text.len() - 1];
            match num_text.parse::<f32>() {
                Ok(v) if v > 0.0 => v,
                _ => {
                    self.chat.add_message(
                        "Invalid multiplier. Use e.g. /scale set 2x",
                        err_color,
                        time,
                    );
                    return;
                }
            }
        } else {
            match value_text.parse::<f32>() {
                Ok(v) if v > 0.0 => v / 180.0,
                _ => {
                    self.chat.add_message(
                        "Invalid height. Use cm (e.g. /scale set 180) or multiplier (e.g. /scale set 2x)",
                        err_color,
                        time,
                    );
                    return;
                }
            }
        };
        // C#: entity.Get<CPlayerScale>() с проверкой IsAlive — фасадный
        // сеттер предполагает ту же проверку внутри.
        self.ecs().set_player_scale(scale_mult);
        self.chat.add_message(
            &format!(
                "Scale set to {scale_mult:.2}x ({} cm)",
                scale_mult * 180.0
            ),
            ok_color,
            time,
        );
    }

    fn handle_speed_command(
        &mut self,
        parts: &[&str],
        ok_color: Vec3,
        err_color: Vec3,
        time: f32,
    ) {
        if parts.len() < 2 {
            self.chat.add_message(
                "Usage: /speed <value>  (e.g. /speed 2  |  /speed 2x  |  /speed 0.5)",
                err_color,
                time,
            );
            return;
        }
        let value_text = parts[1];
        let speed_mult = if value_text.to_lowercase().ends_with('x') {
            let num_text = &value_text[..value_text.len() - 1];
            match num_text.parse::<f32>() {
                Ok(v) if v > 0.0 => v,
                _ => {
                    self.chat.add_message(
                        "Invalid multiplier. Use e.g. /speed 2x",
                        err_color,
                        time,
                    );
                    return;
                }
            }
        } else {
            match value_text.parse::<f32>() {
                Ok(v) if v > 0.0 => v,
                _ => {
                    self.chat.add_message(
                        "Invalid speed. Use a positive number, e.g. /speed 2",
                        err_color,
                        time,
                    );
                    return;
                }
            }
        };
        self.player_speed_multiplier = speed_mult;
        self.chat.add_message(
            &format!("Player speed multiplier set to {speed_mult:.2}x"),
            ok_color,
            time,
        );
    }

    fn handle_gen_world_command(
        &mut self,
        parts: &[&str],
        ok_color: Vec3,
        err_color: Vec3,
        time: f32,
    ) {
        if self.world.is_none() || self.ecs.is_none() {
            self.chat
                .add_message("World is not loaded", err_color, time);
            return;
        }

        // /genworld stop — отменить запущенную предгенерацию.
        if parts.len() >= 2 && parts[1].eq_ignore_ascii_case("stop") {
            if !self.world.as_ref().unwrap().is_pregenerating() {
                self.chat
                    .add_message("No world pregeneration is running", err_color, time);
                return;
            }
            self.world.as_ref().unwrap().stop_pregeneration();
            return;
        }

        if self.world.as_ref().unwrap().is_pregenerating() {
            self.chat.add_message(
                "Pregeneration is already running — /genworld stop to cancel",
                err_color,
                time,
            );
            return;
        }

        let count = if parts.len() >= 2 {
            parts[1].parse::<i32>().ok()
        } else {
            None
        };
        let Some(count) = count.filter(|&c| c > 0) else {
            self.chat.add_message(
                "Usage: /genworld <chunks> | /genworld stop   (e.g. /genworld 256)",
                err_color,
                time,
            );
            return;
        };
        if count > 100_000 {
            self.chat
                .add_message("Too many chunks (max 100000)", err_color, time);
            return;
        }

        let center_chunk = Vector3Int::from_position(
            self.ecs().get_player_position(),
            VoxelWorld::CHUNK_SIZE,
        );
        self.world
            .as_ref()
            .unwrap()
            .start_pregeneration(count, center_chunk);

        if !self.world.as_ref().unwrap().is_pregenerating() {
            self.chat.add_message(
                "Nothing to generate — all chunks around you are already loaded",
                ok_color,
                time,
            );
            return;
        }

        self.pregen_active = true;
        self.pregen_last_done = 0;
        self.pregen_last_sample_time = time;
        self.pregen_eta = -1.0;
        let (_done, total) = self.world.as_ref().unwrap().pregen_progress();
        self.chat.add_or_update_message(
            PREGEN_CHAT_KEY,
            &format!("Generating world: 0/{total} chunks (0%)"),
            ok_color,
            time,
        );
    }

    /// Вызывается из on_update: двигает live-строку прогресса в чате и
    /// переводит её в финальное сообщение, когда предгенерация закончилась.
    pub(crate) fn update_pregen_progress(&mut self) {
        let Some(world) = self.world.as_ref() else {
            return;
        };

        if !world.is_pregenerating() {
            if self.pregen_active {
                self.pregen_active = false;
                let (done, total) = world.pregen_progress();
                let final_text = if done >= total {
                    format!("World pregeneration complete: {total} chunks")
                } else {
                    format!("World pregeneration stopped: {done}/{total} chunks")
                };
                self.chat.add_or_update_message(
                    PREGEN_CHAT_KEY,
                    &final_text,
                    Vec3::new(0.4, 1.0, 0.4),
                    self.total_time,
                );
                self.chat.release_message(PREGEN_CHAT_KEY);
                self.pregen_eta = -1.0;
            }
            return;
        }

        let (done_now, total_now) = world.pregen_progress();

        // Скорость (чанков/с) по скользящему окну, ETA — с экспоненциальным
        // сглаживанием, чтобы цифры не дёргались от кадра к кадру.
        let dt = self.total_time - self.pregen_last_sample_time;
        if dt >= 0.5 {
            let rate = (done_now - self.pregen_last_done) as f32 / dt;
            if rate > 0.01 {
                let eta = (total_now - done_now) as f32 / rate;
                self.pregen_eta = if self.pregen_eta < 0.0 {
                    eta
                } else {
                    self.pregen_eta * 0.7 + eta * 0.3
                };
            }
            self.pregen_last_done = done_now;
            self.pregen_last_sample_time = self.total_time;
        }

        let pct = if total_now > 0 {
            (100.0 * done_now as f32 / total_now as f32) as i32
        } else {
            100
        };
        let eta_text = if self.pregen_eta >= 0.0 {
            format!(", ~{}s left", self.pregen_eta as i32)
        } else {
            String::new()
        };
        self.chat.add_or_update_message(
            PREGEN_CHAT_KEY,
            &format!(
                "Generating world: {done_now}/{total_now} chunks ({pct}%{eta_text}) — /genworld stop to cancel"
            ),
            Vec3::new(0.4, 1.0, 0.4),
            self.total_time,
        );
    }

    fn handle_gravity_command(
        &mut self,
        parts: &[&str],
        ok_color: Vec3,
        err_color: Vec3,
        time: f32,
    ) {
        if parts.len() < 2 {
            self.chat.add_message(
                "Usage: /gravity <down|up|north|south|east|west>",
                err_color,
                time,
            );
            return;
        }
        let dir_arg = parts[1].to_lowercase();
        let (dir, gravity_vec) = match dir_arg.as_str() {
            "down" => (GravityDirection::Down, Vec3::new(0.0, -1.0, 0.0)),
            "up" => (GravityDirection::Up, Vec3::new(0.0, 1.0, 0.0)),
            "north" => (GravityDirection::North, Vec3::new(0.0, 0.0, -1.0)),
            "south" => (GravityDirection::South, Vec3::new(0.0, 0.0, 1.0)),
            "east" => (GravityDirection::East, Vec3::new(1.0, 0.0, 0.0)),
            "west" => (GravityDirection::West, Vec3::new(-1.0, 0.0, 0.0)),
            _ => {
                self.chat.add_message(
                    &format!("Unknown gravity direction: {dir_arg}"),
                    err_color,
                    time,
                );
                return;
            }
        };
        self.ecs().set_player_gravity(dir, gravity_vec);
        self.chat
            .add_message(&format!("Gravity set to {dir_arg}"), ok_color, time);
    }

    fn handle_teleport_command(
        &mut self,
        parts: &[&str],
        ok_color: Vec3,
        err_color: Vec3,
        time: f32,
    ) {
        if self.ecs.is_none() {
            self.chat
                .add_message("World is not loaded", err_color, time);
            return;
        }
        if parts.len() < 4 {
            self.chat
                .add_message("Usage: /tp <x> <y> <z>", err_color, time);
            return;
        }
        let (Ok(x), Ok(y), Ok(z)) = (
            parts[1].parse::<f32>(),
            parts[2].parse::<f32>(),
            parts[3].parse::<f32>(),
        ) else {
            self.chat.add_message(
                "Invalid coordinates. Use numbers, e.g. /tp 100 64 -200",
                err_color,
                time,
            );
            return;
        };
        let local_id = if self.is_multiplayer {
            self.multiplayer
                .as_ref()
                .map(|m| m.local_player_id())
                .unwrap_or(0)
        } else {
            0
        };
        self.ecs()
            .set_player_position(local_id, Vec3::new(x, y, z));
        self.chat.add_message(
            &format!("Teleported to {x:.1} {y:.1} {z:.1}"),
            ok_color,
            time,
        );
    }
}

#[cfg(test)]
mod tests {
    use super::parse_time_of_day;

    #[test]
    fn parses_named_and_clock_times() {
        assert_eq!(parse_time_of_day("12:00"), Some((12, 0)));
        assert_eq!(parse_time_of_day("9:05"), Some((9, 5)));
        assert_eq!(parse_time_of_day("day"), Some((12, 0)));
        assert_eq!(parse_time_of_day("DAY"), Some((12, 0)));
        assert_eq!(parse_time_of_day("night"), Some((0, 0)));
        assert_eq!(parse_time_of_day("1000"), Some((10, 0)));
        assert_eq!(parse_time_of_day("2359"), Some((23, 59)));
        assert_eq!(parse_time_of_day("24:00"), None);
        assert_eq!(parse_time_of_day("12:60"), None);
        assert_eq!(parse_time_of_day("noon!"), None);
    }
}
