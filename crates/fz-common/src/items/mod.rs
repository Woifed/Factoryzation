//! Идентификаторы предметов, реестр предметов и доступ к инвентарю/хранилищам.
//!
//! В C# всё это лежало в `Factoryzation.Common.Items`; в Rust разнесено по
//! модулям, здесь — плоский реэкспорт.

pub mod item_registry;

pub use crate::inventory::Inventory;
pub use crate::networking::player_command::{InventoryActionPacket, InventoryOpType};
pub use crate::storage::{CreativeStorage, Storage, StorageKind};
pub use crate::world::block::BlockId;
pub use item_registry::{GunData, ItemCategory, ItemData, ItemId, ItemRegistry};
