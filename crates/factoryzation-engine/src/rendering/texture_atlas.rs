use wgpu::{
    Device, Extent3d, Queue, Texture, TextureDescriptor, TextureDimension, TextureFormat,
    TextureUsages, TextureView,
};

use crate::ResourceLocator;

const FALLBACK_TEXTURE: &str = "Textures/dustone.png";

/// Атлас текстур блоков (аналог `TextureAtlas` из C#).
///
/// Собирает RGBA-тайлы из файлов + сгенерированных текстур (вода/лава) в одну
/// текстуру-атлаз. Wrap = Repeat, filter = Nearest (как в GL); фильтрация
/// задаётся сэмплером потребителя. Мипы не генерируются (GL-версия звала
/// `GenerateTextureMipmap`, но при `Nearest`-фильтрации базового уровня
/// достаточно — это дешевле и быстрее на загрузке).
pub struct TextureAtlas {
    texture: Option<Texture>,
    texture_view: Option<TextureView>,
    tile_size: u32,
    columns: u32,
    rows: u32,
    /// Сырые RGBA-данные атласа (для UI/иконок в WebView).
    data: Vec<u8>,
    width: u32,
    height: u32,
}

impl Default for TextureAtlas {
    fn default() -> Self {
        Self::new()
    }
}

impl TextureAtlas {
    pub fn new() -> Self {
        Self {
            texture: None,
            texture_view: None,
            tile_size: 0,
            columns: 0,
            rows: 0,
            data: Vec::new(),
            width: 0,
            height: 0,
        }
    }

    /// Аналог `Load(gl, texturePaths, columns, generatedTextures)`.
    ///
    /// `generated` — `(data RGBA, size)` пары, добавляются после файловых
    /// тайлов (индексы `file_count + i`).
    pub fn load(
        &mut self,
        device: &Device,
        queue: &Queue,
        texture_paths: &[String],
        columns: u32,
        generated: Option<&[(Vec<u8>, u32)]>,
    ) {
        let file_count = texture_paths.len();
        let gen_count = generated.map(|g| g.len()).unwrap_or(0);
        let total_count = file_count + gen_count;

        // Декодируем файлы и запоминаем максимальный размер тайла.
        let mut images = Vec::with_capacity(file_count);
        let mut max_size: u32 = 0;
        for path in texture_paths {
            let full = find_texture_path(path);
            let image = image::load_from_memory(&std::fs::read(&full).unwrap_or_else(|e| {
                panic!("[TextureAtlas] Cannot read {:?}: {e}", full)
            }))
            .unwrap_or_else(|e| panic!("[TextureAtlas] Cannot decode {:?}: {e}", full))
            .to_rgba8();
            max_size = max_size.max(image.width()).max(image.height());
            images.push(image);
        }

        if let Some(generated) = generated {
            for (_, size) in generated {
                max_size = max_size.max(*size);
            }
        }

        self.tile_size = max_size;
        self.columns = columns;
        let rows = (total_count as u32 + columns - 1) / columns;
        self.rows = rows;

        let atlas_width = columns * self.tile_size;
        let atlas_height = rows * self.tile_size;
        let mut atlas_data = vec![0u8; (atlas_width * atlas_height * 4) as usize];

        // Файловые тайлы.
        for (i, image) in images.iter().enumerate() {
            let col = i as u32 % columns;
            let row = i as u32 / columns;
            blit_tile(
                &mut atlas_data,
                atlas_width,
                self.tile_size,
                image.as_raw(),
                image.width(),
                image.height(),
                col,
                row,
            );
        }

        // Сгенерированные тайлы (вода, лава и т.п.).
        if let Some(generated) = generated {
            for (i, (data, size)) in generated.iter().enumerate() {
                let idx = file_count + i;
                let col = idx as u32 % columns;
                let row = idx as u32 / columns;
                blit_tile(
                    &mut atlas_data,
                    atlas_width,
                    self.tile_size,
                    data,
                    *size,
                    *size,
                    col,
                    row,
                );
            }
        }

        let texture = device.create_texture(&TextureDescriptor {
            label: Some("texture_atlas"),
            size: Extent3d {
                width: atlas_width,
                height: atlas_height,
                depth_or_array_layers: 1,
            },
            mip_level_count: 1,
            sample_count: 1,
            dimension: TextureDimension::D2,
            // Не-sRGB: как в C#/OpenGL, цвета текстур и шейдеров идут в
            // поверхность без linear→sRGB преобразования.
            format: TextureFormat::Rgba8Unorm,
            usage: TextureUsages::TEXTURE_BINDING | TextureUsages::COPY_DST,
            view_formats: &[],
        });

        queue.write_texture(
            wgpu::ImageCopyTexture {
                texture: &texture,
                mip_level: 0,
                origin: wgpu::Origin3d::ZERO,
                aspect: wgpu::TextureAspect::All,
            },
            &atlas_data,
            wgpu::ImageDataLayout {
                offset: 0,
                bytes_per_row: Some(atlas_width * 4),
                rows_per_image: Some(atlas_height),
            },
            Extent3d {
                width: atlas_width,
                height: atlas_height,
                depth_or_array_layers: 1,
            },
        );

        self.texture_view = Some(texture.create_view(&Default::default()));
        self.texture = Some(texture);
        self.data = atlas_data;
        self.width = atlas_width;
        self.height = atlas_height;
    }

    /// Сырые RGBA-данные атласа (width * height * 4).
    pub fn rgba_data(&self) -> &[u8] {
        &self.data
    }

    pub fn width(&self) -> u32 {
        self.width
    }

    pub fn height(&self) -> u32 {
        self.height
    }

    pub fn texture_view(&self) -> Option<&TextureView> {
        self.texture_view.as_ref()
    }

    pub fn texture(&self) -> Option<&Texture> {
        self.texture.as_ref()
    }

    pub fn tile_size(&self) -> u32 {
        self.tile_size
    }

    pub fn columns(&self) -> u32 {
        self.columns
    }

    pub fn rows(&self) -> u32 {
        self.rows
    }

    /// UV-прямоугольник тайла `index` в атласе (для построения мешей).
    pub fn tile_uv(&self, index: u32) -> [f32; 4] {
        let col = index % self.columns.max(1);
        let row = index / self.columns.max(1);
        let inv_w = 1.0 / (self.columns.max(1) * self.tile_size.max(1)) as f32;
        let inv_h = 1.0 / (self.rows.max(1) * self.tile_size.max(1)) as f32;
        [
            col as f32 * self.tile_size as f32 * inv_w,
            row as f32 * self.tile_size as f32 * inv_h,
            (col + 1) as f32 * self.tile_size as f32 * inv_w,
            (row + 1) as f32 * self.tile_size as f32 * inv_h,
        ]
    }

    pub fn clear(&mut self) {
        self.texture = None;
        self.texture_view = None;
        self.tile_size = 0;
        self.columns = 0;
        self.rows = 0;
        self.data.clear();
        self.width = 0;
        self.height = 0;
    }
}

/// Копия прямоугольника `src_w x src_h` в ячейку `(col, row)` атласа
/// (аналог вложенных циклов `for y / for x` в C#).
fn blit_tile(
    atlas: &mut [u8],
    atlas_width: u32,
    tile_size: u32,
    src: &[u8],
    src_w: u32,
    src_h: u32,
    col: u32,
    row: u32,
) {
    let copy_w = src_w.min(tile_size);
    let copy_h = src_h.min(tile_size);
    for y in 0..copy_h {
        let src_row = (y * src_w * 4) as usize;
        let dst_y = row * tile_size + y;
        let dst_idx = ((dst_y * atlas_width + col * tile_size) * 4) as usize;
        let len = (copy_w * 4) as usize;
        atlas[dst_idx..dst_idx + len].copy_from_slice(&src[src_row..src_row + len]);
    }
}

fn find_texture_path(texture_path: &str) -> std::path::PathBuf {
    if let Some(path) = ResourceLocator::try_resolve(texture_path) {
        return path;
    }
    eprintln!("[TextureAtlas] Warning: Texture not found: {texture_path}, using fallback");
    if let Some(path) = ResourceLocator::try_resolve(FALLBACK_TEXTURE) {
        return path;
    }
    panic!("Texture not found and no fallback available: {texture_path}");
}
