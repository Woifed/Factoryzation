#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Перенос `Engine/MenuUI.WorldSelect.cs` — экран выбора мира: список
// сохранений, скролл, удаление с подтверждением и обновление превью.

use super::{
    MenuUI, CONFIRM_BTN_H, CONFIRM_BTN_W, CONFIRM_BTN_Y, CONFIRM_CANCEL_BTN_X,
    CONFIRM_DEL_BTN_X, CONFIRM_PANEL_H, CONFIRM_PANEL_W, CONFIRM_PANEL_X, CONFIRM_PANEL_Y,
    WORLD_LIST_DEL_BTN_H, WORLD_LIST_DEL_BTN_W, WORLD_LIST_DEL_BTN_X, WORLD_LIST_DEL_BTN_Y_OFF,
    WORLD_LIST_MAX_VISIBLE, WORLD_LIST_ROW_H, WORLD_LIST_W, WORLD_LIST_X,
};

impl MenuUI {
    /// Обновить список сохранённых миров с диска.
    pub(crate) fn refresh_saved_worlds(&mut self) {
        self.confirm_delete_world = None;
        self.world_list_status = None;
        let mut names = factoryzation_game::content::WorldSaveManager::get_save_names();
        names.sort_by(|a, b| a.to_lowercase().cmp(&b.to_lowercase()));
        self.saved_world_names = names;
        self.world_list_scroll = 0;
    }

    /// Закрыть окно подтверждения удаления. true, если оно было открыто.
    pub fn cancel_pending_delete(&mut self) -> bool {
        if self.confirm_delete_world.is_none() {
            return false;
        }
        self.confirm_delete_world = None;
        true
    }

    pub(crate) fn confirm_delete_world(&mut self) {
        let Some(name) = self.confirm_delete_world.take() else {
            return;
        };
        if name.is_empty() {
            return;
        }

        let prev_scroll = self.world_list_scroll;
        let error: Option<String> = None;
        factoryzation_game::content::WorldSaveManager::delete_world(&name);
        self.refresh_saved_worlds();
        self.world_list_status =
            Some(error.unwrap_or_else(|| format!("DELETED: {name}")));
        self.world_list_scroll = prev_scroll.clamp(
            0,
            (self.saved_world_names.len() as i32 - WORLD_LIST_MAX_VISIBLE).max(0),
        );
    }

    fn truncate_for_width(text: &str, scale: f32, max_width: f32) -> String {
        let mut display = text.to_string();
        while display.len() > 1
            && crate::engine::text_helper::measure_width(&display, scale) > max_width
        {
            display.pop();
        }
        if display.len() < text.len() && display.len() > 2 {
            display.truncate(display.len() - 2);
            display.push_str("..");
        }
        display
    }

    pub(crate) fn get_world_list_visible_count(&self) -> usize {
        WORLD_LIST_MAX_VISIBLE
            .min(self.saved_world_names.len() as i32 - self.world_list_scroll)
            .max(0) as usize
    }

    pub(crate) fn render_world_select(&mut self, time: f32) {
        let header = "SELECT WORLD";
        let header_scale = 0.022f32;

        let text = self.text.clone();
        let Some(text_r) = text.as_ref() else {
            return;
        };

        let header_w = crate::engine::text_helper::measure_width(header, header_scale);
        text_r.draw_text(
            header,
            -header_w / 2.0,
            0.65 + text_r.line_height(header_scale) / 2.0,
            header_scale,
            0.9,
            0.9,
            0.9,
        );

        if let Some(status) = self.world_list_status.as_ref() {
            let ss = 0.009f32;
            text_r.draw_text(
                status,
                -crate::engine::text_helper::measure_width(status, ss) / 2.0,
                0.545 + text_r.line_height(ss) / 2.0,
                ss,
                1.0,
                0.7,
                0.3,
            );
        }

        // Панель списка.
        let list_x = WORLD_LIST_X;
        let list_w = WORLD_LIST_W;
        let row_h = WORLD_LIST_ROW_H;
        let panel_top = 0.52f32;
        let panel_bottom = -0.52f32;
        text_r.draw_quad(
            list_x - 0.03,
            panel_bottom,
            list_w + 0.06,
            panel_top - panel_bottom,
            0.15,
            0.15,
            0.2,
            0.8,
        );

        let visible = self.get_world_list_visible_count();
        if self.saved_world_names.is_empty() {
            let empty = "NO SAVED WORLDS - CREATE ONE!";
            let es = 0.010f32;
            text_r.draw_text(
                empty,
                -crate::engine::text_helper::measure_width(empty, es) / 2.0,
                0.05,
                es,
                0.5,
                0.5,
                0.6,
            );
        } else {
            let names = self.saved_world_names.clone();
            for i in 0..visible {
                let idx = self.world_list_scroll as usize + i;
                if idx >= names.len() {
                    break;
                }
                let name = names[idx].clone();
                let row_y = 0.45 - row_h * (i as f32 + 1.0);

                // Подложка строки.
                let pulse = (time * 3.0 + i as f32).sin() * 0.01;
                text_r.draw_quad(
                    list_x,
                    row_y,
                    list_w,
                    row_h - 0.008,
                    0.20 * 0.7,
                    0.35 * 0.7,
                    0.55 * 0.7,
                    0.9,
                );
                text_r.draw_quad(
                    list_x + 0.003,
                    row_y + 0.003,
                    list_w - 0.006,
                    row_h - 0.014,
                    0.20 + pulse,
                    0.35 + pulse,
                    0.55 + pulse,
                    0.95,
                );

                let name_scale = 0.011f32;
                let text_y =
                    row_y + (row_h - 0.008) / 2.0 + text_r.line_height(name_scale) / 2.0;
                // Обрезаем слишком длинные имена, оставляя место под кнопку DEL.
                let max_w = list_w - 0.03 - WORLD_LIST_DEL_BTN_W - 0.012;
                let display = Self::truncate_for_width(&name, name_scale, max_w);
                text_r.draw_text(&display, list_x + 0.015, text_y, name_scale, 0.95, 0.95, 0.95);

                self.draw_button_scaled(
                    "DEL",
                    WORLD_LIST_DEL_BTN_X,
                    row_y + WORLD_LIST_DEL_BTN_Y_OFF,
                    WORLD_LIST_DEL_BTN_W,
                    WORLD_LIST_DEL_BTN_H,
                    0.55,
                    0.15,
                    0.15,
                    time,
                    0.008,
                );
            }

            // Индикатор скролла.
            if self.saved_world_names.len() as i32 > WORLD_LIST_MAX_VISIBLE {
                let scroll_hint = format!(
                    "{}-{} / {}",
                    self.world_list_scroll + 1,
                    (self.world_list_scroll + WORLD_LIST_MAX_VISIBLE)
                        .min(self.saved_world_names.len() as i32),
                    self.saved_world_names.len()
                );
                let sh_scale = 0.008f32;
                text_r.draw_text(
                    &scroll_hint,
                    -crate::engine::text_helper::measure_width(&scroll_hint, sh_scale) / 2.0,
                    -0.48,
                    sh_scale,
                    0.5,
                    0.5,
                    0.6,
                );
            }
        }

        self.draw_button("BACK", -0.35, -0.7, 0.25, 0.07, 0.4, 0.4, 0.5, time);
        self.draw_button("CREATE", 0.1, -0.7, 0.25, 0.07, 0.3, 0.6, 0.3, time);

        if self.confirm_delete_world.is_some() {
            self.render_delete_confirm(time);
        }
    }

    fn render_delete_confirm(&mut self, time: f32) {
        let text = self.text.clone();
        let Some(text_r) = text.as_ref() else {
            return;
        };

        text_r.draw_quad(-1.0, -1.0, 2.0, 2.0, 0.0, 0.0, 0.0, 0.65);
        text_r.draw_quad(
            CONFIRM_PANEL_X,
            CONFIRM_PANEL_Y,
            CONFIRM_PANEL_W,
            CONFIRM_PANEL_H,
            0.15,
            0.15,
            0.2,
            0.97,
        );

        let title = "DELETE WORLD?";
        let title_scale = 0.016f32;
        text_r.draw_text(
            title,
            CONFIRM_PANEL_X
                + (CONFIRM_PANEL_W
                    - crate::engine::text_helper::measure_width(title, title_scale))
                    / 2.0,
            0.10 + text_r.line_height(title_scale) / 2.0,
            title_scale,
            0.95,
            0.95,
            0.95,
        );

        let name_scale = 0.012f32;
        let raw_name = self.confirm_delete_world.clone().unwrap_or_default();
        let name = Self::truncate_for_width(&raw_name, name_scale, CONFIRM_PANEL_W - 0.06);
        text_r.draw_text(
            &name,
            CONFIRM_PANEL_X
                + (CONFIRM_PANEL_W
                    - crate::engine::text_helper::measure_width(&name, name_scale))
                    / 2.0,
            -0.01 + text_r.line_height(name_scale) / 2.0,
            name_scale,
            1.0,
            0.7,
            0.3,
        );

        let hint = "THIS CANNOT BE UNDONE";
        let hint_scale = 0.008f32;
        text_r.draw_text(
            hint,
            CONFIRM_PANEL_X
                + (CONFIRM_PANEL_W
                    - crate::engine::text_helper::measure_width(hint, hint_scale))
                    / 2.0,
            -0.055 + text_r.line_height(hint_scale) / 2.0,
            hint_scale,
            0.5,
            0.5,
            0.6,
        );

        self.draw_button(
            "DELETE",
            CONFIRM_DEL_BTN_X,
            CONFIRM_BTN_Y,
            CONFIRM_BTN_W,
            CONFIRM_BTN_H,
            0.7,
            0.15,
            0.15,
            time,
        );
        self.draw_button(
            "CANCEL",
            CONFIRM_CANCEL_BTN_X,
            CONFIRM_BTN_Y,
            CONFIRM_BTN_W,
            CONFIRM_BTN_H,
            0.4,
            0.4,
            0.5,
            time,
        );
    }
}
