use std::cell::RefCell;
use std::collections::HashMap;
use std::sync::Arc;

use wgpu::{
    Device, Extent3d, Queue, Texture, TextureDescriptor, TextureDimension, TextureFormat,
    TextureUsages, TextureView,
};

use crate::ResourceLocator;

/// Метаданные текстуры модели (аналог `ModelTextureRegistry.ModelTextureInfo`).
#[derive(Clone, Debug, Default)]
pub struct ModelTextureInfo {
    pub name: String,
    pub file_path: Option<String>,
    pub embedded_data: Option<Vec<u8>>,
    pub width: u32,
    pub height: u32,
    pub is_external_file: bool,
}

struct LoadedTexture {
    #[allow(dead_code)]
    texture: Texture,
    view: Arc<TextureView>,
}

/// Реестр текстур моделей (bbmodel и т.п.) с ленивой загрузкой в GPU.
/// Внутренняя мутабельность позволяет делить `Arc<ModelTextureRegistry>`
/// между несколькими рендерерами (оружие, дроп, блочные модели).
pub struct ModelTextureRegistry {
    infos: RefCell<HashMap<String, ModelTextureInfo>>,
    textures: RefCell<HashMap<String, LoadedTexture>>,
}

impl Default for ModelTextureRegistry {
    fn default() -> Self {
        Self::new()
    }
}

impl ModelTextureRegistry {
    pub fn new() -> Self {
        Self {
            infos: RefCell::new(HashMap::new()),
            textures: RefCell::new(HashMap::new()),
        }
    }

    /// Регистрирует внешнюю текстуру по пути к файлу.
    pub fn register_texture(&self, name: &str, file_path: &str, width: u32, height: u32) {
        let key = normalize(name);
        let mut infos = self.infos.borrow_mut();
        if infos.contains_key(&key) {
            return;
        }
        infos.insert(
            key,
            ModelTextureInfo {
                name: name.to_string(),
                file_path: Some(file_path.to_string()),
                embedded_data: None,
                width,
                height,
                is_external_file: true,
            },
        );
    }

    /// Регистрирует встроенную текстуру (PNG-байты).
    pub fn register_texture_data(&self, name: &str, embedded_data: Vec<u8>, width: u32, height: u32) {
        let key = normalize(name);
        let mut infos = self.infos.borrow_mut();
        if infos.contains_key(&key) {
            return;
        }
        infos.insert(
            key,
            ModelTextureInfo {
                name: name.to_string(),
                file_path: None,
                embedded_data: Some(embedded_data),
                width,
                height,
                is_external_file: false,
            },
        );
    }

    /// Аналог `GetOrLoadTexture`: ленивая загрузка, fallback — 1x1 magenta.
    pub fn get_or_load_texture(
        &self,
        device: &Device,
        queue: &Queue,
        name: &str,
    ) -> Arc<TextureView> {
        let key = normalize(name);
        if let Some(t) = self.textures.borrow().get(&key) {
            return t.view.clone();
        }
        let info = self.infos.borrow().get(&key).cloned();
        let loaded = match info {
            Some(info) if info.is_external_file => {
                let path = info.file_path.unwrap_or_default();
                self.load_from_file(device, queue, &path)
            }
            Some(info) => {
                let data = info.embedded_data.unwrap_or_default();
                self.load_from_data(device, queue, &data)
            }
            None => self.create_fallback(device, queue),
        };
        let view = loaded.view.clone();
        self.textures.borrow_mut().entry(key).or_insert(loaded);
        view
    }

    pub fn get_or_load_texture_view(
        &self,
        device: &Device,
        queue: &Queue,
        name: &str,
    ) -> Arc<TextureView> {
        self.get_or_load_texture(device, queue, name)
    }

    /// Аналог `TryGetTexture`: `None`, если текстура не зарегистрирована.
    pub fn try_get_texture(
        &self,
        device: &Device,
        queue: &Queue,
        name: &str,
    ) -> Option<Arc<TextureView>> {
        let key = normalize(name);
        if let Some(t) = self.textures.borrow().get(&key) {
            return Some(t.view.clone());
        }
        let info = self.infos.borrow().get(&key)?.clone();
        let loaded = if info.is_external_file {
            let path = info.file_path.unwrap_or_default();
            self.load_from_file(device, queue, &path)
        } else {
            let data = info.embedded_data.unwrap_or_default();
            self.load_from_data(device, queue, &data)
        };
        let view = loaded.view.clone();
        Some(self.textures.borrow_mut().entry(key).or_insert(loaded).view.clone())
    }

    fn load_from_file(&self, device: &Device, queue: &Queue, file_path: &str) -> LoadedTexture {
        let full_path = ResourceLocator::resolve(file_path);
        let png = std::fs::read(&full_path)
            .unwrap_or_else(|e| panic!("ModelTextureRegistry: cannot read {:?}: {e}", full_path));
        self.upload_rgba(device, queue, &png)
    }

    fn load_from_data(&self, device: &Device, queue: &Queue, png_data: &[u8]) -> LoadedTexture {
        self.upload_rgba(device, queue, png_data)
    }

    fn upload_rgba(&self, device: &Device, queue: &Queue, png_data: &[u8]) -> LoadedTexture {
        let image = image::load_from_memory(png_data)
            .expect("ModelTextureRegistry: failed to decode image")
            .to_rgba8();
        let (width, height) = image.dimensions();

        let texture = device.create_texture(&TextureDescriptor {
            label: Some("model_texture"),
            size: Extent3d {
                width,
                height,
                depth_or_array_layers: 1,
            },
            mip_level_count: 1,
            sample_count: 1,
            dimension: TextureDimension::D2,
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
            image.as_raw(),
            wgpu::ImageDataLayout {
                offset: 0,
                bytes_per_row: Some(4 * width),
                rows_per_image: Some(height),
            },
            Extent3d {
                width,
                height,
                depth_or_array_layers: 1,
            },
        );

        let view = Arc::new(texture.create_view(&Default::default()));
        LoadedTexture { texture, view }
    }

    fn create_fallback(&self, device: &Device, queue: &Queue) -> LoadedTexture {
        let texture = device.create_texture(&TextureDescriptor {
            label: Some("model_texture_fallback"),
            size: Extent3d {
                width: 1,
                height: 1,
                depth_or_array_layers: 1,
            },
            mip_level_count: 1,
            sample_count: 1,
            dimension: TextureDimension::D2,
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
            &[255, 0, 255, 255],
            wgpu::ImageDataLayout {
                offset: 0,
                bytes_per_row: Some(4),
                rows_per_image: Some(1),
            },
            Extent3d {
                width: 1,
                height: 1,
                depth_or_array_layers: 1,
            },
        );

        let view = Arc::new(texture.create_view(&Default::default()));
        LoadedTexture { texture, view }
    }
}

fn normalize(name: &str) -> String {
    name.to_ascii_lowercase()
}
