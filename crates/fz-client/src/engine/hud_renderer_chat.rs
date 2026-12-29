#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Перенос `Engine/HudRenderer.Chat.cs` — панель чата (история, строка ввода
// с мигающим курсором, автоподсказки команд) и оверлей FPS/позиции/времени.

use glam::Vec3;

use super::HudRenderer;
use crate::engine::ChatMessage;

impl HudRenderer {
    #[allow(clippy::too_many_arguments)]
    pub fn render_chat(
        &self,
        messages: &[ChatMessage],
        open: bool,
        input: &str,
        current_time: f32,
        cursor_pos: usize,
        suggestions: &[String],
        selected_index: usize,
    ) {
        if !open && messages.is_empty() {
            return;
        }
        if !open {
            let last = messages[messages.len() - 1].time;
            if current_time - last >= 10.0 {
                return;
            }
        }

        let sug_count = suggestions.len();

        let px = 0.006f32;
        let line_h = 6.0 * px;
        let line_gap = 2.5 * px;
        let x = -0.97f32;
        let base_y = -0.66f32;

        const MAX_LINES: usize = 12;
        let count = messages.len().min(MAX_LINES);
        let mut visible: Vec<(String, Vec3)> = Vec::with_capacity(count);
        for m in &messages[messages.len() - count..] {
            visible.push((m.text.clone(), m.color));
        }

        let total_lines = visible.len() + sug_count + if open { 1 } else { 0 };
        if total_lines == 0 {
            return;
        }

        let panel_x = -0.98f32;
        let panel_w = 1.62f32;
        let input_gap = line_h + line_gap;
        let panel_h = total_lines as f32 * (line_h + line_gap) + 0.02 + input_gap;
        let panel_bottom = base_y - line_h - 0.01;
        if let Some(text) = self.text.borrow_mut().as_mut() {
            text.draw_quad(panel_x, panel_bottom, panel_w, panel_h, 0.0, 0.0, 0.0, 0.5);

            for (k, entry) in visible.iter().enumerate() {
                let y = base_y + (sug_count + 1 + k) as f32 * (line_h + line_gap);
                text.draw_text(&entry.0, x, y, px, entry.1.x, entry.1.y, entry.1.z);
            }

            if open {
                let blink = ((current_time * 2.0) as i32) % 2 == 0;
                let cursor_pos = cursor_pos.min(input.len());
                let before = &input[..cursor_pos];
                let after = if cursor_pos < input.len() {
                    &input[cursor_pos..]
                } else {
                    ""
                };
                let prefix = format!("> {before}");
                let prefix_w = crate::engine::text_helper::measure_width(&prefix, px);
                if blink {
                    text.draw_text(&format!("{prefix}_"), x, base_y, px, 1.0, 1.0, 1.0);
                    if !after.is_empty() {
                        let after_w = crate::engine::text_helper::measure_width("_", px);
                        text.draw_text(after, x + prefix_w + after_w, base_y, px, 1.0, 1.0, 1.0);
                    }
                } else {
                    text.draw_text(&prefix, x, base_y, px, 1.0, 1.0, 1.0);
                    if !after.is_empty() {
                        text.draw_text(
                            &format!(" {after}"),
                            x + prefix_w,
                            base_y,
                            px,
                            1.0,
                            1.0,
                            1.0,
                        );
                    }
                }
            }

            if sug_count > 0 {
                let row_h = line_h + line_gap;
                let caret_x =
                    x + crate::engine::text_helper::measure_width(&format!("> {}", &input[..cursor_pos.min(input.len())]), px);
                let mut max_label_w = 0.0f32;
                let mut disp: Vec<String> = Vec::with_capacity(sug_count);
                for name in suggestions {
                    let name = name.strip_prefix('/').unwrap_or(name).to_string();
                    max_label_w = max_label_w
                        .max(crate::engine::text_helper::measure_width(&name, px));
                    disp.push(name);
                }
                let sug_w = (max_label_w + 0.02).min(0.6);
                let mut sug_x = caret_x.min(0.64 - sug_w);
                if sug_x < -0.97 {
                    sug_x = -0.97;
                }

                let bottom_anchor = base_y + input_gap + line_h * 0.5;
                let anchor_y: Vec<f32> = (0..sug_count)
                    .map(|s| bottom_anchor + (sug_count - 1 - s) as f32 * row_h)
                    .collect();

                let pad_y = 0.006f32;
                let box_top = anchor_y[0] + pad_y;
                let box_bottom = anchor_y[sug_count - 1] - line_h - pad_y;
                let sug_h = box_top - box_bottom;

                text.draw_quad(sug_x, box_bottom, sug_w, sug_h, 0.05, 0.1, 0.18, 0.85);
                for (s, label) in disp.iter().enumerate() {
                    let col: [f32; 3] = if s == selected_index {
                        [1.0, 1.0, 0.6]
                    } else {
                        [0.7, 0.85, 1.0]
                    };
                    text.draw_text(label, sug_x + 0.01, anchor_y[s], px, col[0], col[1], col[2]);
                }
            }
        }
    }

    pub fn render_fps(
        &self,
        fps: i32,
        player_pos: Vec3,
        chunk_count: i32,
        day_time: f32,
        speed: f32,
    ) {
        let px = 0.010f32;
        let line_h = 7.0 * px;
        let line_gap = 3.0 * px;
        let pad_x = 4.0 * px;
        let pad_y = 1.0 * px;

        let hours = day_time as i32;
        let minutes = ((day_time - hours as f32) * 60.0) as i32;
        let time_text = format!("TIME {hours:02}:{minutes:02}");
        let fps_text = format!("FPS {fps}");
        let pos_text = format!(
            "XYZ {:.1}  {:.1}  {:.1}",
            player_pos.x, player_pos.y, player_pos.z
        );
        let chunk_text = format!("Chunks {chunk_count}");
        let speed_text = format!("Speed {speed:.1}");
        let lines = [
            fps_text.as_str(),
            pos_text.as_str(),
            speed_text.as_str(),
            chunk_text.as_str(),
            time_text.as_str(),
        ];

        let mut text = self.text.borrow_mut();
        let Some(text) = text.as_mut() else {
            return;
        };

        let mut max_w = 0.0f32;
        for l in lines {
            max_w = max_w.max(crate::engine::text_helper::measure_width(l, px));
        }

        let panel_w = max_w + pad_x * 2.0;
        let panel_h = lines.len() as f32 * line_h + (lines.len() as f32 - 1.0) * line_gap + pad_y * 2.0;
        let panel_x = -1.0f32;
        let panel_y = 1.0 - panel_h;

        text.draw_quad(panel_x, panel_y, panel_w, panel_h, 0.0, 0.0, 0.0, 0.55);

        let text_x = panel_x + pad_x;
        let text_y = panel_y + panel_h - pad_y - line_h;

        for (line, l) in lines.iter().enumerate() {
            let lx = text_x;
            let ly = text_y - line as f32 * (line_h + line_gap);

            if line == 0 {
                text.draw_text("FPS", lx, ly, px, 0.3, 1.0, 0.3);
                let label_w = crate::engine::text_helper::measure_width("FPS", px);
                text.draw_text(&fps_text[3..], lx + label_w, ly, px, 1.0, 1.0, 1.0);
            } else if line == 4 {
                text.draw_text("TIME", lx, ly, px, 1.0, 0.9, 0.3);
                let label_w = crate::engine::text_helper::measure_width("TIME", px);
                text.draw_text(&time_text[4..], lx + label_w, ly, px, 1.0, 1.0, 1.0);
            } else if line == 2 {
                text.draw_text("Speed", lx, ly, px, 1.0, 0.6, 0.2);
                let label_w = crate::engine::text_helper::measure_width("Speed", px);
                text.draw_text(
                    &format!(": {speed:.1}"),
                    lx + label_w,
                    ly,
                    px,
                    1.0,
                    1.0,
                    1.0,
                );
            } else {
                text.draw_text(l, lx, ly, px, 1.0, 1.0, 1.0);
            }
        }
    }
}
