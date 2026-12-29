#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Перенос `Engine/MenuUI.Pause.cs` — экран паузы и экран графических
// настроек (слайдеры/тумблеры + кнопки BACK/DEFAULTS).

use super::MenuUI;

impl MenuUI {
    pub(crate) fn render_pause_menu(&mut self, time: f32) {
        let title = "PAUSED";
        let title_scale = 0.024f32;

        if let Some(text) = self.text.as_ref() {
            text.draw_quad(-1.0, -1.0, 2.0, 2.0, 0.0, 0.0, 0.0, 0.5);
            let title_width = crate::engine::text_helper::measure_width(title, title_scale);
            text.draw_text(
                title,
                -title_width / 2.0,
                0.35 + text.line_height(title_scale) / 2.0,
                title_scale,
                0.9,
                0.9,
                0.9,
            );
        }

        self.draw_button("RESUME", -0.18, 0.06, 0.36, 0.09, 0.2, 0.6, 0.3, time);
        self.draw_button("SETTINGS", -0.18, -0.06, 0.36, 0.09, 0.4, 0.4, 0.8, time);
        self.draw_button("EXIT", -0.18, -0.18, 0.36, 0.09, 0.6, 0.2, 0.2, time);
    }

    pub(crate) fn render_settings(&mut self, time: f32) {
        let header = "GRAPHICS SETTINGS";
        let header_scale = 0.022f32;
        let panel_x = -0.4f32;
        let row_start_y = 0.55f32;
        let row_gap = 0.11f32;
        let row_h = 0.09f32;
        let slider_x = 0.12f32;
        let slider_w = 0.45f32;
        let label_scale = 0.01f32;
        let val_scale = 0.009f32;

        let text = self.text.clone();
        let Some(text_r) = text.as_ref() else {
            return;
        };

        let header_w = crate::engine::text_helper::measure_width(header, header_scale);
        text_r.draw_text(
            header,
            -header_w / 2.0,
            0.75 + text_r.line_height(header_scale) / 2.0,
            header_scale,
            0.9,
            0.9,
            0.9,
        );

        // Row 0: VSync.
        {
            let ry = row_start_y;
            text_r.draw_text(
                "VSYNC",
                panel_x + 0.04,
                ry + row_h / 2.0 + text_r.line_height(label_scale) / 2.0,
                label_scale,
                0.8,
                0.8,
                0.9,
            );
            self.draw_toggle(slider_x, ry, 0.14, row_h, self.settings.vsync, time);
        }
        // Row 1: FOV.
        {
            let ry = row_start_y - row_gap;
            text_r.draw_text(
                "FOV",
                panel_x + 0.04,
                ry + row_h / 2.0 + text_r.line_height(label_scale) / 2.0,
                label_scale,
                0.8,
                0.8,
                0.9,
            );
            self.draw_slider(
                slider_x,
                ry,
                slider_w,
                row_h,
                (self.settings.fov - 60.0) / 60.0,
            );
            let val_text = format!("{:.0}", self.settings.fov);
            text_r.draw_text(
                &val_text,
                slider_x + slider_w + 0.02,
                ry + row_h / 2.0 + text_r.line_height(val_scale) / 2.0,
                val_scale,
                0.9,
                0.9,
                0.9,
            );
        }
        // Row 2: Simulation Distance.
        {
            let ry = row_start_y - 2.0 * row_gap;
            text_r.draw_text(
                "SIM DIST.",
                panel_x + 0.04,
                ry + row_h / 2.0 + text_r.line_height(label_scale) / 2.0,
                label_scale,
                0.8,
                0.8,
                0.9,
            );
            self.draw_slider(
                slider_x,
                ry,
                slider_w,
                row_h,
                (self.settings.simulation_distance as f32 - 2.0) / 30.0,
            );
            let val_text = format!("{} chunks", self.settings.simulation_distance);
            text_r.draw_text(
                &val_text,
                slider_x + slider_w + 0.02,
                ry + row_h / 2.0 + text_r.line_height(val_scale) / 2.0,
                val_scale,
                0.9,
                0.9,
                0.9,
            );
        }
        // Row 3: Mouse Sensitivity.
        {
            let ry = row_start_y - 3.0 * row_gap;
            text_r.draw_text(
                "MOUSE SENS.",
                panel_x + 0.04,
                ry + row_h / 2.0 + text_r.line_height(label_scale) / 2.0,
                label_scale,
                0.8,
                0.8,
                0.9,
            );
            self.draw_slider(
                slider_x,
                ry,
                slider_w,
                row_h,
                (self.settings.mouse_sensitivity - 0.05) / 0.95,
            );
            let val_text = format!("{:.2}", self.settings.mouse_sensitivity);
            text_r.draw_text(
                &val_text,
                slider_x + slider_w + 0.02,
                ry + row_h / 2.0 + text_r.line_height(val_scale) / 2.0,
                val_scale,
                0.9,
                0.9,
                0.9,
            );
        }
        // Row 4: Master Volume.
        {
            let ry = row_start_y - 4.0 * row_gap;
            text_r.draw_text(
                "MASTER VOLUME",
                panel_x + 0.04,
                ry + row_h / 2.0 + text_r.line_height(label_scale) / 2.0,
                label_scale,
                0.8,
                0.8,
                0.9,
            );
            self.draw_slider(slider_x, ry, slider_w, row_h, self.settings.master_volume);
            let val_text = format!("{}%", (self.settings.master_volume * 100.0) as i32);
            text_r.draw_text(
                &val_text,
                slider_x + slider_w + 0.02,
                ry + row_h / 2.0 + text_r.line_height(val_scale) / 2.0,
                val_scale,
                0.9,
                0.9,
                0.9,
            );
        }
        // Row 5: Grass Distance.
        {
            let ry = row_start_y - 5.0 * row_gap;
            text_r.draw_text(
                "GRASS DIST.",
                panel_x + 0.04,
                ry + row_h / 2.0 + text_r.line_height(label_scale) / 2.0,
                label_scale,
                0.8,
                0.8,
                0.9,
            );
            let max_dist = 1.max(self.settings.simulation_distance) as f32;
            self.draw_slider(
                slider_x,
                ry,
                slider_w,
                row_h,
                self.settings.grass_distance as f32 / max_dist,
            );
            let val_text = if self.settings.grass_distance == 0 {
                "OFF".to_string()
            } else {
                format!("{} chunks", self.settings.grass_distance)
            };
            text_r.draw_text(
                &val_text,
                slider_x + slider_w + 0.02,
                ry + row_h / 2.0 + text_r.line_height(val_scale) / 2.0,
                val_scale,
                0.9,
                0.9,
                0.9,
            );
        }
        // Row 6: LOD Distance.
        {
            let ry = row_start_y - 6.0 * row_gap;
            text_r.draw_text(
                "LOD DIST.",
                panel_x + 0.04,
                ry + row_h / 2.0 + text_r.line_height(label_scale) / 2.0,
                label_scale,
                0.8,
                0.8,
                0.9,
            );
            self.draw_slider(
                slider_x,
                ry,
                slider_w,
                row_h,
                (self.settings.lod_distance as f32 - 2.0) / 126.0,
            );
            let val_text = format!("{} chunks", self.settings.lod_distance);
            text_r.draw_text(
                &val_text,
                slider_x + slider_w + 0.02,
                ry + row_h / 2.0 + text_r.line_height(val_scale) / 2.0,
                val_scale,
                0.9,
                0.9,
                0.9,
            );
        }
        // Row 7: World Saturation.
        {
            let ry = row_start_y - 7.0 * row_gap;
            text_r.draw_text(
                "SATURATION",
                panel_x + 0.04,
                ry + row_h / 2.0 + text_r.line_height(label_scale) / 2.0,
                label_scale,
                0.8,
                0.8,
                0.9,
            );
            self.draw_slider(
                slider_x,
                ry,
                slider_w,
                row_h,
                self.settings.world_saturation / 2.0,
            );
            let val_text = format!("{:.1}", self.settings.world_saturation);
            text_r.draw_text(
                &val_text,
                slider_x + slider_w + 0.02,
                ry + row_h / 2.0 + text_r.line_height(val_scale) / 2.0,
                val_scale,
                0.9,
                0.9,
                0.9,
            );
        }

        self.draw_button("BACK", panel_x + 0.02, -0.72, 0.2, 0.07, 0.4, 0.4, 0.5, time);
        self.draw_button(
            "DEFAULTS",
            panel_x + 0.26,
            -0.72,
            0.2,
            0.07,
            0.6,
            0.4,
            0.2,
            time,
        );
    }
}
