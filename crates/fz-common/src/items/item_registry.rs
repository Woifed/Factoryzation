use std::sync::OnceLock;

use serde::{Deserialize, Serialize};

#[derive(Copy, Clone, PartialEq, Eq, Hash, Ord, PartialOrd, Debug, Default, Serialize, Deserialize)]
#[repr(u16)]
pub enum ItemId {
    #[default]
    None = 0,
    MP5 = 1,
    Spear = 2,
    PortalGun = 3,
}

impl std::fmt::Display for ItemId {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        let s = match self {
            ItemId::None => "None",
            ItemId::MP5 => "MP5",
            ItemId::Spear => "Spear",
            ItemId::PortalGun => "PortalGun",
        };
        f.write_str(s)
    }
}

#[derive(Copy, Clone, PartialEq, Eq, Hash, Ord, PartialOrd, Debug, Default)]
#[repr(u8)]
pub enum ItemCategory {
    #[default]
    Block = 0,
    Tool = 1,
    Weapon = 2,
    Item = 3,
    Gun = 4,
}

#[derive(Clone, PartialEq, Debug, Default)]
pub struct ItemData {
    pub id: ItemId,
    pub name: String,
    pub model_path: String,
    pub category: ItemCategory,
    pub damage: f32,
    pub attack_speed: f32,
    pub mining_speed: f32,
    pub max_stack: i32,
}

impl ItemData {
    pub fn new(
        id: ItemId,
        name: &str,
        model_path: &str,
        category: ItemCategory,
    ) -> Self {
        Self {
            id,
            name: name.to_string(),
            model_path: model_path.to_string(),
            category,
            damage: 0.0,
            attack_speed: 4.0,
            mining_speed: 1.0,
            max_stack: 64,
        }
    }
}

#[derive(Copy, Clone, PartialEq, Debug, Default)]
pub struct GunData {
    pub magazine_size: i32,
}

pub struct ItemRegistry;

fn item_entries() -> &'static Vec<(ItemId, ItemData)> {
    static ENTRIES: OnceLock<Vec<(ItemId, ItemData)>> = OnceLock::new();
    ENTRIES.get_or_init(|| {
        vec![
            (
                ItemId::MP5,
                ItemData {
                    id: ItemId::MP5,
                    name: "MP5".to_string(),
                    model_path: "Models/mp5_bb.bbmodel".to_string(),
                    category: ItemCategory::Gun,
                    damage: 15.0,
                    attack_speed: 12.5,
                    mining_speed: 1.0,
                    max_stack: 1,
                },
            ),
            (
                ItemId::Spear,
                ItemData {
                    id: ItemId::Spear,
                    name: "Spear".to_string(),
                    model_path: "Models/Spear.bbmodel".to_string(),
                    category: ItemCategory::Weapon,
                    damage: 8.0,
                    attack_speed: 4.0,
                    mining_speed: 1.0,
                    max_stack: 1,
                },
            ),
            (
                ItemId::PortalGun,
                ItemData {
                    id: ItemId::PortalGun,
                    name: "PortalGun".to_string(),
                    model_path: "Models/Spear.bbmodel".to_string(),
                    category: ItemCategory::Gun,
                    damage: 0.0,
                    attack_speed: 2.0,
                    mining_speed: 1.0,
                    max_stack: 1,
                },
            ),
        ]
    })
}

fn gun_entries() -> &'static Vec<(ItemId, GunData)> {
    static ENTRIES: OnceLock<Vec<(ItemId, GunData)>> = OnceLock::new();
    ENTRIES.get_or_init(|| vec![(ItemId::MP5, GunData { magazine_size: 30 })])
}

impl ItemRegistry {
    pub fn is_gun(id: ItemId) -> bool {
        gun_entries().iter().any(|(gun_id, _)| *gun_id == id)
    }

    pub fn get_magazine_size(id: ItemId) -> i32 {
        gun_entries()
            .iter()
            .find(|(gun_id, _)| *gun_id == id)
            .map(|(_, gun)| gun.magazine_size)
            .unwrap_or(0)
    }

    pub fn get(id: ItemId) -> ItemData {
        item_entries()
            .iter()
            .find(|(item_id, _)| *item_id == id)
            .map(|(_, data)| data.clone())
            .unwrap_or_default()
    }

    pub fn get_all_item_ids() -> Vec<ItemId> {
        item_entries().iter().map(|(id, _)| *id).collect()
    }

    pub fn get_all_items() -> Vec<ItemData> {
        item_entries()
            .iter()
            .map(|(_, data)| data.clone())
            .collect()
    }

    pub fn all_items() -> Vec<ItemData> {
        Self::get_all_items()
    }
}