#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Перенос `Engine/HudRenderer.Inventory.cs` — панели инвентаря: слоты
// игрока, открытый контейнер, креатив-каталог, драг-призрак и тултипы.

use factoryzation_common::items::{BlockId, ItemId, ItemRegistry, Storage, StorageKind};
use factoryzation_common::world::BlockRegistry;

use super::HudRenderer;

const SLOT_W: f32 = 0.08;
const SLOT_GAP: f32 = 0.006;

fn slot_h() -> f32 {
    SLOT_W * 8.0 / 5.0
}

/// C#: `Inventory.GridCols` / `GridRows`.
const GRID_COLS: i32 = 9;
const GRID_ROWS: i32 = 4;

impl HudRenderer {
    #[allow(clippy::too_many_arguments)]
    pub fn render_inventory(
        &self,
        player_storage: &Storage,
        open_storage: Option<&Storage>,
        time: f32,
        open_scroll_offset: i32,
        held_block: BlockId,
        held_item: ItemId,
        held_count: i32,
        mouse_screen_x: f32,
        mouse_screen_y: f32,
        screen_w: u32,
        screen_h: u32,
        drag_storage: Option<&Storage>,
        drag_preview: Option<&std::collections::HashMap<i32, i32>>,
    ) {
        let slot_w = SLOT_W;
        let slot_height = slot_h();
        let gap = SLOT_GAP;

        // Затемняющий фон на весь экран.
        if let Some(text) = self.text.borrow_mut().as_mut() {
            text.draw_quad(-1.0, -1.0, 2.0, 2.0, 0.0, 0.0, 0.0, 0.65);
        }

        if let Some(open) = open_storage {
            if open.kind() == StorageKind::Creative {
                self.render_creative_panel(
                    open,
                    time,
                    slot_w,
                    slot_height,
                    gap,
                    open_scroll_offset,
                );
            } else {
                self.render_storage_panel(
                    open,
                    slot_w,
                    slot_height,
                    gap,
                    super::OPEN_STORAGE_TOP_Y,
                    drag_storage,
                    drag_preview,
                    held_block,
                    held_item,
                );
            }
        }

        self.render_player_panel(
            player_storage,
            slot_w,
            slot_height,
            gap,
            open_storage.is_some(),
            drag_storage,
            drag_preview,
            held_block,
            held_item,
        );

        // Держимое под курсором.
        if held_block != BlockId::Air || held_item != ItemId::None {
            let cursor_nx = (mouse_screen_x / screen_w as f32) * 2.0 - 1.0;
            let cursor_ny = 1.0 - (mouse_screen_y / screen_h as f32) * 2.0;
            let mut text = self.text.borrow_mut();
            if let Some(text) = text.as_mut() {
                if held_item != ItemId::None {
                    let name = ItemRegistry::get(held_item).name.clone();
                    let name_scale = 0.006;
                    let width = crate::engine::text_helper::measure_width(&name, name_scale);
                    text.draw_text(
                        &name,
                        cursor_nx - width / 2.0,
                        cursor_ny + 0.01,
                        name_scale,
                        1.0,
                        1.0,
                        0.5,
                    );
                } else if held_block != BlockId::Air {
                    self.render_inventory_block(cursor_nx, cursor_ny, 0.08, held_block, 1.0);
                }
                if held_count > 1 {
                    let count_text = held_count.to_string();
                    let count_scale = 0.005;
                    let tw = count_text.len() as f32 * count_scale * 4.0;
                    text.draw_text(
                        &count_text,
                        cursor_nx + 0.02 - tw,
                        cursor_ny - 0.03,
                        count_scale,
                        1.0,
                        1.0,
                        1.0,
                    );
                }
            }
        }

        // Тултип под курсором.
        {
            let cursor_nx = (mouse_screen_x / screen_w as f32) * 2.0 - 1.0;
            let cursor_ny = 1.0 - (mouse_screen_y / screen_h as f32) * 2.0;
            let grid_width = GRID_COLS as f32 * slot_w + (GRID_COLS as f32 - 1.0) * gap;
            let grid_x = -grid_width / 2.0;

            let mut tooltip_name: Option<String> = None;

            if let Some(open) = open_storage {
                if open.kind() == StorageKind::Creative {
                    let start_y =
                        super::OPEN_STORAGE_TOP_Y + open_scroll_offset as f32 * (slot_height + gap);
                    for i in 0..open.size() {
                        if !open.has_content(i) {
                            continue;
                        }
                        let col = i as i32 % GRID_COLS;
                        let row = i as i32 / GRID_COLS;
                        let x = grid_x + col as f32 * (slot_w + gap);
                        let y = start_y - row as f32 * (slot_height + gap);
                        if y < -1.1 || y > 0.9 {
                            continue;
                        }
                        if cursor_nx >= x
                            && cursor_nx <= x + slot_w
                            && cursor_ny >= y
                            && cursor_ny <= y + slot_height
                        {
                            tooltip_name = if open.is_item(i) {
                                Some(ItemRegistry::get(open.get_item(i)).name.clone())
                            } else {
                                Some(BlockRegistry::get(open.get_block(i)).name.to_string())
                            };
                            break;
                        }
                    }
                } else {
                    let start_y = super::OPEN_STORAGE_TOP_Y;
                    'outer: for row in 0..open.rows() {
                        for col in 0..GRID_COLS {
                            let slot = ((open.rows() - 1 - row) * GRID_COLS + col) as i32;
                            let x = grid_x + col as f32 * (slot_w + gap);
                            let y = start_y - row as f32 * (slot_height + gap);
                            if cursor_nx >= x
                                && cursor_nx <= x + slot_w
                                && cursor_ny >= y
                                && cursor_ny <= y + slot_height
                            {
                                if open.has_block(slot as usize) {
                                    tooltip_name = Some(
                                        BlockRegistry::get(open.get_block(slot as usize)).name.to_string(),
                                    );
                                } else if open.has_item(slot as usize) {
                                    tooltip_name = Some(
                                        ItemRegistry::get(open.get_item(slot as usize)).name.clone(),
                                    );
                                }
                                break 'outer;
                            }
                        }
                    }
                }
            }

            if tooltip_name.is_none() {
                let grid_y = -0.448;
                'player: for row in 0..GRID_ROWS {
                    for col in 0..GRID_COLS {
                        let slot = ((GRID_ROWS - 1 - row) * GRID_COLS + col) as i32;
                        let x = grid_x + col as f32 * (slot_w + gap);
                        let y = grid_y - row as f32 * (slot_height + gap);
                        if cursor_nx >= x
                            && cursor_nx <= x + slot_w
                            && cursor_ny >= y
                            && cursor_ny <= y + slot_height
                        {
                            if player_storage.has_block(slot as usize) {
                                tooltip_name =
                                    Some(BlockRegistry::get(player_storage.get_block(slot as usize)).name.to_string());
                            } else if player_storage.has_item(slot as usize) {
                                tooltip_name =
                                    Some(ItemRegistry::get(player_storage.get_item(slot as usize)).name.clone());
                            }
                            break 'player;
                        }
                    }
                }
            }

            if let Some(name) = tooltip_name {
                let tt_scale = 0.008;
                let tt_w = crate::engine::text_helper::measure_width(&name, tt_scale) + 0.012;
                let tt_h = tt_scale * 2.5;
                let mut tt_x = cursor_nx - tt_w / 2.0;
                let tt_y = cursor_ny + 0.025;
                if tt_x + tt_w > 0.98 {
                    tt_x = 0.98 - tt_w;
                }
                if tt_x < -0.98 {
                    tt_x = -0.98;
                }
                let mut text = self.text.borrow_mut();
                if let Some(text) = text.as_mut() {
                    text.draw_quad(tt_x, tt_y, tt_w, tt_h, 0.08, 0.08, 0.12, 0.92);
                    text.draw_text(&name, tt_x + 0.006, tt_y + tt_scale * 0.4, tt_scale, 1.0, 1.0, 1.0);
                }
            }
        }
    }

    #[allow(clippy::too_many_arguments)]
    fn render_player_panel(
        &self,
        storage: &Storage,
        slot_w: f32,
        slot_height: f32,
        gap: f32,
        draw_background: bool,
        drag_storage: Option<&Storage>,
        drag_preview: Option<&std::collections::HashMap<i32, i32>>,
        drag_block: BlockId,
        drag_item: ItemId,
    ) {
        let grid_width = GRID_COLS as f32 * slot_w + (GRID_COLS as f32 - 1.0) * gap;
        let grid_x = -grid_width / 2.0;
        let grid_y = -0.448;

        if draw_background {
            let pad = 0.01;
            let bg_left = grid_x - pad;
            let bg_top = grid_y + slot_height + pad;
            let bg_right = grid_x + grid_width + pad;
            let bg_bottom = grid_y - (GRID_ROWS as f32 - 1.0) * (slot_height + gap) - pad;
            if let Some(text) = self.text.borrow_mut().as_mut() {
                text.draw_quad(
                    bg_left,
                    bg_bottom,
                    bg_right - bg_left,
                    bg_top - bg_bottom,
                    0.15,
                    0.15,
                    0.2,
                    0.85,
                );
            }
        }

        for row in 0..GRID_ROWS {
            for col in 0..GRID_COLS {
                let slot = ((GRID_ROWS - 1 - row) * GRID_COLS + col) as i32;
                let x = grid_x + col as f32 * (slot_w + gap);
                let y = grid_y - row as f32 * (slot_height + gap);

                let (mut bg_r, mut bg_g, mut bg_b) = (0.22f32, 0.22f32, 0.28f32);
                if slot < super::HOTBAR_SIZE as i32 {
                    bg_r = 0.18;
                    bg_g = 0.25;
                    bg_b = 0.35;
                }

                if let Some(text) = self.text.borrow_mut().as_mut() {
                    text.draw_quad(x, y, slot_w, slot_height, bg_r, bg_g, bg_b, 0.9);
                    text.draw_quad(
                        x + 0.003,
                        y + 0.003,
                        slot_w - 0.006,
                        slot_height - 0.006,
                        bg_r + 0.06,
                        bg_g + 0.06,
                        bg_b + 0.06,
                        0.85,
                    );
                }

                let slot_usize = slot as usize;
                if storage.has_block(slot_usize) {
                    let block_cx = x + slot_w * 0.5;
                    let block_cy = y + slot_height * 0.5;
                    self.render_inventory_block(block_cx, block_cy, slot_w, storage.get_block(slot_usize), 1.0);

                    let count = storage.get_count(slot_usize);
                    if count > 1 {
                        let count_text = count.to_string();
                        let count_scale = 0.006;
                        let tw = count_text.len() as f32 * count_scale * 4.0;
                        if let Some(text) = self.text.borrow_mut().as_mut() {
                            text.draw_text(
                                &count_text,
                                x + slot_w - tw - 0.003,
                                y + slot_height * 0.35,
                                count_scale,
                                1.0,
                                1.0,
                                1.0,
                            );
                        }
                    }
                } else if storage.has_item(slot_usize) {
                    let name = ItemRegistry::get(storage.get_item(slot_usize)).name.clone();
                    let name_scale = 0.005;
                    let width = crate::engine::text_helper::measure_width(&name, name_scale);
                    if let Some(text) = self.text.borrow_mut().as_mut() {
                        text.draw_text(
                            &name,
                            x + slot_w * 0.5 - width / 2.0,
                            y + slot_height * 0.5 - name_scale * 2.0,
                            name_scale,
                            0.9,
                            0.8,
                            0.3,
                        );
                    }
                    let count = storage.get_count(slot_usize);
                    if count > 1 {
                        let count_text = count.to_string();
                        let count_scale = 0.006;
                        let tw = count_text.len() as f32 * count_scale * 4.0;
                        if let Some(text) = self.text.borrow_mut().as_mut() {
                            text.draw_text(
                                &count_text,
                                x + slot_w - tw - 0.003,
                                y + slot_height * 0.35,
                                count_scale,
                                1.0,
                                1.0,
                                1.0,
                            );
                        }
                    }
                }

                // Призрак перетаскивания (сравнение по содержимому — Storage
                // клонируется, ссылочного сравнения как в C# нет).
                if let (Some(drag_st), Some(preview)) = (drag_storage, drag_preview) {
                    let same_storage = drag_st.id() == storage.id();
                    if same_storage {
                        if let Some(&ghost_count) = preview.get(&slot) {
                            self.render_drag_ghost(
                                storage,
                                slot_usize,
                                x,
                                y,
                                slot_w,
                                slot_height,
                                drag_block,
                                drag_item,
                                ghost_count,
                            );
                        }
                    }
                }
            }
        }
    }

    #[allow(clippy::too_many_arguments)]
    fn render_storage_panel(
        &self,
        storage: &Storage,
        slot_w: f32,
        slot_height: f32,
        gap: f32,
        start_y: f32,
        drag_storage: Option<&Storage>,
        drag_preview: Option<&std::collections::HashMap<i32, i32>>,
        drag_block: BlockId,
        drag_item: ItemId,
    ) {
        let grid_width = GRID_COLS as f32 * slot_w + (GRID_COLS as f32 - 1.0) * gap;
        let grid_x = -grid_width / 2.0;

        let pad = 0.02;
        let bg_left = grid_x - pad;
        let bg_right = grid_x + grid_width + pad;
        let bg_top = start_y + slot_height + pad;
        let bg_bottom = start_y - (storage.rows() as f32 - 1.0) * (slot_height + gap) - pad;
        if let Some(text) = self.text.borrow_mut().as_mut() {
            text.draw_quad(
                bg_left,
                bg_bottom,
                bg_right - bg_left,
                bg_top - bg_bottom,
                0.15,
                0.15,
                0.2,
                0.85,
            );
        }

        for row in 0..storage.rows() {
            for col in 0..GRID_COLS {
                let slot = ((storage.rows() - 1 - row) * GRID_COLS + col) as i32;
                let x = grid_x + col as f32 * (slot_w + gap);
                let y = start_y - row as f32 * (slot_height + gap);

                let (mut bg_r, mut bg_g, mut bg_b) = (0.22f32, 0.22f32, 0.28f32);
                if storage.kind() == StorageKind::Chest {
                    bg_r = 0.3;
                    bg_g = 0.22;
                    bg_b = 0.15;
                }

                if let Some(text) = self.text.borrow_mut().as_mut() {
                    text.draw_quad(x, y, slot_w, slot_height, bg_r, bg_g, bg_b, 0.9);
                    text.draw_quad(
                        x + 0.003,
                        y + 0.003,
                        slot_w - 0.006,
                        slot_height - 0.006,
                        bg_r + 0.06,
                        bg_g + 0.06,
                        bg_b + 0.06,
                        0.85,
                    );
                }

                let slot_usize = slot as usize;
                if storage.has_block(slot_usize) {
                    let block_cx = x + slot_w * 0.5;
                    let block_cy = y + slot_height * 0.5;
                    self.render_inventory_block(block_cx, block_cy, slot_w, storage.get_block(slot_usize), 1.0);
                } else if storage.has_item(slot_usize) {
                    let name = ItemRegistry::get(storage.get_item(slot_usize)).name.clone();
                    let name_scale = 0.005;
                    let width = crate::engine::text_helper::measure_width(&name, name_scale);
                    if let Some(text) = self.text.borrow_mut().as_mut() {
                        text.draw_text(
                            &name,
                            x + slot_w * 0.5 - width / 2.0,
                            y + slot_height * 0.5 - name_scale * 2.0,
                            name_scale,
                            0.9,
                            0.8,
                            0.3,
                        );
                    }
                }

                let count = storage.get_count(slot_usize);
                if count > 1 {
                    let count_text = count.to_string();
                    let count_scale = 0.006;
                    let tw = count_text.len() as f32 * count_scale * 4.0;
                    if let Some(text) = self.text.borrow_mut().as_mut() {
                        text.draw_text(
                            &count_text,
                            x + slot_w - tw - 0.003,
                            y + slot_height * 0.35,
                            count_scale,
                            1.0,
                            1.0,
                            1.0,
                        );
                    }
                }

                if let (Some(drag_st), Some(preview)) = (drag_storage, drag_preview) {
                    if drag_st.id() == storage.id() {
                        if let Some(&ghost_count) = preview.get(&slot) {
                            self.render_drag_ghost(
                                storage,
                                slot_usize,
                                x,
                                y,
                                slot_w,
                                slot_height,
                                drag_block,
                                drag_item,
                                ghost_count,
                            );
                        }
                    }
                }
            }
        }
    }

    fn render_creative_panel(
        &self,
        storage: &Storage,
        _time: f32,
        slot_w: f32,
        slot_height: f32,
        gap: f32,
        scroll_offset: i32,
    ) {
        let grid_width = GRID_COLS as f32 * slot_w + (GRID_COLS as f32 - 1.0) * gap;
        let grid_x = -grid_width / 2.0;
        let start_y = super::OPEN_STORAGE_TOP_Y + scroll_offset as f32 * (slot_height + gap);

        let player_grid_y = -0.448;
        let pad = 0.02;
        let bg_left = grid_x - pad;
        let bg_right = grid_x + grid_width + pad;
        let bg_top = start_y + slot_height + pad;
        let bg_bottom = player_grid_y - (GRID_ROWS as f32 - 1.0) * (slot_height + gap) - pad;
        if let Some(text) = self.text.borrow_mut().as_mut() {
            text.draw_quad(
                bg_left,
                bg_bottom,
                bg_right - bg_left,
                bg_top - bg_bottom,
                0.15,
                0.15,
                0.2,
                0.85,
            );
        }

        for i in 0..storage.size() {
            if !storage.has_content(i) {
                continue;
            }
            let col = i as i32 % GRID_COLS;
            let row = i as i32 / GRID_COLS;
            let x = grid_x + col as f32 * (slot_w + gap);
            let y = start_y - row as f32 * (slot_height + gap);
            if y < -1.1 || y > 0.9 {
                continue;
            }

            let (mut bg_r, mut bg_g, mut bg_b) = (0.22f32, 0.22f32, 0.28f32);
            if storage.is_item(i) {
                bg_r = 0.28;
                bg_g = 0.22;
                bg_b = 0.18;
            }
            if let Some(text) = self.text.borrow_mut().as_mut() {
                text.draw_quad(x, y, slot_w, slot_height, bg_r, bg_g, bg_b, 0.9);
                text.draw_quad(
                    x + 0.003,
                    y + 0.003,
                    slot_w - 0.006,
                    slot_height - 0.006,
                    bg_r + 0.06,
                    bg_g + 0.06,
                    bg_b + 0.06,
                    0.85,
                );
            }

            let block_cx = x + slot_w * 0.5;
            let block_cy = y + slot_height * 0.5;

            if storage.is_item(i) {
                let name = ItemRegistry::get(storage.get_item(i)).name.clone();
                let name_scale = 0.005;
                let width = crate::engine::text_helper::measure_width(&name, name_scale);
                if let Some(text) = self.text.borrow_mut().as_mut() {
                    text.draw_text(
                        &name,
                        block_cx - width / 2.0,
                        block_cy - name_scale * 2.0,
                        name_scale,
                        0.9,
                        0.8,
                        0.3,
                    );
                }
            } else {
                self.render_inventory_block(block_cx, block_cy, slot_w, storage.get_block(i), 1.0);
            }
        }
    }

    #[allow(clippy::too_many_arguments)]
    fn render_drag_ghost(
        &self,
        storage: &Storage,
        slot: usize,
        x: f32,
        y: f32,
        slot_w: f32,
        slot_height: f32,
        block: BlockId,
        item: ItemId,
        ghost_count: i32,
    ) {
        if ghost_count <= 0 {
            if let Some(text) = self.text.borrow_mut().as_mut() {
                text.draw_quad(x, y, slot_w, slot_height, 0.95, 0.3, 0.3, 0.28);
            }
            return;
        }

        if let Some(text) = self.text.borrow_mut().as_mut() {
            text.draw_quad(
                x + 0.003,
                y + 0.003,
                slot_w - 0.006,
                slot_height - 0.006,
                0.28,
                0.28,
                0.34,
                0.9,
            );
            text.draw_quad(x, y, slot_w, slot_height, 0.35, 0.95, 0.45, 0.22);
        }

        let cx = x + slot_w * 0.5;
        let cy = y + slot_height * 0.5;

        if item != ItemId::None {
            let name = ItemRegistry::get(item).name.clone();
            let name_scale = 0.005;
            let width = crate::engine::text_helper::measure_width(&name, name_scale);
            if let Some(text) = self.text.borrow_mut().as_mut() {
                text.draw_text(
                    &name,
                    cx - width / 2.0,
                    cy - name_scale * 2.0,
                    name_scale,
                    0.8,
                    0.95,
                    0.7,
                );
            }
        } else {
            self.render_inventory_block(cx, cy, slot_w, block, 0.5);
        }

        let existing = if storage.has_content(slot)
            && storage.get_block(slot) == block
            && storage.get_item(slot) == item
        {
            storage.get_count(slot)
        } else {
            0
        };
        let total = existing + ghost_count;

        if total > 0 {
            let count_text = total.to_string();
            let count_scale = 0.006;
            let tw = count_text.len() as f32 * count_scale * 4.0;
            if let Some(text) = self.text.borrow_mut().as_mut() {
                text.draw_text(
                    &count_text,
                    x + slot_w - tw - 0.003,
                    y + slot_height * 0.35,
                    count_scale,
                    0.5,
                    1.0,
                    0.6,
                );
            }
        }
    }
}
