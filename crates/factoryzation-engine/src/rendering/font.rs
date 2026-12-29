use std::collections::HashMap;
use std::path::PathBuf;
use std::sync::{Arc, LazyLock, RwLock};

use wgpu::{
    Device, Extent3d, Queue, Texture, TextureDescriptor, TextureDimension, TextureFormat,
    TextureUsages, TextureView,
};

use super::text_helper::TextMeasurer;
use crate::ResourceLocator;

const BAKE_PIXEL_HEIGHT: i32 = 48;
const ATLAS_WIDTH: usize = 1024;
const ATLAS_HEIGHT: usize = 1024;
const PIXEL_TO_UNIT: f32 = 6.0 / BAKE_PIXEL_HEIGHT as f32;

/// Глиф в атласе шрифта (аналог `Font.Glyph`).
#[derive(Clone, Copy, Debug, Default)]
pub struct Glyph {
    pub u0: f32,
    pub v0: f32,
    pub u1: f32,
    pub v1: f32,
    pub width: f32,
    pub height: f32,
    pub x_off: f32,
    pub y_off: f32,
    pub advance: f32,
}

/// Шрифт с запечённым атласом глифов (аналог `Font` из C#).
///
/// Запекание в GL-версии шло через StbTrueTypeSharp в CPU-атлас 1024x1024 (R8),
/// здесь — через crate `stb_truetype` (тот же stb_truetype), текстура
/// `R8Unorm` c линейной фильтрацией (аналог `TextureMin/MagFilter.Linear`).
pub struct Font {
    texture: Texture,
    texture_view: TextureView,
    glyphs: HashMap<char, Glyph>,
    ascent_px: f32,
    descent_px: f32,
    fallback_advance: f32,
}

static CURRENT: LazyLock<RwLock<Option<Arc<Font>>>> = LazyLock::new(|| RwLock::new(None));

impl Font {
    pub fn new(device: &Device, queue: &Queue, font_path: &str) -> Arc<Font> {
        let font_data = std::fs::read(resolve_path(font_path))
            .unwrap_or_else(|e| panic!("Failed to read font {font_path}: {e}"));

        // Растеризуем через fontdue (stb_truetype crate умеет только контуры).
        let font = fontdue::Font::from_bytes(font_data, fontdue::FontSettings::default())
            .unwrap_or_else(|e| panic!("Failed to load font {font_path}: {e}"));

        let px = BAKE_PIXEL_HEIGHT as f32;
        let line = font.horizontal_line_metrics(px);
        let (ascent_px, descent_px) = match line {
            Some(l) => (l.ascent, l.descent),
            None => (px * 0.8, -px * 0.2),
        };

        let mut atlas = vec![0u8; ATLAS_WIDTH * ATLAS_HEIGHT];
        let (mut pen_x, mut pen_y, mut shelf_height) = (0usize, 0usize, 0usize);
        const PAD: usize = 1;

        let mut glyphs = HashMap::new();

        for cp in build_charset() {
            let (metrics, bitmap) = font.rasterize(cp, px);
            let w = metrics.width as usize;
            let h = metrics.height as usize;
            let advance = metrics.advance_width;
            let x_off = metrics.xmin as f32;
            // В y-up координатах HUD смещение вниз от базовой линии до верха
            // глифа (см. TextRenderer::draw_text: yt = baseline - y_off * rs).
            let y_off = -(metrics.ymin + metrics.height as i32) as f32;

            let mut glyph = Glyph {
                width: w as f32,
                height: h as f32,
                x_off,
                y_off,
                advance,
                ..Default::default()
            };

            if !bitmap.is_empty() && w > 0 && h > 0 {
                if pen_x + w + PAD > ATLAS_WIDTH {
                    pen_x = 0;
                    pen_y += shelf_height + PAD;
                    shelf_height = 0;
                }

                if pen_y + h <= ATLAS_HEIGHT {
                    for row in 0..h {
                        let dst = (pen_y + row) * ATLAS_WIDTH + pen_x;
                        let src = row * w;
                        atlas[dst..dst + w].copy_from_slice(&bitmap[src..src + w]);
                    }

                    glyph.u0 = pen_x as f32 / ATLAS_WIDTH as f32;
                    glyph.v0 = pen_y as f32 / ATLAS_HEIGHT as f32;
                    glyph.u1 = (pen_x + w) as f32 / ATLAS_WIDTH as f32;
                    glyph.v1 = (pen_y + h) as f32 / ATLAS_HEIGHT as f32;

                    pen_x += w + PAD;
                    shelf_height = shelf_height.max(h);
                } else {
                    glyph.width = 0.0;
                    glyph.height = 0.0;
                }
            }

            glyphs.insert(cp, glyph);
        }

        let fallback_advance = glyphs
            .get(&' ')
            .map(|g| g.advance)
            .unwrap_or(BAKE_PIXEL_HEIGHT as f32 * 0.5);

        let texture = device.create_texture(&TextureDescriptor {
            label: Some("font_atlas"),
            size: Extent3d {
                width: ATLAS_WIDTH as u32,
                height: ATLAS_HEIGHT as u32,
                depth_or_array_layers: 1,
            },
            mip_level_count: 1,
            sample_count: 1,
            dimension: TextureDimension::D2,
            format: TextureFormat::R8Unorm,
            usage: TextureUsages::TEXTURE_BINDING | TextureUsages::COPY_DST,
            view_formats: &[],
        });

        // Атлас — один канал (R8), как `PixelFormat.Red` в C#.
        queue.write_texture(
            wgpu::ImageCopyTexture {
                texture: &texture,
                mip_level: 0,
                origin: wgpu::Origin3d::ZERO,
                aspect: wgpu::TextureAspect::All,
            },
            &atlas,
            wgpu::ImageDataLayout {
                offset: 0,
                bytes_per_row: Some(ATLAS_WIDTH as u32),
                rows_per_image: Some(ATLAS_HEIGHT as u32),
            },
            Extent3d {
                width: ATLAS_WIDTH as u32,
                height: ATLAS_HEIGHT as u32,
                depth_or_array_layers: 1,
            },
        );

        let texture_view = texture.create_view(&Default::default());

        let font = Arc::new(Font {
            texture,
            texture_view,
            glyphs,
            ascent_px,
            descent_px,
            fallback_advance,
        });

        // Аналог `Current = this`.
        *CURRENT.write().unwrap() = Some(Arc::clone(&font));
        font
    }

    /// Аналог `Font.Current`.
    pub fn current() -> Option<Arc<Font>> {
        CURRENT.read().unwrap().clone()
    }

    pub fn texture_view(&self) -> &TextureView {
        &self.texture_view
    }

    pub fn texture(&self) -> &Texture {
        &self.texture
    }

    /// Аналог `TryGetGlyph(ch, out glyph)`.
    pub fn try_get_glyph(&self, ch: char) -> Option<Glyph> {
        self.glyphs.get(&ch).copied()
    }

    pub fn render_scale(&self, scale: f32) -> f32 {
        scale * PIXEL_TO_UNIT
    }

    pub fn ascent_units(&self, scale: f32) -> f32 {
        self.ascent_px * self.render_scale(scale)
    }

    pub fn descent_units(&self, scale: f32) -> f32 {
        self.descent_px * self.render_scale(scale)
    }

    pub fn line_height_units(&self, scale: f32) -> f32 {
        let rs = self.render_scale(scale);
        (self.ascent_px - self.descent_px) * rs
    }

    pub fn fallback_advance(&self) -> f32 {
        self.fallback_advance
    }

    pub fn measure(&self, text: &str, scale: f32) -> f32 {
        let rs = self.render_scale(scale);
        let mut width = 0.0f32;
        for ch in text.chars() {
            width += match self.glyphs.get(&ch) {
                Some(g) => g.advance * rs,
                None => self.fallback_advance * rs,
            };
        }
        width
    }
}

impl TextMeasurer for Font {
    fn measure(&self, text: &str, scale: f32) -> f32 {
        Font::measure(self, text, scale)
    }
}

fn build_charset() -> Vec<char> {
    let mut list = Vec::with_capacity((0x7E - 0x20 + 1) + (0x045F - 0x0400 + 1));
    for c in 0x20..=0x7E {
        list.push(char::from_u32(c).unwrap());
    }
    for c in 0x0400..=0x045F {
        list.push(char::from_u32(c).unwrap());
    }
    list
}

fn resolve_path(path: &str) -> PathBuf {
    ResourceLocator::resolve(path)
}
