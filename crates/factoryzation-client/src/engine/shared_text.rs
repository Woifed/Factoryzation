//! Разделяемая обёртка над `TextRenderer` (интерьерная мутабельность).
//! В C# `TextRenderer` — ссылочный тип: меню и редактор клонируют поле `text`
//! и рисуют через `&`-ссылки. В wgpu/Rust `draw_*` требует `&mut self`, поэтому
//! оборачиваем рендерер в `Rc<RefCell<...>>` с `&self`-методами-фасадами.

use std::cell::RefCell;
use std::rc::Rc;

use factoryzation_engine::rendering::TextRenderer;

#[derive(Clone)]
pub struct SharedText(Rc<RefCell<TextRenderer>>);

impl SharedText {
    pub fn new(renderer: TextRenderer) -> Self {
        Self(Rc::new(RefCell::new(renderer)))
    }

    pub fn draw_quad(&self, x: f32, y: f32, w: f32, h: f32, r: f32, g: f32, b: f32, a: f32) {
        self.0.borrow_mut().draw_quad(x, y, w, h, r, g, b, a);
    }

    pub fn draw_pixel(&self, x: f32, y: f32, size: f32, r: f32, g: f32, b: f32) {
        self.0.borrow_mut().draw_pixel(x, y, size, r, g, b);
    }

    pub fn set_preview_pixels(&self, pixels: &[u8]) {
        self.0.borrow_mut().set_preview_pixels(pixels);
    }

    pub fn draw_textured_quad(&self, x: f32, y: f32, w: f32, h: f32) {
        self.0.borrow_mut().draw_textured_quad(x, y, w, h);
    }

    pub fn line_height(&self, scale: f32) -> f32 {
        self.0.borrow().line_height(scale)
    }

    pub fn draw_text(
        &self,
        text: &str,
        ox: f32,
        oy: f32,
        scale: f32,
        r: f32,
        g: f32,
        b: f32,
    ) {
        self.0.borrow_mut().draw_text(text, ox, oy, scale, r, g, b);
    }

    pub fn flush(
        &self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        encoder: &mut wgpu::CommandEncoder,
        target_view: &wgpu::TextureView,
    ) {
        self.0.borrow_mut().flush(device, queue, encoder, target_view);
    }

    pub fn clear(&self) {
        self.0.borrow_mut().clear();
    }
}
