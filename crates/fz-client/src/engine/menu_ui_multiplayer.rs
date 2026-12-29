#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Перенос `Engine/MenuUI.Multiplayer.cs` — экран подключения к серверу
// (поля IP/порт, кнопки CONNECT/HOST, статус подключения).

use super::MenuUI;

impl MenuUI {
    pub(crate) fn render_multiplayer_connect(&mut self, time: f32) {
        let header = "MULTIPLAYER";
        let header_scale = 0.022f32;
        let label_scale = 0.009f32;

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

        text_r.draw_quad(-0.38, -0.5, 0.76, 1.0, 0.15, 0.15, 0.2, 0.8);

        text_r.draw_text(
            "IP ADDRESS",
            -0.35,
            0.16,
            label_scale,
            0.6,
            0.6,
            0.7,
        );

        let (ip, ip_focused) = (self.connect_ip.clone(), self.connect_ip_focused);
        self.draw_input_field(&ip, -0.35, 0.02, 0.7, 0.09, ip_focused, time);

        text_r.draw_text("PORT", -0.35, 0.05, label_scale, 0.6, 0.6, 0.7);

        let (port, port_focused) = (self.connect_port.clone(), self.connect_port_focused);
        self.draw_input_field(&port, -0.35, -0.09, 0.7, 0.09, port_focused, time);

        self.draw_button("CONNECT", -0.2, -0.3, 0.4, 0.09, 0.3, 0.6, 0.3, time);
        self.draw_button("HOST GAME", -0.2, -0.42, 0.4, 0.09, 0.4, 0.4, 0.7, time);

        if !self.multiplayer_status.is_empty() {
            let status_scale = 0.009f32;
            let status_w =
                crate::engine::text_helper::measure_width(&self.multiplayer_status, status_scale);
            text_r.draw_text(
                &self.multiplayer_status,
                -status_w / 2.0,
                -0.55,
                status_scale,
                0.9,
                0.7,
                0.4,
            );
        }

        self.draw_button("BACK", -0.35, -0.7, 0.25, 0.07, 0.4, 0.4, 0.5, time);
    }
}
