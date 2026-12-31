#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Логика инвентаря для slot-based UI (React/WebView). Hit-test слотов
// выполняется в браузере; Rust получает хранилище (`player` / `open`) и индекс
// слота, сохраняя двойной клик, drag&drop и серверные операции.

use factoryzation_common::items::{InventoryActionPacket, Storage, StorageKind};

use super::Game;

/// Какое хранилище адресует действие из React.
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub(crate) enum StorageTarget {
    Player,
    Open,
}

impl StorageTarget {
    pub(crate) fn from_str(s: &str) -> Option<Self> {
        match s {
            "player" => Some(Self::Player),
            "open" => Some(Self::Open),
            _ => None,
        }
    }

    pub(crate) fn as_str(&self) -> &'static str {
        match self {
            Self::Player => "player",
            Self::Open => "open",
        }
    }
}

impl Game {
    /// Копия storage по целевому идентификатору из IPC.
    pub(crate) fn storage_for_target(&self, target: StorageTarget) -> Option<Storage> {
        match target {
            StorageTarget::Player => self.inventory.as_ref().map(|inv| inv.grid().clone()),
            StorageTarget::Open => self.open_storage.clone(),
        }
    }

    pub(crate) fn toggle_inventory(&mut self) {
        // Переход допустим только Playing <-> Inventory (см. ui_state).
        self.send_ui_action(crate::engine::ui_state::UiAction::ToggleInventory);
    }

    pub(crate) fn close_inventory(&mut self) {
        self.send_ui_action(crate::engine::ui_state::UiAction::CloseInventory);
    }

    /// Клик (ЛКМ/ПКМ) по слоту из React.
    pub(crate) fn handle_inventory_slot_down(
        &mut self,
        target: StorageTarget,
        slot: i32,
        right_click: bool,
    ) {
        let Some(inv) = self.inventory.as_ref() else {
            return;
        };
        if !right_click {
            let started_empty = !inv.has_held_item();
            let is_double_click = self.last_inventory_click_time >= 0.0
                && self.total_time - self.last_inventory_click_time
                    <= Self::DOUBLE_CLICK_THRESHOLD
                && self.last_click_started_empty_handed;
            self.last_inventory_click_time = self.total_time;
            self.last_click_started_empty_handed = started_empty;

            if is_double_click && inv.has_held_item() {
                if let Some(inv) = self.inventory.as_mut() {
                    inv.gather_held();
                }
                if let Some(mut storage) = self.open_storage.clone() {
                    if let Some(inv) = self.inventory.as_mut() {
                        inv.gather_from_other(&mut storage);
                    }
                    self.open_storage = Some(storage);
                }
                // Предсказание + операция серверу: снапшот подтвердит/откатит.
                self.send_inventory_op(InventoryActionPacket::gather());
                return;
            }
        }

        // ЛКМ с предметом в руке над принимающим слотом начинает drag.
        if !right_click
            && self
                .inventory
                .as_ref()
                .is_some_and(|inv| inv.has_held_item())
        {
            let Some(storage) = self.storage_for_target(target) else {
                return;
            };
            let (held_block, held_item) = self
                .inventory
                .as_ref()
                .map(|inv| (inv.held_block(), inv.held_item()))
                .unwrap_or_default();
            if storage.can_accept(slot, held_block, held_item) {
                self.is_dragging = true;
                self.drag_storage = Some(storage);
                self.drag_slots.clear();
                self.drag_slots.push(slot);
                return;
            }
        }

        self.click_slot_on_storage(target, slot, right_click);
    }

    /// Одиночный клик по слоту (без drag).
    fn click_slot_on_storage(&mut self, target: StorageTarget, slot: i32, right_click: bool) {
        match target {
            StorageTarget::Player => {
                if let Some(inv) = self.inventory.as_mut() {
                    if right_click {
                        inv.pick_up_slot_right(slot);
                    } else {
                        inv.pick_up_slot(slot);
                    }
                }
                // Клик по своей сетке: сервер исполняет ту же TakeFromSlot
                // на авторитетной копии.
                self.send_inventory_op(InventoryActionPacket::click_slot(slot as u8, right_click));
            }
            StorageTarget::Open => {
                let Some(mut open_storage) = self.open_storage.clone() else {
                    return;
                };
                if open_storage.kind() == StorageKind::Creative {
                    if self
                        .inventory
                        .as_ref()
                        .is_some_and(|inv| inv.has_held_item())
                    {
                        if let Some(inv) = self.inventory.as_mut() {
                            inv.clear_held();
                        }
                        self.send_inventory_op(InventoryActionPacket::clear_held());
                    } else {
                        if let Some(inv) = self.inventory.as_mut() {
                            inv.take_from_storage(&mut open_storage, slot as usize, right_click);
                        }
                        self.open_storage = Some(open_storage);
                        // Сервер исполняет операцию по индексу детерминированного
                        // каталога креатива.
                        self.send_inventory_op(InventoryActionPacket::take_creative(
                            slot as u8,
                            right_click,
                        ));
                    }
                } else {
                    if let Some(inv) = self.inventory.as_mut() {
                        inv.take_from_storage(&mut open_storage, slot as usize, right_click);
                    }
                    self.open_storage = Some(open_storage);
                    self.send_inventory_op(InventoryActionPacket::click_slot(
                        slot as u8,
                        right_click,
                    ));
                }
            }
        }
    }

    /// Mouseenter слота во время drag: добавить слот, если то же хранилище и
    /// оно принимает держимый предмет.
    pub(crate) fn inventory_drag_enter(&mut self, target: StorageTarget, slot: i32) {
        if !self.is_dragging || self.drag_storage.is_none() {
            return;
        }
        if !self
            .inventory
            .as_ref()
            .is_some_and(|inv| inv.has_held_item())
        {
            return;
        }
        let Some(storage) = self.storage_for_target(target) else {
            return;
        };
        let same_storage = self
            .drag_storage
            .as_ref()
            .is_some_and(|drag| drag.id() == storage.id());
        let accepts = self.drag_storage.as_ref().is_some_and(|drag| {
            let (held_block, held_item) = self
                .inventory
                .as_ref()
                .map(|inv| (inv.held_block(), inv.held_item()))
                .unwrap_or_default();
            drag.can_accept(slot, held_block, held_item)
        });
        if same_storage && accepts && !self.drag_slots.contains(&slot) {
            self.drag_slots.push(slot);
        }
    }

    /// Завершение drag при отпускании ЛКМ.
    pub(crate) fn finalize_drag(&mut self) {
        let drag_storage = self.drag_storage.take();
        let drag_slots = std::mem::take(&mut self.drag_slots);
        self.is_dragging = false;
        let (Some(storage), true) = (drag_storage, self.inventory.is_some()) else {
            return;
        };
        let is_player = storage.kind() == StorageKind::Player;
        let count = drag_slots.len();
        if count == 1 {
            let slot = drag_slots[0];
            if is_player {
                if let Some(inv) = self.inventory.as_mut() {
                    inv.place_held(slot);
                }
                // Одиночный слот: та же семантика PutToSlot достигается
                // ClickSlot'ом (метод сам кладёт/меняет по состоянию руки).
                self.send_inventory_op(InventoryActionPacket::click_slot(slot as u8, false));
            } else {
                let open = self.open_storage.as_mut();
                if let (Some(inv), Some(open)) = (self.inventory.as_mut(), open) {
                    inv.place_into_storage(open, slot);
                }
            }
        } else if count > 1 {
            let held_count = self
                .inventory
                .as_ref()
                .map(|inv| inv.held_count())
                .unwrap_or(0);
            let per_slot = held_count / count as i32;
            let remainder = held_count % count as i32;
            for (i, &slot) in drag_slots.iter().enumerate() {
                let slot_count = if per_slot != 0 {
                    per_slot + if i as i32 >= count as i32 - remainder { 1 } else { 0 }
                } else if (i as i32) < held_count {
                    1
                } else {
                    0
                };
                if slot_count > 0 {
                    if is_player {
                        if let Some(inv) = self.inventory.as_mut() {
                            inv.place_drag_grid(slot, slot_count);
                        }
                        self.send_inventory_op(InventoryActionPacket::drag_place(
                            slot as u8,
                            false,
                            slot_count as i16,
                        ));
                    } else if let (Some(inv), Some(open)) =
                        (self.inventory.as_mut(), self.open_storage.as_mut())
                    {
                        inv.place_drag(open, slot, slot_count);
                    }
                }
            }
        }
    }

    pub(crate) fn cancel_drag(&mut self) {
        self.is_dragging = false;
        self.drag_storage = None;
        self.drag_slots.clear();
    }

    /// Скролл: при открытом контейнере — прокрутка креатива, иначе хотбар.
    /// `scroll_y > 0` означает прокрутку вверх (как в winit).
    pub(crate) fn inventory_scroll(&mut self, scroll_y: f32) {
        if self.inventory_open && self.open_storage.is_some() {
            let scroll_step = if scroll_y > 0.0 {
                -1
            } else if scroll_y < 0.0 {
                1
            } else {
                0
            };
            self.open_scroll_offset = (self.open_scroll_offset + scroll_step).max(0);
        } else {
            let slot_step = if scroll_y > 0.0 {
                1
            } else if scroll_y < 0.0 {
                -1
            } else {
                0
            };
            if slot_step != 0 {
                let size = Game::HOTBAR_SIZE as i32;
                self.selected_slot = ((self.selected_slot - slot_step) % size + size) % size;
            }
        }
    }
}
