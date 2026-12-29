#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Перенос `Engine/MenuUI.CreateWorld.cs` — экран создания мира: превью
// генерации, выбор режима, имя/сид, слайдеры параметров и кнопки.

use factoryzation_game::content::GameMode;

use super::{create_world_layout as L, MenuUI};

const SLIDER_LABELS: [&str; 7] = [
    "FREQUENCY",
    "HEIGHT",
    "CAVES",
    "PERSISTENCE",
    "LACUNARITY",
    "SEA LEVEL",
    "OCTAVES",
];

impl MenuUI {
    pub(crate) fn render_create_world(&mut self, time: f32) {
        let header = "CREATE WORLD";
        let header_scale = 0.022f32;

        let text = self.text.clone();
        let Some(text_r) = text.as_ref() else {
            return;
        };

        let header_w = crate::engine::text_helper::measure_width(header, header_scale);
        text_r.draw_text(
            header,
            -header_w / 2.0,
            L::PANEL_TOP - 0.02,
            header_scale,
            0.9,
            0.9,
            0.9,
        );

        // Общая панель.
        text_r.draw_quad(
            L::PANEL_LEFT - 0.02,
            L::PANEL_BOTTOM - 0.02,
            (L::PANEL_RIGHT - L::PANEL_LEFT) + 0.04,
            (L::PANEL_TOP - L::PANEL_BOTTOM) + 0.04,
            0.15,
            0.15,
            0.2,
            0.8,
        );

        // --- Превью (автоматически обновляется при изменении параметров) ---
        self.update_preview_texture();

        let px = L::PREVIEW_X;
        let p_top = L::PREVIEW_TOP;
        let p_size = L::PREVIEW_SIZE;

        let preview_label = "PREVIEW";
        let pl_scale = 0.008f32;
        text_r.draw_text(
            preview_label,
            px + (p_size
                - crate::engine::text_helper::measure_width(preview_label, pl_scale))
                / 2.0,
            L::PREVIEW_LABEL_Y,
            pl_scale,
            0.5,
            0.5,
            0.6,
        );

        text_r.draw_quad(
            px - 0.005,
            p_top - p_size - 0.005,
            p_size + 0.01,
            p_size + 0.01,
            0.1,
            0.1,
            0.1,
            1.0,
        );
        // Текстура превью рисуется отдельным текстурированным квадом.
        self.draw_textured_quad(px, p_top - p_size, p_size, p_size);

        // --- Игровой режим ---
        let mode_label = "GAME MODE";
        let mode_label_scale = 0.008f32;
        text_r.draw_text(
            mode_label,
            L::SLIDER_PANEL_X,
            L::MODE_BUTTONS[0].y + L::MODE_BTN_H + 0.03,
            mode_label_scale,
            0.6,
            0.6,
            0.7,
        );

        let survival_selected = self.selected_game_mode == GameMode::Survival;
        let creative_selected = self.selected_game_mode == GameMode::Creative;
        self.draw_mode_button(
            "SURVIVAL",
            L::MODE_BUTTONS[0].x,
            L::MODE_BUTTONS[0].y,
            L::MODE_BTN_W,
            L::MODE_BTN_H,
            survival_selected,
            time,
        );
        self.draw_mode_button(
            "CREATIVE",
            L::MODE_BUTTONS[1].x,
            L::MODE_BUTTONS[1].y,
            L::MODE_BTN_W,
            L::MODE_BTN_H,
            creative_selected,
            time,
        );

        // --- Имя мира ---
        let name_label = "WORLD NAME";
        let name_label_scale = 0.008f32;
        text_r.draw_text(
            name_label,
            L::NAME_FIELD.x,
            L::NAME_FIELD.y + L::FIELD_H + 0.03,
            name_label_scale,
            0.6,
            0.6,
            0.7,
        );
        let (name_input, name_focused) = (self.name_input.clone(), self.name_focused);
        self.draw_input_field(
            &name_input,
            L::NAME_FIELD.x,
            L::NAME_FIELD.y,
            L::NAME_FIELD_W,
            L::FIELD_H,
            name_focused,
            time,
        );

        // --- Seed (поле + кнопка RND) ---
        let seed_label = "SEED";
        let seed_label_scale = 0.008f32;
        text_r.draw_text(
            seed_label,
            L::SEED_FIELD.x,
            L::SEED_FIELD.y + L::FIELD_H + 0.03,
            seed_label_scale,
            0.6,
            0.6,
            0.7,
        );
        let (seed_input, seed_focused) = (self.seed_input.clone(), self.seed_focused);
        self.draw_input_field(
            &seed_input,
            L::SEED_FIELD.x,
            L::SEED_FIELD.y,
            L::SEED_FIELD_W,
            L::FIELD_H,
            seed_focused,
            time,
        );
        self.draw_button(
            "RND",
            L::RND_BUTTON.x,
            L::RND_BUTTON.y,
            L::RND_BTN_W,
            L::FIELD_H,
            0.45,
            0.45,
            0.6,
            time,
        );

        // --- Слайдеры генерации ---
        let slider_vals = [
            self.gen_frequency(),
            self.gen_height(),
            self.gen_cave_scale,
            self.gen_persistence(),
            self.gen_lacunarity(),
            self.gen_sea_level() as f32,
            self.gen_octaves() as f32,
        ];
        let slider_mins = [
            super::SLIDER_MIN_FREQ,
            super::SLIDER_MIN_HEIGHT,
            super::SLIDER_MIN_CAVE,
            super::SLIDER_MIN_PERSISTENCE,
            super::SLIDER_MIN_LACUNARITY,
            super::SLIDER_MIN_SEA_LEVEL,
            super::SLIDER_MIN_OCTAVES,
        ];
        let slider_maxs = [
            super::SLIDER_MAX_FREQ,
            super::SLIDER_MAX_HEIGHT,
            super::SLIDER_MAX_CAVE,
            super::SLIDER_MAX_PERSISTENCE,
            super::SLIDER_MAX_LACUNARITY,
            super::SLIDER_MAX_SEA_LEVEL,
            super::SLIDER_MAX_OCTAVES,
        ];

        for i in 0..SLIDER_LABELS.len() {
            let slider_y = L::SLIDER_TOP - i as f32 * L::SLIDER_STEP;

            let label_scale = 0.008f32;
            text_r.draw_text(
                SLIDER_LABELS[i],
                L::SLIDER_PANEL_X,
                slider_y + 0.035,
                label_scale,
                0.6,
                0.6,
                0.7,
            );

            // Трек.
            text_r.draw_quad(
                L::SLIDER_TRACK_X,
                slider_y - L::SLIDER_BAR_H / 2.0,
                L::SLIDER_TRACK_W,
                L::SLIDER_BAR_H,
                0.18,
                0.18,
                0.22,
                1.0,
            );

            let mut t = (slider_vals[i] - slider_mins[i]) / (slider_maxs[i] - slider_mins[i]);
            t = t.clamp(0.0, 1.0);

            // Заполненная часть.
            text_r.draw_quad(
                L::SLIDER_TRACK_X,
                slider_y - L::SLIDER_BAR_H / 2.0,
                L::SLIDER_TRACK_W * t,
                L::SLIDER_BAR_H,
                0.3,
                0.5,
                0.8,
                1.0,
            );

            // Ручка.
            text_r.draw_quad(
                L::SLIDER_TRACK_X + L::SLIDER_TRACK_W * t - 0.008,
                slider_y - L::SLIDER_BAR_H / 2.0 - 0.009,
                0.016,
                L::SLIDER_BAR_H + 0.018,
                0.9,
                0.9,
                0.9,
                1.0,
            );

            // Значение.
            let val_text = Self::format_slider_value(i, slider_vals[i]);
            text_r.draw_text(&val_text, L::SLIDER_VALUE_X, slider_y + 0.01, 0.009, 0.8, 0.8, 0.8);
        }

        // Разделитель между левой колонкой и превью.
        text_r.draw_quad(
            0.08,
            L::PANEL_BOTTOM + 0.14,
            0.002,
            (L::PANEL_TOP - L::PANEL_BOTTOM) - 0.14,
            0.35,
            0.35,
            0.45,
            0.6,
        );

        self.draw_button(
            "BACK",
            L::BACK_BTN.x,
            L::BACK_BTN.y,
            L::BIG_BTN_W,
            L::BIG_BTN_H,
            0.4,
            0.4,
            0.5,
            time,
        );
        self.draw_button(
            "CREATE WORLD",
            L::CREATE_BTN.x,
            L::CREATE_BTN.y,
            L::CREATE_BTN_W,
            L::BIG_BTN_H,
            0.2,
            0.6,
            0.3,
            time,
        );
    }

    /// C#: `UpdatePreviewTexture` — перерисовка карты превью в текстуру.
    pub(crate) fn update_preview_texture(&mut self) {
        if self.preview_texture_dirty || self.preview.is_dirty() {
            self.preview.regenerate_if_needed();
            if let Some(text) = self.text.as_ref() {
                text.set_preview_pixels(self.preview.pixels());
            }
            self.preview_texture_dirty = false;
        }
    }
}
