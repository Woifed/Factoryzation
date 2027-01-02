//! # Подсистема моддинга движка
//!
//! Движок не содержит игровой логики: всё, что считается «игрой», подключается
//! к нему как мод — объект, реализующий [`Mod`]. Ядро проекта (crate
//! `factoryzation-game`) тоже является модом (`factoryzation`), который
//! регистрируется встроенным через [`ModLoader::register`].
//!
//! ## Архитектура (ООП + ECS)
//!
//! - **ООП**: [`Mod`] — интерфейс жизненного цикла; [`ModContext`] — фасад
//!   API движка; [`ModRegistry`] владеет объектами модов (`Box<dyn Mod>`),
//!   их состояниями ([`ModState`]) и порядком зависимостей.
//! - **ECS**: моды регистрируют системы ([`EcsSystem`]) в общий
//!   [`SystemScheduler`], который прогоняет их над `hecs::World` по стадиям
//!   ([`SystemStage`]) каждый тик.
//!
//! ## Жизненный цикл
//!
//! ```text
//! ModLoader::register / сканирование каталогов
//!        │
//!        ▼
//! load_all()   — порядок: зависимости раньше зависимых
//! init_all()   — регистрация ECS-систем, подписок, ресурсов
//! tick_all(dt) — каждый кадр (реестр) + run_all(world) (планировщик)
//! shutdown_all() — обратный порядок, выгрузка систем
//! ```
//!
//! ## Дисковые моды
//!
//! Каждая папка `mods/<id>/` с файлом `mod.json` обнаруживается
//! автоматически. Без поля `entry` это датамод ([`DataMod`]) — ресурсы и
//! манифест; с `entry: "my_mod.dll"` загрузчик ищет экспортируемую функцию
//! [`MOD_CREATE_SYMBOL`] в динамической библиотеке.

pub mod api;
pub mod context;
pub mod events;
pub mod graphics;
pub mod gui;
pub mod loader;
pub mod manifest;
pub mod registry;
pub mod systems;

pub use api::{DataMod, Mod};
pub use context::ModContext;
pub use events::{EventBus, ModEvent};
pub use graphics::{
    DrawCommand, DrawPayload, DrawSpec, GraphicsCommand, ModGraphics, ModUniforms, ModVertex,
    RenderSpace, SharedModGraphics,
};
pub use gui::{ModGuiAction, ModGuiRegistry, ModPanel, ModWidget, SharedModGui};
pub use loader::{MOD_CREATE_SYMBOL, MOD_MANIFEST_FILE, ModCreateFn, ModLoader};
pub use manifest::{ModError, ModId, ModManifest, ModSide};
pub use registry::{ModRegistry, ModState, verify_global_mods};
pub use systems::{
    EcsSystem, FunctionSystem, SharedScheduler, SystemContext, SystemScheduler, SystemStage,
};
