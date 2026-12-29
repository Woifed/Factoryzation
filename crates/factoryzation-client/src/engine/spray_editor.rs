#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Перенос `Engine/SprayEditor.cs` — автономный редактор спрей-паттернов
// (запуск: Factoryzation.Client.exe --spray-editor). Рисование траектории
// ЛКМ, настройка shots/spread, превью рандомизации, сохранение в
// spray_patterns.json.
//
// В wgpu вместо мгновенных GL-вызовов — гипотетические draw-хелперы
// LineRenderer/TextRenderer; интеграция pass'а — на этапе ошибок.

use std::time::Instant;

use glam::Vec2;
use winit::dpi::LogicalSize;
use winit::application::ApplicationHandler;
use winit::event::{ElementState, MouseButton, WindowEvent};
use winit::event_loop::{ActiveEventLoop, EventLoop};
use winit::keyboard::{KeyCode, PhysicalKey};
use winit::window::{Window, WindowId};

use factoryzation_game::content::{SprayMath, SprayPattern, SprayPatternSet};

const WEAPONS: [&str; 2] = ["MP5", "Spear"];

const MIN_DRAW_DIST: f32 = 0.5;
const SCALE: f32 = 0.035;

pub struct SprayEditor {
    window: Option<Window>,
    width: u32,
    height: u32,

    set: SprayPatternSet,
    weapon_index: usize,

    drawing: bool,
    last_draw_point: Vec2,

    /// Снимок сохранённого паттерна (статичная зелёная линия).
    current_pattern: SprayPattern,

    time: f64,
    status: String,
    status_until: f64,

    text: Option<crate::engine::SharedText>,
    mouse_pos: Vec2,
}

impl SprayEditor {
    pub fn new() -> Self {
        Self {
            window: None,
            width: 1000,
            height: 720,
            set: SprayPatternSet::load(),
            weapon_index: 0,
            drawing: false,
            last_draw_point: Vec2::ZERO,
            current_pattern: SprayPattern::default(),
            time: 0.0,
            status: String::new(),
            status_until: 0.0,
            text: None,
            mouse_pos: Vec2::ZERO,
        }
    }

    pub fn run(self) {
        let event_loop = EventLoop::new().expect("event loop");
        let mut app = SprayApp {
            editor: self,
            last_frame: Instant::now(),
        };
        let _ = event_loop.run_app(&mut app);
    }

    fn pattern(&mut self) -> &mut SprayPattern {
        self.set.get_or_add(WEAPONS[self.weapon_index])
    }

    fn ndc_to_deg(&self, n: Vec2) -> Vec2 {
        Vec2::new(n.x / SCALE, n.y / SCALE)
    }

    fn deg_to_ndc(&self, d: Vec2) -> Vec2 {
        Vec2::new(d.x * SCALE, d.y * SCALE)
    }

    fn pixel_to_ndc(&self, pos: Vec2) -> Vec2 {
        let nx = (pos.x / self.width as f32) * 2.0 - 1.0;
        let ny = 1.0 - (pos.y / self.height as f32) * 2.0;
        Vec2::new(nx, ny)
    }

    fn on_mouse_down(&mut self) {
        let mut deg = self.ndc_to_deg(self.pixel_to_ndc(self.mouse_pos));
        deg.x = SprayMath::clamp(deg.x, -30.0, 30.0);
        deg.y = SprayMath::clamp(deg.y, -10.0, 40.0);

        // Start a fresh freehand drawing.
        self.drawing = true;
        let pattern = self.pattern();
        pattern.points.clear();
        pattern.points.push(deg);
        self.last_draw_point = deg;
    }

    fn on_mouse_up(&mut self) {
        self.drawing = false;
    }

    fn on_mouse_move(&mut self) {
        if !self.drawing {
            return;
        }
        let mut deg = self.ndc_to_deg(self.pixel_to_ndc(self.mouse_pos));
        deg.x = SprayMath::clamp(deg.x, -30.0, 30.0);
        deg.y = SprayMath::clamp(deg.y, -10.0, 40.0);

        if deg.distance(self.last_draw_point) >= MIN_DRAW_DIST {
            let pattern = self.pattern();
            pattern.points.push(deg);
            self.last_draw_point = deg;
        }
    }

    fn on_key_down(&mut self, code: KeyCode, target: &ActiveEventLoop) {
        match code {
            KeyCode::Escape => target.exit(),
            // Physical keys (layout-independent — works on RU/EN layouts).
            KeyCode::KeyS => {
                let _ = self.set.save();
                self.snapshot_current();
                self.set_status("Saved");
            }
            KeyCode::KeyL => {
                self.set = SprayPatternSet::load();
                self.snapshot_current();
                self.set_status("Loaded");
            }
            KeyCode::KeyC => {
                self.pattern().points.clear();
                self.set_status("Cleared");
            }
            KeyCode::Comma => {
                self.weapon_index =
                    (self.weapon_index + WEAPONS.len() - 1) % WEAPONS.len();
                self.snapshot_current();
            }
            KeyCode::Period => {
                self.weapon_index = (self.weapon_index + 1) % WEAPONS.len();
                self.snapshot_current();
            }
            _ => {}
        }
    }

    /// Символьный ввод: настройки shots/spread (C# KeyChar).
    pub fn on_key_char(&mut self, c: char) {
        let pattern = self.pattern();
        match c {
            '[' => pattern.shot_count = SprayMath::max(2, pattern.shot_count - 1),
            ']' => pattern.shot_count = SprayMath::min(120, pattern.shot_count + 1),
            '-' => pattern.spread = SprayMath::max(0.0, pattern.spread - 0.05),
            '=' => pattern.spread = SprayMath::min(5.0, pattern.spread + 0.05),
            _ => {}
        }
    }

    /// Capture the current weapon's pattern as the static green reference.
    fn snapshot_current(&mut self) {
        self.current_pattern = self.set.get_or_add(WEAPONS[self.weapon_index]).clone();
    }

    fn set_status(&mut self, s: &str) {
        self.status = s.to_string();
        self.status_until = self.time + 2.0;
    }

    fn on_render(&mut self, dt: f64) {
        self.time += dt;
        // TODO(этап ошибок): wgpu-кадр автономного окна (clear → grid →
        // curve → stroke → dots → hud). Сейчас — только расчёт статуса.
        let _ = (
            self.draw_grid(),
            self.draw_curve(),
            self.draw_stroke(),
            self.draw_spray_dots(),
            self.draw_hud(),
        );
    }

    fn draw_grid(&self) {
        let mut lines: Vec<Vec2> = Vec::new();
        let mut g = -30.0f32;
        while g <= 30.0 {
            let x = g * SCALE;
            lines.push(Vec2::new(x, -1.0));
            lines.push(Vec2::new(x, 1.0));
            let y = g * SCALE;
            lines.push(Vec2::new(-1.0, y));
            lines.push(Vec2::new(1.0, y));
            g += 5.0;
        }
        self.draw_lines(&lines, [0.18, 0.2, 0.28, 0.6], false);

        // Origin axes.
        self.draw_lines(
            &[
                Vec2::new(-1.0, 0.0),
                Vec2::new(1.0, 0.0),
                Vec2::new(0.0, -1.0),
                Vec2::new(0.0, 1.0),
            ],
            [0.35, 0.4, 0.55, 0.9],
            false,
        );
    }

    // Static, dim green line: the current (saved/loaded) pattern.
    fn draw_curve(&self) {
        self.draw_pattern_line(&self.current_pattern, [0.25, 0.55, 0.35, 0.45]);
    }

    // Bright white line: the pattern you are drawing/editing right now.
    fn draw_stroke(&mut self) {
        // Копия паттерна, чтобы не держать мутабельную заимствованность.
        let pattern = self.set.get_or_add(WEAPONS[self.weapon_index]).clone();
        self.draw_pattern_line(&pattern, [1.0, 1.0, 1.0, 0.9]);
    }

    fn draw_pattern_line(&self, p: &SprayPattern, color: [f32; 4]) {
        // Only draw hand-drawn polylines; skip the legacy Bézier fallback so
        // no stray line appears before a shape has been drawn.
        if !p.has_custom_shape() {
            return;
        }
        let pts: Vec<Vec2> = p.points.iter().map(|&d| self.deg_to_ndc(d)).collect();
        self.draw_lines(&pts, color, true);
    }

    /// Per-shot color: multi-stop gradient cyan → green → yellow → orange → red.
    fn shot_color(t: f32) -> (f32, f32, f32) {
        let t = SprayMath::clamp(t, 0.0, 1.0);
        let stops: [(f32, f32, f32); 5] = [
            (0.2, 0.8, 1.0),   // cyan
            (0.2, 0.9, 0.3),   // green
            (1.0, 0.95, 0.2),  // yellow
            (1.0, 0.6, 0.1),   // orange
            (1.0, 0.2, 0.2),   // red
        ];
        let scaled = t * (stops.len() as f32 - 1.0);
        let i = scaled.floor() as usize;
        if i >= stops.len() - 1 {
            return stops[stops.len() - 1];
        }
        let f = scaled - i as f32;
        let a = stops[i];
        let b = stops[i + 1];
        (
            a.0 + (b.0 - a.0) * f,
            a.1 + (b.1 - a.1) * f,
            a.2 + (b.2 - a.2) * f,
        )
    }

    fn draw_spray_dots(&mut self) {
        // Only show dots for a hand-drawn shape; no Bézier fallback.
        let pattern = self.set.get_or_add(WEAPONS[self.weapon_index]).clone();
        if !pattern.has_custom_shape() {
            return;
        }
        let n = SprayMath::max(pattern.shot_count, 2);
        for i in 0..pattern.shot_count {
            let t = i as f32 / (n - 1) as f32;
            let c = self.deg_to_ndc(pattern.sample_at(t));
            let (r, g, b) = Self::shot_color(t);
            if let Some(text) = self.text.as_ref() {
                text.draw_quad(c.x - 0.006, c.y - 0.006, 0.012, 0.012, r, g, b, 1.0);
            }
        }
    }

    fn draw_hud(&mut self) {
        let pattern = self.set.get_or_add(WEAPONS[self.weapon_index]).clone();
        let sx = 0.02f32;
        let title = format!("SPRAY PATTERN EDITOR  ({})", WEAPONS[self.weapon_index]);
        let shape = if pattern.has_custom_shape() {
            format!("{} drawn points", pattern.points.len())
        } else {
            "empty (draw a shape)".to_string()
        };
        let info = format!(
            "Shots: {}   Spread: {:.2}   Shape: {}",
            pattern.shot_count, pattern.spread, shape
        );
        let help = "White = pattern you draw   Green = current saved pattern\n\
                    [ ] shots   - = random   , . weapon   C clear\n\
                    S save   L load   Esc quit";

        let text = self.text.clone();
        let Some(text) = text.as_ref() else {
            return;
        };
        text.draw_text(&title, -0.97, 0.95, sx, 1.0, 0.9, 0.4);
        text.draw_text(&info, -0.97, 0.82, 0.011, 0.8, 0.85, 0.9);
        text.draw_text(help, -0.97, -0.95, 0.010, 0.6, 0.65, 0.7);
        if self.time < self.status_until {
            text.draw_text(&self.status, 0.0, 0.0, 0.04, 0.4, 1.0, 0.5);
        }
    }

    /// GL_LINES / GL_LINE_STRIP (line_strip = true). TODO(этап ошибок):
    /// wgpu line-list/line-strip пайплайн вместо мгновенного DrawArrays.
    fn draw_lines(&self, pts: &[Vec2], color: [f32; 4], _line_strip: bool) {
        if pts.is_empty() {
            return;
        }
        let _ = (pts, color);
    }
}

impl Default for SprayEditor {
    fn default() -> Self {
        Self::new()
    }
}

struct SprayApp {
    editor: SprayEditor,
    last_frame: Instant,
}

impl ApplicationHandler for SprayApp {
    fn resumed(&mut self, event_loop: &ActiveEventLoop) {
        if self.editor.window.is_some() {
            return;
        }
        let attrs = Window::default_attributes()
            .with_title("Spray Pattern Editor")
            .with_inner_size(LogicalSize::new(1000.0, 720.0));
        let window = event_loop.create_window(attrs).expect("window");
        self.editor.width = window.inner_size().width;
        self.editor.height = window.inner_size().height;
        self.editor.snapshot_current();
        self.editor.window = Some(window);
        self.last_frame = Instant::now();
    }

    fn window_event(&mut self, event_loop: &ActiveEventLoop, _id: WindowId, event: WindowEvent) {
        let editor = &mut self.editor;
        match event {
            WindowEvent::CloseRequested => event_loop.exit(),
            WindowEvent::Resized(size) => {
                editor.width = size.width.max(1);
                editor.height = size.height.max(1);
            }
            WindowEvent::MouseInput { state, button, .. } => {
                if button == MouseButton::Left {
                    match state {
                        ElementState::Pressed => editor.on_mouse_down(),
                        ElementState::Released => editor.on_mouse_up(),
                    }
                }
            }
            WindowEvent::CursorMoved { position, .. } => {
                editor.mouse_pos = Vec2::new(position.x as f32, position.y as f32);
                editor.on_mouse_move();
            }
            WindowEvent::KeyboardInput { event, .. } => {
                if event.state == ElementState::Pressed {
                    if let PhysicalKey::Code(code) = event.physical_key {
                        editor.on_key_down(code, event_loop);
                    }
                }
            }
            WindowEvent::RedrawRequested => {
                let now = Instant::now();
                let dt = (now - self.last_frame).as_secs_f64();
                self.last_frame = now;
                editor.on_render(dt);
                if let Some(w) = editor.window.as_ref() {
                    w.request_redraw();
                }
            }
            _ => {}
        }
    }

    fn about_to_wait(&mut self, _event_loop: &ActiveEventLoop) {
        if let Some(w) = self.editor.window.as_ref() {
            w.request_redraw();
        }
    }
}
