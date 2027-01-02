#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Полноэкранные HUD-оверлеи, которые остаются за Rust: водяная дымка под
// водой и виньетка смерти. Чат, хотбар, инвентарь и FPS-оверлей рисует React.

use super::HudRenderer;

impl HudRenderer {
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
