#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Перенос `Engine/Game.Inventory.cs` — клики по слотам инвентаря/контейнера,
// hit-test слотов в NDC и финализация drag&drop.

use factoryzation_common::items::{InventoryActionPacket, InventoryOpType, Storage, StorageKind};

use super::Game;

/// Размеры слотов инвентаря в NDC (C#: константы в хит-тесте).
const SLOT_SIZE: f32 = 0.08;
const SLOT_GAP: f32 = 0.006;

fn slot_height() -> f32 {
    SLOT_SIZE * 8.0 / 5.0
}

fn grid_left() -> f32 {
    let grid_width = 9.0 * SLOT_SIZE + 8.0 * SLOT_GAP;
    (0.0 - grid_width) / 2.0
}

impl Game {
    pub(crate) fn handle_inventory_click(
        &mut self,
        mouse_x: f32,
        mouse_y: f32,
        screen_w: u32,
        screen_h: u32,
        right_click: bool,
        double_click: bool,
    ) {
        if self.inventory.is_none() {
            return;
        }
        if double_click
            && self
                .inventory
                .as_ref()
                .is_some_and(|inv| inv.has_held_item())
        {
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

        let ndc_x = mouse_x / screen_w as f32 * 2.0 - 1.0;
        let ndc_y = 1.0 - mouse_y / screen_h as f32 * 2.0;
        let slot_size = SLOT_SIZE;
        let slot_h = slot_height();
        let gap = SLOT_GAP;
        let grid_left = grid_left();

        if let Some(mut open_storage) = self.open_storage.clone() {
            if open_storage.kind() == StorageKind::Creative {
                let open_top = 0.6 + self.open_scroll_offset as f32 * (slot_h + gap);
                for i in 0..open_storage.size() {
                    if !open_storage.has_content(i) {
                        continue;
                    }
                    let col = i % 9;
                    let row = i / 9;
                    let slot_x = grid_left + col as f32 * (slot_size + gap);
                    let slot_y = open_top - row as f32 * (slot_h + gap);
                    if !(slot_y < -1.1)
                        && !(slot_y > 0.9)
                        && ndc_x >= slot_x
                        && ndc_x <= slot_x + slot_size
                        && ndc_y >= slot_y
                        && ndc_y <= slot_y + slot_h
                    {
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
                                inv.take_from_storage(&mut open_storage, i, right_click);
                            }
                            self.open_storage = Some(open_storage);
                            // Сервер исполняет ту же операцию по индексу
                            // детерминированного каталога креатива.
                            self.send_inventory_op(InventoryActionPacket::take_creative(
                                i as u8,
                                right_click,
                            ));
                        }
                        return;
                    }
                }
            } else {
                let container_top = 0.6;
                for j in 0..open_storage.rows() {
                    for k in 0..9 {
                        let slot = ((open_storage.rows() - 1 - j) * 9 + k) as i32;
                        let slot_x = grid_left + k as f32 * (slot_size + gap);
                        let slot_y = container_top - j as f32 * (slot_h + gap);
                        if ndc_x >= slot_x
                            && ndc_x <= slot_x + slot_size
                            && ndc_y >= slot_y
                            && ndc_y <= slot_y + slot_h
                        {
                            if let Some(inv) = self.inventory.as_mut() {
                                inv.take_from_storage(&mut open_storage, slot as usize, right_click);
                            }
                            self.open_storage = Some(open_storage);
                            self.send_inventory_op(InventoryActionPacket::click_slot(
                                slot as u8,
                                right_click,
                            ));
                            return;
                        }
                    }
                }
            }
        }

        let inv_top = -0.448;
        for l in 0..4 {
            for m in 0..9 {
                let slot2 = ((3 - l) * 9 + m) as i32;
                let slot_x = grid_left + m as f32 * (slot_size + gap);
                let slot_y = inv_top - l as f32 * (slot_h + gap);
                if ndc_x >= slot_x
                    && ndc_x <= slot_x + slot_size
                    && ndc_y >= slot_y
                    && ndc_y <= slot_y + slot_h
                {
                    if let Some(inv) = self.inventory.as_mut() {
                        if right_click {
                            inv.pick_up_slot_right(slot2);
                        } else {
                            inv.pick_up_slot(slot2);
                        }
                    }
                    // Клик по своей сетке: сервер исполняет ту же
                    // TakeFromSlot на авторитетной копии (взять/положить/
                    // обменять — метод сам разбирается по состоянию руки).
                    self.send_inventory_op(InventoryActionPacket::click_slot(
                        slot2 as u8,
                        right_click,
                    ));
                    return;
                }
            }
        }
    }

    /// Hit-test слота под мышью. Успех → хранилище (своя сетка или
    /// открытый контейнер) и индекс слота.
    pub(crate) fn try_get_inventory_slot_at(
        &self,
        mouse_x: f32,
        mouse_y: f32,
        screen_w: u32,
        screen_h: u32,
    ) -> Option<(Storage, i32)> {
        let ndc_x = mouse_x / screen_w as f32 * 2.0 - 1.0;
        let ndc_y = 1.0 - mouse_y / screen_h as f32 * 2.0;
        let slot_size = SLOT_SIZE;
        let slot_h = slot_height();
        let gap = SLOT_GAP;
        let grid_left = grid_left();

        if let Some(open_storage) = self.open_storage.as_ref() {
            if !open_storage.is_read_only() {
                let container_top = 0.6;
                for i in 0..open_storage.rows() {
                    for j in 0..9 {
                        let candidate_slot = ((open_storage.rows() - 1 - i) * 9 + j) as i32;
                        let slot_x = grid_left + j as f32 * (slot_size + gap);
                        let slot_y = container_top - i as f32 * (slot_h + gap);
                        if ndc_x >= slot_x
                            && ndc_x <= slot_x + slot_size
                            && ndc_y >= slot_y
                            && ndc_y <= slot_y + slot_h
                        {
                            return Some((open_storage.clone(), candidate_slot));
                        }
                    }
                }
            }
        }
        let inv = self.inventory.as_ref()?;
        let inv_top = -0.448;
        for k in 0..4 {
            for l in 0..9 {
                let candidate_slot = ((3 - k) * 9 + l) as i32;
                let slot_x = grid_left + l as f32 * (slot_size + gap);
                let slot_y = inv_top - k as f32 * (slot_h + gap);
                if ndc_x >= slot_x
                    && ndc_x <= slot_x + slot_size
                    && ndc_y >= slot_y
                    && ndc_y <= slot_y + slot_h
                {
                    return Some((inv.grid().clone(), candidate_slot));
                }
            }
        }
        None
    }

    pub(crate) fn finalize_drag(&mut self) {
        if self.inventory.is_none() || self.drag_storage.is_none() {
            return;
        }
        let count = self.drag_slots.len();
        if count == 1 {
            let slot = self.drag_slots[0];
            if let Some(inv) = self.inventory.as_mut() {
                inv.place_held(slot);
            }
            // Одиночный слот: та же семантика PutToSlot достигается
            // ClickSlot'ом (метод сам кладёт/меняет по состоянию руки).
            self.send_inventory_op(InventoryActionPacket::click_slot(slot as u8, false));
        } else if count > 1 {
            let held_count = self
                .inventory
                .as_ref()
                .map(|inv| inv.held_count())
                .unwrap_or(0);
            let per_slot = held_count / count as i32;
            let remainder = held_count % count as i32;
            let mut drag_storage = self.drag_storage.clone().expect("drag storage");
            let drag_slots = self.drag_slots.clone();
            for (i, &slot) in drag_slots.iter().enumerate() {
                let slot_count = if per_slot != 0 {
                    per_slot + if i as i32 >= count as i32 - remainder { 1 } else { 0 }
                } else {
                    if (i as i32) < held_count as i32 { 1 } else { 0 }
                };
                if slot_count > 0 {
                    if let Some(inv) = self.inventory.as_mut() {
                        inv.place_drag(&mut drag_storage, slot, slot_count);
                    }
                    self.send_inventory_op(InventoryActionPacket::drag_place(
                        slot as u8,
                        false,
                        slot_count as i16,
                    ));
                }
            }
            self.drag_storage = Some(drag_storage);
        }
        self.is_dragging = false;
        self.drag_storage = None;
        self.drag_slots.clear();
    }

    pub(crate) fn cancel_drag(&mut self) {
        self.is_dragging = false;
        self.drag_storage = None;
        self.drag_slots.clear();
    }
}
