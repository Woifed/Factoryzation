use wgpu::{
    Device, Extent3d, Texture, TextureDescriptor, TextureDimension, TextureFormat, TextureUsages,
    TextureView,
};

type Targets = (Texture, TextureView, Texture, TextureView);

/// Оффскрин-цель сцены (аналог FBO из C#) под wgpu/Vulkan.
///
/// Вместо GL-текстур + framebuffer здесь — две GPU-текстуры (`color`/`depth`)
/// и их `TextureView`. Рендер в сцену начинается через [`SceneFbo::attachments`].
///
/// Отличия от OpenGL-версии:
/// * фильтрация задаётся сэмплером, а не параметром текстуры;
/// * `BlitDepth` не нужен — глубина переживает между render-проходами через
///   `LoadOp::Load` (см. [`SceneFbo::depth_load_op`]).
pub struct SceneFbo {
    color: Texture,
    color_view: TextureView,
    depth: Texture,
    depth_view: TextureView,
    width: u32,
    height: u32,
}

fn create_targets(device: &Device, width: u32, height: u32) -> Targets {
    let size = Extent3d {
        width,
        height,
        depth_or_array_layers: 1,
    };

    // Цвет: RGBA8, линейная фильтрация (как InternalFormat.Rgba8 + Linear).
    let color = device.create_texture(&TextureDescriptor {
        label: Some("scene_fbo_color"),
        size,
        mip_level_count: 1,
        sample_count: 1,
        dimension: TextureDimension::D2,
        format: TextureFormat::Rgba8Unorm,
        usage: TextureUsages::RENDER_ATTACHMENT
            | TextureUsages::TEXTURE_BINDING
            | TextureUsages::COPY_SRC
            | TextureUsages::COPY_DST,
        view_formats: &[],
    });
    let color_view = color.create_view(&Default::default());

    // Глубина: Depth24 (аналог DepthComponent24), nearest.
    let depth = device.create_texture(&TextureDescriptor {
        label: Some("scene_fbo_depth"),
        size,
        mip_level_count: 1,
        sample_count: 1,
        dimension: TextureDimension::D2,
        format: TextureFormat::Depth32Float,
        // TEXTURE_BINDING нужен blur-пассу: он сэмплирует depth сцены.
        usage: TextureUsages::RENDER_ATTACHMENT | TextureUsages::TEXTURE_BINDING,
        view_formats: &[],
    });
    let depth_view = depth.create_view(&Default::default());

    (color, color_view, depth, depth_view)
}

impl SceneFbo {
    pub fn new(device: &Device, width: i32, height: i32) -> Self {
        let w = width.max(1) as u32;
        let h = height.max(1) as u32;
        let (color, color_view, depth, depth_view) = create_targets(device, w, h);
        Self {
            color,
            color_view,
            depth,
            depth_view,
            width: w,
            height: h,
        }
    }

    /// Аналог `Initialize(width, height)`: пересоздаёт цели под новый размер.
    pub fn initialize(&mut self, device: &Device, width: i32, height: i32) {
        let w = width.max(1) as u32;
        let h = height.max(1) as u32;
        if w == self.width && h == self.height {
            return;
        }
        let (color, color_view, depth, depth_view) = create_targets(device, w, h);
        self.color = color;
        self.color_view = color_view;
        self.depth = depth;
        self.depth_view = depth_view;
        self.width = w;
        self.height = h;
    }

    pub fn color_view(&self) -> &TextureView {
        &self.color_view
    }

    pub fn depth_view(&self) -> &TextureView {
        &self.depth_view
    }

    pub fn width(&self) -> u32 {
        self.width
    }

    pub fn height(&self) -> u32 {
        self.height
    }

    pub fn extent(&self) -> Extent3d {
        Extent3d {
            width: self.width,
            height: self.height,
            depth_or_array_layers: 1,
        }
    }

    pub fn size(&self) -> (i32, i32) {
        (self.width as i32, self.height as i32)
    }

    /// Аналог `Bind()`: (цвет, ops цвета, глубина, ops глубины) для
    /// `device.begin_render_pass` с вьюпортом `0,0,width,height`.
    pub fn attachments(
        &self,
    ) -> (
        &TextureView,
        wgpu::Operations<wgpu::Color>,
        &TextureView,
        wgpu::Operations<f32>,
    ) {
        (
            &self.color_view,
            wgpu::Operations {
                load: wgpu::LoadOp::Clear(wgpu::Color::BLACK),
                store: wgpu::StoreOp::Store,
            },
            &self.depth_view,
            wgpu::Operations {
                load: wgpu::LoadOp::Clear(1.0),
                store: wgpu::StoreOp::Store,
            },
        )
    }

    /// Аналог `Unbind()`: содержимое текстур сохраняется (StoreOp::Store),
    /// следующий проход может читать их через `TextureUsages::TEXTURE_BINDING`.
    ///
    /// Аналог `BlitDepth()`: глубина не очищается, а продолжает использоваться
    /// в следующем проходе (`LoadOp::Load`).
    pub fn depth_load_op(&self) -> wgpu::LoadOp<f32> {
        wgpu::LoadOp::Load
    }

    pub fn color_texture(&self) -> &Texture {
        &self.color
    }

    pub fn depth_texture(&self) -> &Texture {
        &self.depth
    }
}
