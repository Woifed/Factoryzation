//! Игровой контент: настройки, чат, спреи, сохранения, состояния.

pub mod chat;
pub mod chat_commands;
pub mod game_settings;
pub mod game_state;
pub mod spray_math;
pub mod spray_pattern;
pub mod stair_helper;
pub mod wedge_helper;
pub mod world_save_manager;

// Плоский реэкспорт `factoryzation_game::content::*` (в C# — единый namespace
// Factoryzation.Game.Content). GameMode живёт в factoryzation_common.
pub use crate::world::world_generator::WorldGeneratorSettings;
pub use chat::{Chat, ChatMessage};
pub use chat_commands::ChatCommands;
pub use factoryzation_common::GameMode;
pub use game_settings::GameSettings;
pub use game_state::GameState;
pub use spray_math::SprayMath;
pub use spray_pattern::{SprayPattern, SprayPatternSet};
pub use stair_helper::StairHelper;
pub use wedge_helper::WedgeHelper;
pub use world_save_manager::{SaveHeader, WorldSaveManager};
