#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Перенос `Engine/MenuUI.Widgets.cs` — базовые виджеты меню: кнопки,
// тумблеры, слайдеры, текстовые поля и текстурированный квад превью.

use super::MenuUI;

impl MenuUI {
    pub(crate) fn draw_mode_button(
        &self,
        text: &str,
        x: f32,
        y: f32,
        w: f32,
        h: f32,
        selected: bool,
        time: f32,
    ) {
        let r = if selected { 0.3 } else { 0.18 };
        let g = if selected { 0.5 } else { 0.18 };
        let b = if selected { 0.8 } else { 0.22 };
        let pulse = if selected {
            (time * 3.0).sin() * 0.02
        } else {
            0.0
        };

        let Some(text_r) = self.text.as_ref() else {
            return;
        };
        text_r.draw_quad(x, y, w, h, r * 0.7, g * 0.7, b * 0.7, 0.9);
        text_r.draw_quad(
            x + 0.003,
            y + 0.003,
            w - 0.006,
            h - 0.006,
            r + pulse,
            g + pulse,
            b + pulse,
            0.95,
        );

        let text_scale = 0.010f32;
        let text_width = crate::engine::text_helper::measure_width(text, text_scale);
        let text_x = x + (w - text_width) / 2.0;
        let text_y = y + h / 2.0 + text_r.line_height(text_scale) / 2.0;
        text_r.draw_text(text, text_x, text_y, text_scale, 1.0, 1.0, 1.0);
    }

    pub(crate) fn draw_toggle(&self, x: f32, y: f32, w: f32, h: f32, value: bool, _time: f32) {
        let bg_r = if value { 0.25 } else { 0.18 };
        let bg_g = if value { 0.55 } else { 0.18 };
        let bg_b = if value { 0.35 } else { 0.22 };
        let Some(text_r) = self.text.as_ref() else {
            return;
        };
        text_r.draw_quad(x, y, w, h, bg_r * 0.7, bg_g * 0.7, bg_b * 0.7, 0.9);
        text_r.draw_quad(
            x + 0.003,
            y + 0.003,
            w - 0.006,
            h - 0.006,
            bg_r,
            bg_g,
            bg_b,
            0.95,
        );

        let label = if value { "ON" } else { "OFF" };
        let label_scale = 0.01f32;
        let text_width = crate::engine::text_helper::measure_width(label, label_scale);
        text_r.draw_text(
            label,
            x + (w - text_width) / 2.0,
            y + h / 2.0 + text_r.line_height(label_scale) / 2.0,
            label_scale,
            1.0,
            1.0,
            1.0,
        );
    }

    pub(crate) fn draw_slider(&self, x: f32, y: f32, w: f32, h: f32, t: f32) {
        let t = t.clamp(0.0, 1.0);
        let Some(text_r) = self.text.as_ref() else {
            return;
        };
        text_r.draw_quad(x, y, w, h, 0.18, 0.18, 0.22, 1.0);
        text_r.draw_quad(x, y, w * t, h, 0.3, 0.5, 0.8, 1.0);
        text_r.draw_quad(
            x + w * t - 0.008,
            y - 0.01,
            0.016,
            h + 0.02,
            0.9,
            0.9,
            0.9,
            1.0,
        );
    }

    pub(crate) fn draw_input_field(
        &self,
        text: &str,
        x: f32,
        y: f32,
        w: f32,
        h: f32,
        focused: bool,
        current_time: f32,
    ) {
        let r = if focused { 0.3 } else { 0.2 };
        let g = if focused { 0.35 } else { 0.2 };
        let b = if focused { 0.45 } else { 0.25 };
        let Some(text_r) = self.text.as_ref() else {
            return;
        };
        text_r.draw_quad(x, y, w, h, r, g, b, 0.95);
        let caret = if focused && ((current_time * 2.0) as i32) % 2 == 0 {
            "_"
        } else {
            ""
        };
        let display = format!("{text}{caret}");
        let text_scale = 0.012f32;
        let text_y = y + h / 2.0 + text_r.line_height(text_scale) / 2.0;
        text_r.draw_text(&display, x + 0.01, text_y, text_scale, 0.95, 0.95, 0.95);
    }

    pub(crate) fn format_slider_value(index: usize, value: f32) -> String {
        match index {
            0 => format!("{value:.3}"),
            1 => format!("{value:.0}"),
            2 => {
                if value <= 0.0 {
                    "OFF".to_string()
                } else {
                    format!("{value:.1}")
                }
            }
            3 => format!("{value:.2}"),
            4 => format!("{value:.2}"),
            5 => format!("{value:.0}"),
            6 => format!("{value:.0}"),
            _ => format!("{value:.2}"),
        }
    }

    /// Текстурированный квад превью мира (menu_preview-шейдер).
    pub(crate) fn draw_textured_quad(&self, x: f32, y: f32, w: f32, h: f32) {
        if let Some(text) = self.text.as_ref() {
            text.draw_textured_quad(x, y, w, h);
        }
    }

    pub(crate) fn draw_button(
        &self,
        text: &str,
        x: f32,
        y: f32,
        w: f32,
        h: f32,
        r: f32,
        g: f32,
        b: f32,
        time: f32,
    ) {
        self.draw_button_scaled(text, x, y, w, h, r, g, b, time, 0.012);
    }

    pub(crate) fn draw_button_scaled(
        &self,
        text: &str,
        x: f32,
        y: f32,
        w: f32,
        h: f32,
        r: f32,
        g: f32,
        b: f32,
        time: f32,
        text_scale: f32,
    ) {
        let pulse = (time * 3.0).sin() * 0.02;
        let Some(text_r) = self.text.as_ref() else {
            return;
        };
        text_r.draw_quad(x, y, w, h, r * 0.7, g * 0.7, b * 0.7, 0.9);
        text_r.draw_quad(
            x + 0.005,
            y + 0.005,
            w - 0.01,
            h - 0.01,
            r + pulse,
            g + pulse,
            b + pulse,
            0.95,
        );

        let text_width = crate::engine::text_helper::measure_width(text, text_scale);
        let text_x = x + (w - text_width) / 2.0;
        let text_y = y + h / 2.0 + text_r.line_height(text_scale) / 2.0;
        text_r.draw_text(text, text_x, text_y, text_scale, 1.0, 1.0, 1.0);
    }
}
