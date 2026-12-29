#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Перенос `Engine/HudRenderer.Hotbar.cs` — хотбар (фон слотов, изометрические
// блоки, названия/счётчики, тултип, полоса добычи), водяной оверлей и
// виньетка смерти.

use factoryzation_common::items::{BlockId, ItemId, ItemRegistry};
use factoryzation_common::world::BlockRegistry;

use super::{HudRenderer, HOTBAR_SIZE};

const SLOT_W: f32 = 0.08;
const SLOT_GAP: f32 = 0.006;

fn slot_h() -> f32 {
    SLOT_W * 8.0 / 5.0
}

impl HudRenderer {
    #[allow(clippy::too_many_arguments)]
    pub fn render_hotbar(
        &self,
        hotbar: &[BlockId],
        selected_slot: i32,
        mining_progress: f32,
        mining_time: f32,
        counts: Option<&[i32]>,
        hotbar_items: Option<&[ItemId]>,
        mouse_screen_x: f32,
        mouse_screen_y: f32,
        screen_w: u32,
        screen_h: u32,
    ) {
        let slot_w = SLOT_W;
        let slot_height = slot_h();
        let gap = SLOT_GAP;
        let total_width = HOTBAR_SIZE as f32 * slot_w + (HOTBAR_SIZE as f32 - 1.0) * gap;
        let start_x = -total_width / 2.0;
        let start_y = -0.85;

        // --- Фон слотов (pos2 + color4) ---
        {
            const VERTS_PER_SLOT: usize = 6;
            let mut bg_verts: Vec<f32> = Vec::with_capacity(HOTBAR_SIZE * VERTS_PER_SLOT * 6);
            for i in 0..HOTBAR_SIZE {
                let x = start_x + i as f32 * (slot_w + gap);
                let y = start_y;
                let (mut bg_r, mut bg_g, mut bg_b, mut bg_a) = (0.2, 0.2, 0.2, 0.7);
                if i as i32 == selected_slot {
                    bg_r = 0.9;
                    bg_g = 0.9;
                    bg_b = 0.9;
                    bg_a = 0.9;
                }
                let quad = [
                    [x, y],
                    [x + slot_w, y],
                    [x + slot_w, y + slot_height],
                    [x, y],
                    [x + slot_w, y + slot_height],
                    [x, y + slot_height],
                ];
                for p in quad {
                    bg_verts.extend_from_slice(&[p[0], p[1], bg_r as f32, bg_g as f32, bg_b as f32, bg_a as f32]);
                }
            }
            self.draw_colored_triangles(&bg_verts, 6);
        }

        // --- Изометрические блоки в слотах ---
        for (i, &block) in hotbar.iter().take(HOTBAR_SIZE).enumerate() {
            if block != BlockId::Air {
                let x = start_x + i as f32 * (slot_w + gap);
                let block_center_x = x + slot_w * 0.5;
                let block_center_y = start_y + slot_height * 0.5;
                self.render_isometric_block(block_center_x, block_center_y, slot_w, block);
            }
        }

        // --- Названия предметов ---
        if let Some(items) = hotbar_items {
            let mut text = self.text.borrow_mut();
            if let Some(text) = text.as_mut() {
                for i in 0..HOTBAR_SIZE {
                    if hotbar[i] == BlockId::Air && items[i] != ItemId::None {
                        let x = start_x + i as f32 * (slot_w + gap);
                        let name = ItemRegistry::get(items[i]).name.clone();
                        let name_scale = 0.005;
                        let width = crate::engine::text_helper::measure_width(&name, name_scale);
                        text.draw_text(
                            &name,
                            x + slot_w * 0.5 - width / 2.0,
                            start_y + slot_height * 0.5 - name_scale * 2.0,
                            name_scale,
                            0.9,
                            0.8,
                            0.3,
                        );
                    }
                }
            }
        }

        // --- Счётчики стека ---
        if let Some(counts) = counts {
            let mut text = self.text.borrow_mut();
            if let Some(text) = text.as_mut() {
                for i in 0..HOTBAR_SIZE.min(counts.len()) {
                    let has_block = hotbar[i] != BlockId::Air;
                    let has_item = hotbar_items
                        .is_some_and(|items| hotbar[i] == BlockId::Air && items[i] != ItemId::None);
                    if (has_block || has_item) && counts[i] > 1 {
                        let x = start_x + i as f32 * (slot_w + gap);
                        let count_scale = 0.006;
                        let count_text = counts[i].to_string();
                        let text_width = count_text.len() as f32 * count_scale * 4.0;
                        let text_x = x + slot_w - text_width - 0.003;
                        let text_y = start_y + slot_height * 0.35;
                        text.draw_text(&count_text, text_x, text_y, count_scale, 1.0, 1.0, 1.0);
                    }
                }
            }
        }

        // --- Тултип под курсором ---
        if mouse_screen_x >= 0.0 && mouse_screen_y >= 0.0 {
            let cursor_nx = (mouse_screen_x / screen_w as f32) * 2.0 - 1.0;
            let cursor_ny = 1.0 - (mouse_screen_y / screen_h as f32) * 2.0;
            for i in 0..HOTBAR_SIZE {
                let sx = start_x + i as f32 * (slot_w + gap);
                if cursor_nx >= sx
                    && cursor_nx <= sx + slot_w
                    && cursor_ny >= start_y
                    && cursor_ny <= start_y + slot_height
                {
                    let tooltip_name = if hotbar[i] != BlockId::Air {
                        Some(BlockRegistry::get(hotbar[i]).name.to_string())
                    } else {
                        hotbar_items
                            .filter(|items| items[i] != ItemId::None)
                            .map(|items| ItemRegistry::get(items[i]).name.clone())
                    };
                    if let Some(name) = tooltip_name {
                        let tt_scale = 0.008;
                        let tt_w =
                            crate::engine::text_helper::measure_width(&name, tt_scale) + 0.012;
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
                            text.draw_text(
                                &name,
                                tt_x + 0.006,
                                tt_y + tt_scale * 0.4,
                                tt_scale,
                                1.0,
                                1.0,
                                1.0,
                            );
                        }
                    }
                    break;
                }
            }
        }

        // --- Полоса прогресса добычи ---
        if mining_time > 0.0 && mining_progress > 0.0 {
            let bar_width = 0.12;
            let bar_height = 0.008;
            let bar_x = -bar_width / 2.0;
            let bar_y = start_y + slot_height + 0.02;
            let fill = (mining_progress / mining_time).min(1.0);

            let bg_bar: Vec<f32> = quad_verts(bar_x, bar_y, bar_width, bar_height, [
                0.1, 0.1, 0.1, 0.8,
            ]);
            self.draw_colored_triangles(&bg_bar, 6);

            let fill_bar: Vec<f32> = quad_verts(bar_x, bar_y, bar_width * fill, bar_height, [
                0.9, 0.3, 0.1, 1.0,
            ]);
            self.draw_colored_triangles(&fill_bar, 6);
        }
    }

    pub fn render_water_overlay(&self, alpha: f32) {
        if alpha <= 0.0 {
            return;
        }
        let mut text = self.text.borrow_mut();
        if let Some(text) = text.as_mut() {
            text.draw_quad(-1.0, -1.0, 2.0, 2.0, 0.15, 0.35, 0.60, alpha);
        }
    }

    pub fn render_death_vignette(&self, alpha: f32) {
        if alpha <= 0.0 {
            return;
        }
        let thickness = 0.32;
        let mut text = self.text.borrow_mut();
        let Some(text) = text.as_mut() else {
            return;
        };
        text.draw_quad(-1.0, -1.0, 2.0, thickness, 0.45, 0.0, 0.0, alpha);
        text.draw_quad(-1.0, 1.0 - thickness, 2.0, thickness, 0.45, 0.0, 0.0, alpha);
        text.draw_quad(-1.0, -1.0, thickness, 2.0, 0.45, 0.0, 0.0, alpha);
        text.draw_quad(1.0 - thickness, -1.0, thickness, 2.0, 0.45, 0.0, 0.0, alpha);
    }
}

/// 6 вершин прямоугольника: pos2 + rgba4.
fn quad_verts(x: f32, y: f32, w: f32, h: f32, color: [f32; 4]) -> Vec<f32> {
    let points = [
        [x, y],
        [x + w, y],
        [x + w, y + h],
        [x, y],
        [x + w, y + h],
        [x, y + h],
    ];
    let mut out = Vec::with_capacity(6 * 6);
    for p in points {
        out.extend_from_slice(&[p[0], p[1], color[0], color[1], color[2], color[3]]);
    }
    out
}
