#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// HUD-слой Rust: шрифтовой рендерер (`TextRenderer`) и его пасс-ски.
//
// Весь интерфейс (чат, хотбар, инвентарь, меню, FPS-оверлей) рисует React в
// WebView; здесь остаётся только текст/квады, которые нужны для оверлеев
// (`hud_renderer_overlays.rs`) и текста модов (`ModRenderBackend::render_text`).

use std::cell::RefCell;
use std::sync::Arc;

pub struct HudRenderer {
    pub(crate) device: Arc<wgpu::Device>,
    pub(crate) queue: Arc<wgpu::Queue>,
    pub(crate) surface_format: wgpu::TextureFormat,

    pub(crate) text: RefCell<Option<crate::engine::TextRenderer>>,
}

impl HudRenderer {
    pub fn new(
        device: &Arc<wgpu::Device>,
        queue: &Arc<wgpu::Queue>,
        surface_format: wgpu::TextureFormat,
    ) -> Self {
        Self {
            device: device.clone(),
            queue: queue.clone(),
            surface_format,
            text: RefCell::new(None),
        }
    }

    /// Создаёт `TextRenderer` (шрифт + пайплайн глифов/квадов).
    pub fn initialize(&self) {
        *self.text.borrow_mut() = Some(crate::engine::TextRenderer::new(
            &self.device,
            &self.queue,
            self.surface_format,
        ));
    }

    /// Дорисовывает накопленные примитивы в переданный encoder:
    /// цветные квады (панели/оверлеи), затем глифы текста.
    pub fn flush(
        &self,
        _device: &Arc<wgpu::Device>,
        _queue: &Arc<wgpu::Queue>,
        encoder: &mut wgpu::CommandEncoder,
        target_view: &wgpu::TextureView,
    ) {
        if let Some(text) = self.text.borrow_mut().as_mut() {
            text.flush_quads(&self.device, &self.queue, encoder, target_view);
            text.flush_text(&self.device, &self.queue, encoder, target_view);
        }
    }

    /// Сбрасывает накопленные примитивы (начало кадра).
    pub fn clear(&self) {
        if let Some(text) = self.text.borrow_mut().as_mut() {
            text.clear();
        }
    }
}
