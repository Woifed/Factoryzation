#![allow(dead_code)]

pub mod ecs;
pub mod game_mode;
pub mod inventory;
pub mod items;
pub mod math;
pub mod networking;
pub mod storage;
pub mod world;

// GameMode живёт в `game_mode`, но в C# он импортируется как
// `Factoryzation.Common.GameMode` — держим корневой реэкспорт.
pub use game_mode::GameMode;