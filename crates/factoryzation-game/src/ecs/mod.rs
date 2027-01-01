//! ECS-системы (свободные функции над `WorldFacade`) и сам фасад.
//!
//! В C# системы были статическими классами — здесь сохранены оба стиля:
//! модуль со свободными функциями (`movement_system::update`) и обёртка-тип
//! (`CameraSyncSystem::update`), как того требует перенесённый клиентский
//! код.

pub mod camera_sync_system;
pub mod collision_system;
pub mod core_systems;
pub mod gravity_system;
pub mod item_system;
pub mod jump_system;
pub mod movement_system;
pub mod player_input_system;
pub mod world_facade;

pub use crate::ecs::camera_sync_system::CameraSyncSystem;
pub use crate::ecs::core_systems::{register_core_systems, SimParams};
pub use crate::ecs::item_system::ItemSystem;
pub use crate::ecs::player_input_system::{InputSnapshot, PlayerInputSystem};
pub use crate::ecs::world_facade::WorldFacade;
// CMoveInput живёт в общих компонентах, но в C# импортировался из
// Factoryzation.Game.Ecs — держим реэкспорт здесь.
pub use factoryzation_common::ecs::components::CMoveInput;
