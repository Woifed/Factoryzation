#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Перенос `Engine/GLRenderer.cs` — central renderer на wgpu (вместо GL):
// instance/surface/device/queue, атлас, под-рендереры мира и HUD.
//
// Все методы — `&self` (interior mutability через RefCell), потому что
// Game хранит `Arc<GlRenderer>` и передаёт его в колбэки VoxelWorld.
//
// Кадровый API: `begin_frame() -> Option<FrameContext>` (surface texture,
// вьюхи, encoder), затем либо `clear_surface` для меню, либо `render_scene`
// + surface-pass из game_render, затем `finish_frame` (submit + present).

use std::cell::{Ref, RefCell, RefMut};
use std::collections::HashMap;
use std::sync::Arc;

use glam::{Mat4, Vec3};
use winit::window::Window;

use factoryzation_common::items::{BlockId, ItemId, Storage};
use factoryzation_common::world::{ChunkMeshData, Vector3Int};
use factoryzation_engine::rendering::blur_renderer::BlurParams;
use factoryzation_engine::rendering::{BlurRenderer, Frustum, ModelTextureRegistry, SceneFbo, TextureAtlas};

use crate::engine::{
    AfterimageRenderer, BlockHighlightRenderer, BlockPreviewRenderer, BulletHoles, ChatMessage, ChunkRenderer,
    CrosshairRenderer, DroppedItemBatchRenderer, EntityTrailEntry, FallingBlockRenderer,
    GrassRenderer, HudRenderer, ModRenderBackend, PlayerWireframeRenderer, SunRenderer, WorldShader,
};

/// C#: `GLRenderer.MaxPointLights`.
const MAX_POINT_LIGHTS: usize = 16;
/// Кулдаун rebuild травы (сек). Полный Rebuild сканирует до
/// (GrassDistance*64)^2 блоков — это даёт заметный спайк кадра.
const GRASS_REBUILD_COOLDOWN: f64 = 0.5;

/// WGSL полноэкранного пост-эффекта размытия (аналог `blur.vert`/`blur.frag`).
const BLUR_WGSL: &str = r#"
struct BlurUniforms {
    resolution: vec2<f32>,
    blur: f32,
    near: f32,
    far: f32,
    max_radius: f32,
    time: f32,
    scene_index: u32,
    depth_index: u32,
    _pad0: f32,
    _pad1: f32,
    _pad2: f32,
};

@group(0) @binding(0) var<uniform> u: BlurUniforms;
@group(0) @binding(1) var u_scene: texture_2d<f32>;
@group(0) @binding(2) var u_depth: texture_depth_2d;
@group(0) @binding(3) var u_scene_sampler: sampler;
@group(0) @binding(4) var u_depth_sampler: sampler;

struct VsOut {
    @builtin(position) pos: vec4<f32>,
    @location(0) uv: vec2<f32>,
};

@vertex
fn vs_main(@builtin(vertex_index) vi: u32) -> VsOut {
    let x = f32((vi << 1u) & 2u) * 2.0 - 1.0;
    let y = f32(vi & 2u) * 2.0 - 1.0;
    var out: VsOut;
    out.pos = vec4<f32>(x, y, 0.0, 1.0);
    // GL-style uv (y вверх), как в blur.vert.
    out.uv = vec2<f32>((x + 1.0) * 0.5, (y + 1.0) * 0.5);
    return out;
}

fn linear_depth(uv_gl: vec2<f32>) -> f32 {
    // Текстура сцены в wgpu имеет origin сверху, поэтому v перевёрнут.
    let coord = vec2<f32>(uv_gl.x, 1.0 - uv_gl.y);
    let z = textureSampleLevel(u_depth, u_depth_sampler, coord, 0.0);
    // wgpu depth в [0,1] (GL NDC z = 2*z - 1) -> та же линейная глубина.
    return (u.near * u.far) / (u.far - z * (u.far - u.near));
}

@fragment
fn fs_main(in: VsOut) -> @location(0) vec4<f32> {
    let uv = in.uv;
    let base_coord = vec2<f32>(uv.x, 1.0 - uv.y);

    let depth = linear_depth(uv);
    let dn = clamp(depth / u.far, 0.0, 1.0);

    // Distant objects are blurred progressively more; near objects stay sharp.
    let amt = smoothstep(0.06, 1.0, dn) * u.blur;

    // Animate the haze so it never looks frozen: the radius breathes and the
    // whole blur kernel slowly churns with the passing rain.
    let boil = sin(u.time * 2.3 + uv.x * 38.0 + uv.y * 21.0) * 0.5 + 0.5;
    let radius = amt * u.max_radius * (0.75 + 0.5 * boil);

    if (radius < 0.5) {
        return textureSampleLevel(u_scene, u_scene_sampler, base_coord, 0.0);
    }

    let jitter = vec2<f32>(
        sin(u.time * 1.3 + uv.y * 30.0),
        cos(u.time * 1.7 + uv.x * 27.0),
    ) * 0.35;

    var sum = textureSampleLevel(u_scene, u_scene_sampler, base_coord, 0.0).rgb;
    var total = 1.0;

    for (var i = 0; i < 3; i = i + 1) {
        let fi = f32(i);
        let r = radius * ((fi + 1.0) / 3.0);
        let segs = 8 + i * 4;
        // Each ring rotates at its own speed so the pattern keeps shifting.
        let base_ang = u.time * (0.5 + fi * 0.27);
        for (var j = 0; j < 24; j = j + 1) {
            if (j >= segs) {
                break;
            }
            let a = base_ang + (f32(j) / f32(segs)) * 6.2831853;
            let dir = vec2<f32>(cos(a), sin(a)) * r + jitter * r;
            let off = dir / u.resolution;
            // GL uv y вверх -> координата текстуры wgpu y вниз.
            let sample_coord = vec2<f32>(base_coord.x + off.x, base_coord.y - off.y);
            sum = sum + textureSampleLevel(u_scene, u_scene_sampler, sample_coord, 0.0).rgb;
            total = total + 1.0;
        }
    }

    return vec4<f32>(sum / total, 1.0);
}
"#;

/// Всё, что нужно для записи одного кадра: acquired surface texture,
/// его view, depth-view surface-pass'а и общий CommandEncoder.
pub struct FrameContext {
    pub surface_texture: wgpu::SurfaceTexture,
    pub view: wgpu::TextureView,
    pub depth_view: wgpu::TextureView,
    pub encoder: wgpu::CommandEncoder,
}

pub struct GlRenderer {
    device: Arc<wgpu::Device>,
    queue: Arc<wgpu::Queue>,
    surface: wgpu::Surface<'static>,
    surface_config: RefCell<wgpu::SurfaceConfiguration>,
    surface_format: wgpu::TextureFormat,

    clear_color: RefCell<[f64; 4]>,

    world_shader: WorldShader,
    world_opaque_pipeline: wgpu::RenderPipeline,
    world_transparent_pipeline: wgpu::RenderPipeline,
    world_surface_opaque_pipeline: wgpu::RenderPipeline,
    atlas_bind_group: wgpu::BindGroup,
    crystal_bind_group: wgpu::BindGroup,

    chunk_renderer: RefCell<ChunkRenderer>,
    falling_block_renderer: RefCell<FallingBlockRenderer>,
    dropped_item_batch_renderer: RefCell<DroppedItemBatchRenderer>,
    crosshair_renderer: RefCell<CrosshairRenderer>,
    block_highlight_renderer: RefCell<BlockHighlightRenderer>,
    block_preview_renderer: RefCell<BlockPreviewRenderer>,
    player_renderer: RefCell<PlayerWireframeRenderer>,
    sun_renderer: RefCell<SunRenderer>,
    afterimage_renderer: RefCell<AfterimageRenderer>,
    blur_renderer: RefCell<BlurRenderer>,
    hud_renderer: RefCell<HudRenderer>,
    grass_renderer: RefCell<GrassRenderer>,

    scene_fbo: RefCell<SceneFbo>,
    atlas: RefCell<TextureAtlas>,
    frustum: RefCell<Frustum>,
    texture_registry: RefCell<Option<Arc<ModelTextureRegistry>>>,

    /// Отдельная текстура кристалла (Textures/crystal.png, 32×32). Не лежит
    /// в атласе: TextureAtlas берёт tileSize = max по всем текстурам, и файл
    /// 32×32 раздувал бы тайлы всех блоков 16×16 до 32×32.
    crystal_texture: RefCell<Option<Arc<wgpu::TextureView>>>,

    wireframe_mode: RefCell<bool>,
    grass_distance: RefCell<i32>,
    last_grass_rebuild_time: RefCell<f64>,
    last_grass_chunk_x: RefCell<i32>,
    last_grass_chunk_z: RefCell<i32>,
    last_grass_block_x: RefCell<i32>,
    last_grass_block_z: RefCell<i32>,
    grass_frustum_version: RefCell<u64>,
    world_saturation: RefCell<f32>,
    camera_pos: RefCell<Vec3>,

    point_light_pos_data: RefCell<Vec<f32>>,
    point_light_color_data: RefCell<Vec<f32>>,
    point_light_radius_data: RefCell<Vec<f32>>,
    point_light_count: RefCell<usize>,

    hole_pos_data: RefCell<Vec<f32>>,
    hole_normal_data: RefCell<Vec<f32>>,
    hole_age_data: RefCell<Vec<f32>>,

    /// GPU-бэкенд рендера модов (очередь `ModGraphics` → wgpu).
    mod_render: RefCell<ModRenderBackend>,
}

fn vertex_layout() -> wgpu::VertexBufferLayout<'static> {
    wgpu::VertexBufferLayout {
        array_stride: factoryzation_common::world::vertex::STRIDE as u64,
        step_mode: wgpu::VertexStepMode::Vertex,
        attributes: &[
            wgpu::VertexAttribute {
                format: wgpu::VertexFormat::Float32x3,
                offset: 0,
                shader_location: 0,
            },
            wgpu::VertexAttribute {
                format: wgpu::VertexFormat::Float32x3,
                offset: 12,
                shader_location: 1,
            },
            wgpu::VertexAttribute {
                format: wgpu::VertexFormat::Float32x3,
                offset: 24,
                shader_location: 2,
            },
            wgpu::VertexAttribute {
                format: wgpu::VertexFormat::Float32,
                offset: 36,
                shader_location: 3,
            },
            wgpu::VertexAttribute {
                format: wgpu::VertexFormat::Float32x2,
                offset: 40,
                shader_location: 4,
            },
            wgpu::VertexAttribute {
                format: wgpu::VertexFormat::Float32x2,
                offset: 48,
                shader_location: 5,
            },
        ],
    }
}

impl GlRenderer {
    fn create_world_pipeline(
        device: &wgpu::Device,
        module: &wgpu::ShaderModule,
        uniform_layout: &wgpu::BindGroupLayout,
        texture_layout: &wgpu::BindGroupLayout,
        format: wgpu::TextureFormat,
        blend: Option<wgpu::BlendState>,
        depth_write: bool,
        label: &str,
    ) -> wgpu::RenderPipeline {
        let pipeline_layout = device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some(label),
            bind_group_layouts: &[uniform_layout, texture_layout],
            push_constant_ranges: &[],
        });
        device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
            label: Some(label),
            layout: Some(&pipeline_layout),
            vertex: wgpu::VertexState {
                module,
                entry_point: "vs_main",
                compilation_options: Default::default(),
                buffers: &[vertex_layout()],
            },
            fragment: Some(wgpu::FragmentState {
                module,
                entry_point: "fs_main",
                compilation_options: Default::default(),
                targets: &[Some(wgpu::ColorTargetState {
                    format,
                    blend,
                    write_mask: wgpu::ColorWrites::ALL,
                })],
            }),
            primitive: wgpu::PrimitiveState {
                topology: wgpu::PrimitiveTopology::TriangleList,
                polygon_mode: wgpu::PolygonMode::Fill,
                // C#: glEnable(CullFace), glCullFace(Back), glFrontFace(Ccw).
                cull_mode: Some(wgpu::Face::Back),
                front_face: wgpu::FrontFace::Ccw,
                ..Default::default()
            },
            depth_stencil: Some(wgpu::DepthStencilState {
                format: wgpu::TextureFormat::Depth32Float,
                depth_write_enabled: depth_write,
                depth_compare: wgpu::CompareFunction::LessEqual,
                stencil: wgpu::StencilState::default(),
                bias: wgpu::DepthBiasState::default(),
            }),
            multisample: wgpu::MultisampleState::default(),
            multiview: None,
        })
    }

    /// C#: `Initialize(GL gl)`. В wgpu создаёт instance/surface/device и
    /// все под-рендереры.
    pub fn new(window: Arc<Window>) -> Result<Self, String> {
        let size = window.inner_size();
        let init_width = size.width.max(1);
        let init_height = size.height.max(1);

        let instance = wgpu::Instance::default();
        let surface = instance
            .create_surface(window)
            .map_err(|e| format!("surface: {e}"))?;
        let (adapter, device, queue) = pollster::block_on(async {
            let adapter = instance
                .request_adapter(&wgpu::RequestAdapterOptions {
                    power_preference: wgpu::PowerPreference::HighPerformance,
                    compatible_surface: Some(&surface),
                    force_fallback_adapter: false,
                })
                .await
                .ok_or("no suitable GPU adapter")?;
            let limits = wgpu::Limits::default();
            let (device, queue) = adapter
                .request_device(
                    &wgpu::DeviceDescriptor {
                        label: Some("factoryzation device"),
                        required_features: wgpu::Features::empty(),
                        required_limits: limits,
                    },
                    None,
                )
                .await
                .map_err(|e| format!("device: {e}"))?;
            Ok::<(wgpu::Adapter, wgpu::Device, wgpu::Queue), String>((adapter, device, queue))
        })?;
        let caps = surface.get_capabilities(&adapter);
        // C#-рендер (OpenGL без FRAMEBUFFER_SRGB) пишет sRGB-значения в
        // не-sRGB кадровый буфер напрямую. Если выбрать sRGB-формат поверхности,
        // wgpu дополнительно кодирует linear→sRGB и вся картинка (фон, UI,
        // цвета) светлеет/вымывается — берём linear/UNORM-формат.
        let surface_format = caps
            .formats
            .iter()
            .copied()
            .find(|f| !f.is_srgb())
            .or_else(|| caps.formats.first().copied())
            .ok_or("surface has no formats")?;
        let surface_config = wgpu::SurfaceConfiguration {
            usage: wgpu::TextureUsages::RENDER_ATTACHMENT,
            format: surface_format,
            width: init_width,
            height: init_height,
            present_mode: caps
                .present_modes
                .iter()
                .copied()
                .find(|m| *m == wgpu::PresentMode::AutoVsync)
                .unwrap_or(wgpu::PresentMode::Fifo),
            desired_maximum_frame_latency: 2,
            alpha_mode: caps
                .alpha_modes
                .first()
                .copied()
                .unwrap_or(wgpu::CompositeAlphaMode::Auto),
            view_formats: vec![],
        };
        surface.configure(&device, &surface_config);

        let device = Arc::new(device);
        let queue = Arc::new(queue);

        let world_shader = WorldShader::new(&device);
        // Как в C# TextureAtlas: Wrap = Repeat, фильтрация Nearest (пиксельные
        // текстуры блоков; Linear размывал тайлы 16x16).
        let world_sampler = device.create_sampler(&wgpu::SamplerDescriptor {
            label: Some("world sampler"),
            address_mode_u: wgpu::AddressMode::Repeat,
            address_mode_v: wgpu::AddressMode::Repeat,
            address_mode_w: wgpu::AddressMode::Repeat,
            mag_filter: wgpu::FilterMode::Nearest,
            min_filter: wgpu::FilterMode::Nearest,
            mipmap_filter: wgpu::FilterMode::Nearest,
            ..Default::default()
        });

        let world_opaque_pipeline = Self::create_world_pipeline(
            &device,
            world_shader.module(),
            world_shader.bind_group_layout(),
            world_shader.texture_bind_group_layout(),
            wgpu::TextureFormat::Rgba8Unorm,
            None,
            true,
            "world opaque pipeline",
        );
        let world_transparent_pipeline = Self::create_world_pipeline(
            &device,
            world_shader.module(),
            world_shader.bind_group_layout(),
            world_shader.texture_bind_group_layout(),
            wgpu::TextureFormat::Rgba8Unorm,
            Some(wgpu::BlendState::ALPHA_BLENDING),
            false,
            "world transparent pipeline",
        );
        let world_surface_opaque_pipeline = Self::create_world_pipeline(
            &device,
            world_shader.module(),
            world_shader.bind_group_layout(),
            world_shader.texture_bind_group_layout(),
            surface_format,
            Some(wgpu::BlendState::ALPHA_BLENDING),
            true,
            "world surface opaque pipeline",
        );

        let chunk_renderer = ChunkRenderer::new(&device, &queue);
        let falling_block_renderer = FallingBlockRenderer::new(&device, &queue);
        let texture_registry = Arc::new(ModelTextureRegistry::new());
        let dropped_item_batch_renderer = DroppedItemBatchRenderer::new(&device, &queue);
        let crosshair_renderer = CrosshairRenderer::new(&device, &queue, surface_format);
        let block_highlight_renderer = BlockHighlightRenderer::new(&device, &queue, surface_format);
        let block_preview_renderer = BlockPreviewRenderer::new(
            &device,
            surface_format,
            world_shader.texture_bind_group_layout(),
        );
        let player_renderer = PlayerWireframeRenderer::new(&device, &queue, surface_format);
        let sun_renderer = SunRenderer::new(&device, &queue, wgpu::TextureFormat::Rgba8Unorm);
        let afterimage_renderer = AfterimageRenderer::new(&device, &queue, surface_format);
        let blur_module = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("blur shader"),
            source: wgpu::ShaderSource::Wgsl(BLUR_WGSL.into()),
        });
        let blur_renderer = BlurRenderer::new(&device, surface_format, &blur_module);
        let scene_fbo = SceneFbo::new(&device, init_width as i32, init_height as i32);
        let grass_renderer = GrassRenderer::new(&device, &queue, wgpu::TextureFormat::Rgba8Unorm);
        let mut atlas = TextureAtlas::new();
        let hud_renderer = HudRenderer::new(&device, &queue, surface_format);

        // Геометрия кристалла (bbmodel → чанковый меш). Текстура модели —
        // регистрируется через ModelTextureRegistry.
        crate::engine::CrystalBlockBaker::bake_geometry(&texture_registry);

        // Сгенерированные текстуры воды/лавы добавляются в атлас.
        let water_data = factoryzation_engine::rendering::WaterTexture::generate(16);
        let lava_data = factoryzation_engine::rendering::LavaTexture::generate(16);
        let texture_paths = factoryzation_common::world::AtlasConfig::texture_paths();
        atlas.load(
            &device,
            &queue,
            &texture_paths,
            3,
            Some(&[(water_data, 16), (lava_data, 16)]),
        );
        factoryzation_common::world::AtlasConfig::configure(atlas.columns() as i32, atlas.rows() as i32);

        // Register crystal texture via registry (loaded from file).
        let crystal_texture = texture_registry.get_or_load_texture_view(&device, &queue, "crystal");

        let atlas_view = atlas
            .texture_view()
            .ok_or("atlas texture was not created")?;
        let atlas_bind_group = world_shader.make_texture_bind_group(
            &device,
            atlas_view,
            &*crystal_texture,
            &world_sampler,
        );
        let crystal_bind_group = world_shader.make_texture_bind_group(
            &device,
            atlas_view,
            &*crystal_texture,
            &world_sampler,
        );

        hud_renderer.initialize(&atlas, &*crystal_texture);

        // Рендер модов создаётся вместе с устройством (очередь команд
        // живёт отдельно и заполняется до появления рендера).
        let mod_render = ModRenderBackend::new(&device, surface_format);

        Ok(Self {
            device,
            queue,
            surface,
            surface_config: RefCell::new(surface_config),
            surface_format,
            clear_color: RefCell::new([0.0, 0.0, 0.0, 1.0]),
            world_shader,
            world_opaque_pipeline,
            world_transparent_pipeline,
            world_surface_opaque_pipeline,
            atlas_bind_group,
            crystal_bind_group,
            chunk_renderer: RefCell::new(chunk_renderer),
            falling_block_renderer: RefCell::new(falling_block_renderer),
            dropped_item_batch_renderer: RefCell::new(dropped_item_batch_renderer),
            crosshair_renderer: RefCell::new(crosshair_renderer),
            block_highlight_renderer: RefCell::new(block_highlight_renderer),
            block_preview_renderer: RefCell::new(block_preview_renderer),
            player_renderer: RefCell::new(player_renderer),
            sun_renderer: RefCell::new(sun_renderer),
            afterimage_renderer: RefCell::new(afterimage_renderer),
            blur_renderer: RefCell::new(blur_renderer),
            hud_renderer: RefCell::new(hud_renderer),
            grass_renderer: RefCell::new(grass_renderer),
            scene_fbo: RefCell::new(scene_fbo),
            atlas: RefCell::new(atlas),
            frustum: RefCell::new(Frustum::default()),
            texture_registry: RefCell::new(Some(texture_registry)),
            crystal_texture: RefCell::new(Some(crystal_texture)),
            wireframe_mode: RefCell::new(false),
            grass_distance: RefCell::new(0),
            last_grass_rebuild_time: RefCell::new(0.0),
            last_grass_chunk_x: RefCell::new(i32::MIN),
            last_grass_chunk_z: RefCell::new(i32::MIN),
            last_grass_block_x: RefCell::new(i32::MIN),
            last_grass_block_z: RefCell::new(i32::MIN),
            grass_frustum_version: RefCell::new(0),
            world_saturation: RefCell::new(1.4),
            camera_pos: RefCell::new(Vec3::ZERO),
            point_light_pos_data: RefCell::new(vec![0.0; MAX_POINT_LIGHTS * 3]),
            point_light_color_data: RefCell::new(vec![0.0; MAX_POINT_LIGHTS * 3]),
            point_light_radius_data: RefCell::new(vec![0.0; MAX_POINT_LIGHTS]),
            point_light_count: RefCell::new(0),
            hole_pos_data: RefCell::new(vec![0.0; BulletHoles::MAX * 3]),
            hole_normal_data: RefCell::new(vec![0.0; BulletHoles::MAX * 3]),
            hole_age_data: RefCell::new(vec![0.0; BulletHoles::MAX]),
            mod_render: RefCell::new(mod_render),
        })
    }

    // ===================== Доступ к контексту =====================

    pub fn device(&self) -> &Arc<wgpu::Device> {
        &self.device
    }

    pub fn queue(&self) -> &Arc<wgpu::Queue> {
        &self.queue
    }

    pub fn surface_format(&self) -> wgpu::TextureFormat {
        self.surface_format
    }

    /// Текущий размер поверхности (пиксели) — вьюпорт для рендера модов.
    pub fn surface_size(&self) -> (u32, u32) {
        let config = self.surface_config.borrow();
        (config.width, config.height)
    }

    // ===================== Рендер модов =====================

    /// GPU-бэкенд рендера модов (подготовка кадра и отрисовка).
    pub(crate) fn mod_render(&self) -> std::cell::Ref<'_, ModRenderBackend> {
        self.mod_render.borrow()
    }

    pub(crate) fn mod_render_mut(&self) -> std::cell::RefMut<'_, ModRenderBackend> {
        self.mod_render.borrow_mut()
    }

    /// Доступ к шрифтовому рендереру HUD (текст модов идёт после `hud_flush`).
    pub(crate) fn with_hud_text<R>(
        &self,
        f: impl FnOnce(&mut crate::engine::TextRenderer) -> R,
    ) -> Option<R> {
        let hud = self.hud_renderer.borrow();
        let mut text = hud.text.borrow_mut();
        text.as_mut().map(f)
    }

    pub fn texture_registry(&self) -> Option<Arc<ModelTextureRegistry>> {
        self.texture_registry.borrow().clone()
    }

    pub fn crystal_texture(&self) -> Option<Arc<wgpu::TextureView>> {
        self.crystal_texture.borrow().clone()
    }

    pub fn atlas_columns(&self) -> i32 {
        self.atlas.borrow().columns() as i32
    }

    pub fn atlas_rows(&self) -> i32 {
        self.atlas.borrow().rows() as i32
    }

    /// PNG-кодия атласа + метаданные тайлов для WebView-UI.
    pub fn atlas_png(&self) -> Option<(Vec<u8>, u32, u32, u32)> {
        let atlas = self.atlas.borrow();
        let w = atlas.width();
        let h = atlas.height();
        let data = atlas.rgba_data();
        if w == 0 || h == 0 || data.len() < (w * h * 4) as usize {
            return None;
        }
        let img = image::RgbaImage::from_raw(w, h, data.to_vec())?;
        let mut png = std::io::Cursor::new(Vec::new());
        img.write_to(&mut png, image::ImageFormat::Png).ok()?;
        Some((png.into_inner(), atlas.tile_size(), atlas.columns(), atlas.rows()))
    }

    pub(crate) fn world_shader(&self) -> &WorldShader {
        &self.world_shader
    }

    pub(crate) fn atlas_bind_group(&self) -> &wgpu::BindGroup {
        &self.atlas_bind_group
    }

    pub(crate) fn crystal_bind_group(&self) -> &wgpu::BindGroup {
        &self.crystal_bind_group
    }

    pub(crate) fn world_surface_opaque_pipeline(&self) -> &wgpu::RenderPipeline {
        &self.world_surface_opaque_pipeline
    }

    pub(crate) fn falling_block_renderer(&self) -> RefMut<'_, FallingBlockRenderer> {
        self.falling_block_renderer.borrow_mut()
    }

    pub(crate) fn dropped_item_batch_renderer(&self) -> RefMut<'_, DroppedItemBatchRenderer> {
        self.dropped_item_batch_renderer.borrow_mut()
    }

    pub(crate) fn crosshair_renderer(&self) -> Ref<'_, CrosshairRenderer> {
        self.crosshair_renderer.borrow()
    }

    pub(crate) fn block_highlight_renderer(&self) -> RefMut<'_, BlockHighlightRenderer> {
        self.block_highlight_renderer.borrow_mut()
    }

    pub(crate) fn block_preview_renderer(&self) -> RefMut<'_, BlockPreviewRenderer> {
        self.block_preview_renderer.borrow_mut()
    }

    pub(crate) fn upload_block_preview(&self, mesh: &ChunkMeshData, origin: Vec3) {
        self.block_preview_renderer
            .borrow_mut()
            .upload(&self.queue, mesh, origin);
    }

    pub(crate) fn clear_block_preview(&self) {
        self.block_preview_renderer.borrow_mut().clear();
    }

    pub(crate) fn player_renderer(&self) -> Ref<'_, PlayerWireframeRenderer> {
        self.player_renderer.borrow()
    }

    pub(crate) fn afterimage_renderer(&self) -> Ref<'_, AfterimageRenderer> {
        self.afterimage_renderer.borrow()
    }

    // ===================== Кадр =====================

    pub fn begin_frame(&self) -> Option<FrameContext> {
        let mut surface_texture = match self.surface.get_current_texture() {
            Ok(tex) => tex,
            Err(wgpu::SurfaceError::Lost | wgpu::SurfaceError::Outdated) => {
                let config = self.surface_config.borrow().clone();
                self.surface.configure(&self.device, &config);
                match self.surface.get_current_texture() {
                    Ok(tex) => tex,
                    Err(_) => return None,
                }
            }
            Err(_) => return None,
        };

        let view = surface_texture
            .texture
            .create_view(&wgpu::TextureViewDescriptor::default());
        let depth_view = self
            .scene_fbo
            .borrow()
            .depth_texture()
            .create_view(&wgpu::TextureViewDescriptor::default());
        let encoder = self
            .device
            .create_command_encoder(&wgpu::CommandEncoderDescriptor {
                label: Some("frame encoder"),
            });

        Some(FrameContext {
            surface_texture,
            view,
            depth_view,
            encoder,
        })
    }

    pub fn clear_surface(&self, frame: &mut FrameContext) {
        let _pass = frame.encoder.begin_render_pass(&wgpu::RenderPassDescriptor {
            label: Some("clear surface"),
            color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                view: &frame.view,
                resolve_target: None,
                ops: wgpu::Operations {
                    load: wgpu::LoadOp::Clear(wgpu::Color {
                        r: 0.12,
                        g: 0.12,
                        b: 0.18,
                        a: 1.0,
                    }),
                    store: wgpu::StoreOp::Store,
                },
            })],
            depth_stencil_attachment: None,
            timestamp_writes: None,
            occlusion_query_set: None,
        });
    }

    pub fn finish_frame(&self, frame: FrameContext) {
        let FrameContext {
            surface_texture,
            encoder,
            ..
        } = frame;
        self.queue.submit(Some(encoder.finish()));
        surface_texture.present();
    }

    // ===================== Состояние =====================

    pub fn set_clear_color(&self, r: f32, g: f32, b: f32) {
        *self.clear_color.borrow_mut() = [r as f64, g as f64, b as f64, 1.0];
    }

    pub fn clear(&self) {
        self.hud_renderer.borrow().clear();
    }

    pub fn set_wireframe_mode(&self, enabled: bool) {
        *self.wireframe_mode.borrow_mut() = enabled;
    }

    pub fn set_grass_distance(&self, distance: i32) {
        *self.grass_distance.borrow_mut() = distance;
    }

    pub fn grass_distance(&self) -> i32 {
        *self.grass_distance.borrow()
    }

    pub fn set_world_saturation(&self, saturation: f32) {
        *self.world_saturation.borrow_mut() = saturation;
    }

    pub fn world_saturation(&self) -> f32 {
        *self.world_saturation.borrow()
    }

    pub fn resize(&self, width: u32, height: u32) {
        let w = width.max(1);
        let h = height.max(1);
        {
            let mut config = self.surface_config.borrow_mut();
            if config.width != w || config.height != h {
                config.width = w;
                config.height = h;
                self.surface.configure(&self.device, &config);
            }
        }
        self.scene_fbo
            .borrow_mut()
            .initialize(&self.device, w as i32, h as i32);
    }

    pub fn set_point_lights(&self, positions: &[Vec3], radii: &[f32], colors: &[Vec3]) {
        let count = positions.len().min(colors.len()).min(MAX_POINT_LIGHTS);
        {
            let mut pos_data = self.point_light_pos_data.borrow_mut();
            let mut color_data = self.point_light_color_data.borrow_mut();
            let mut radius_data = self.point_light_radius_data.borrow_mut();
            for i in 0..count {
                pos_data[i * 3] = positions[i].x;
                pos_data[i * 3 + 1] = positions[i].y;
                pos_data[i * 3 + 2] = positions[i].z;
                color_data[i * 3] = colors[i].x;
                color_data[i * 3 + 1] = colors[i].y;
                color_data[i * 3 + 2] = colors[i].z;
                radius_data[i] = radii[i];
            }
            *self.point_light_count.borrow_mut() = count;
        }
    }

    // ===================== Чанковые меши =====================

    pub fn upload_chunk_mesh(&self, coord: Vector3Int, mesh: &ChunkMeshData) {
        self.chunk_renderer.borrow_mut().upload_chunk_mesh(coord, mesh);
    }

    pub fn destroy_chunk_buffer(&self, coord: Vector3Int) {
        self.chunk_renderer.borrow_mut().destroy_chunk_buffer(coord);
    }

    /// Полный сброс всех GPU-мешей (например, после смены клиентского
    /// пространства обфускации). И LOD-0, и LOD>0 буферы — все они висят в
    /// старых координатах.
    pub fn destroy_all_chunk_buffers(&self) {
        let coords: Vec<Vector3Int> = {
            let renderer = self.chunk_renderer.borrow();
            renderer.get_all_coords()
        };
        let mut renderer = self.chunk_renderer.borrow_mut();
        for coord in coords {
            renderer.destroy_chunk_buffer(coord);
        }
    }

    /// Радиус отрисовки чанков (в чанках). Чанки дальше него не рисуются
    /// даже если их GPU-буфер остался в кэше после движения игрока.
    pub fn set_chunk_render_radius(&self, radius: i32) {
        self.chunk_renderer.borrow_mut().set_render_chunk_radius(radius);
    }

    // ===================== Трава =====================

    pub fn update_grass_trail(
        &self,
        entities: &[EntityTrailEntry],
        player_pos: Vec3,
        dt: f32,
    ) {
        if self.grass_distance() <= 0 {
            return;
        }
        self.grass_renderer.borrow_mut().update_trail(entities, player_pos, dt);
    }

    /// Трава перестраивается инкрементально: только когда игрок пересёк
    /// границу чанка (32 блока) или сменился фрустум.
    #[allow(clippy::too_many_arguments)]
    pub fn rebuild_grass(
        &self,
        get_world_block: impl FnMut(i32, i32, i32) -> BlockId,
        current_time: f64,
        center_x: i32,
        center_z: i32,
        camera_pos: Vec3,
    ) {
        if self.grass_distance() <= 0 {
            return;
        }
        if current_time - *self.last_grass_rebuild_time.borrow() < GRASS_REBUILD_COOLDOWN {
            return;
        }
        let chunk_x = center_x >> 5; // 32 = chunk size
        let chunk_z = center_z >> 5;
        if chunk_x == *self.last_grass_chunk_x.borrow()
            && chunk_z == *self.last_grass_chunk_z.borrow()
        {
            return;
        }
        *self.last_grass_chunk_x.borrow_mut() = chunk_x;
        *self.last_grass_chunk_z.borrow_mut() = chunk_z;
        *self.last_grass_block_x.borrow_mut() = center_x;
        *self.last_grass_block_z.borrow_mut() = center_z;
        *self.last_grass_rebuild_time.borrow_mut() = current_time;
        let distance = self.grass_distance() * 32;
        let frustum = self.frustum.borrow().clone();
        self.grass_renderer.borrow_mut().rebuild(
            get_world_block,
            center_x,
            center_z,
            distance,
            &frustum,
            camera_pos,
        );
    }

    // ===================== Кадр мира =====================

    #[allow(clippy::too_many_arguments)]
    pub fn render_scene(
        &self,
        frame: &mut FrameContext,
        view: Mat4,
        projection: Mat4,
        light_dir: Vec3,
        atmosphere_color: Vec3,
        atmosphere_distance: f32,
        time: f32,
        ambient: f32,
        diffuse: f32,
        sky_color: Vec3,
        sunset_color: Vec3,
        zenith_color: Vec3,
        render_sun: bool,
        rain_blur: f32,
        player_pos: Vec3,
        fog_density: f32,
        fog_color: Vec3,
        fog_start: f32,
    ) {
        let inv_view = view.inverse();
        *self.camera_pos.borrow_mut() = inv_view.w_axis.truncate();
        let camera_pos = *self.camera_pos.borrow();

        // Uniform-батч кадра: view/proj, свет, атмосфера, камера, время,
        // освещение, прозрачность/насыщенность/туман и дыры.
        self.world_shader.write_frame_uniforms(
            &self.queue,
            view,
            projection,
            light_dir,
            atmosphere_color,
            atmosphere_distance,
            camera_pos,
            time,
            true,
            ambient,
            diffuse,
            rain_blur,
            *self.point_light_count.borrow(),
            &self.point_light_pos_data.borrow(),
            &self.point_light_radius_data.borrow(),
            &self.point_light_color_data.borrow(),
        );
        self.world_shader.write_fog_saturation(
            &self.queue,
            fog_density,
            fog_color,
            fog_start,
            self.world_saturation(),
        );
        {
            let hole_count = BulletHoles::count();
            if hole_count > 0 {
                let mut pos_data = self.hole_pos_data.borrow_mut();
                let mut normal_data = self.hole_normal_data.borrow_mut();
                let mut age_data = self.hole_age_data.borrow_mut();
                BulletHoles::copy_to(&mut pos_data, &mut normal_data, &mut age_data);
                let holes: Vec<_> = (0..hole_count)
                    .map(|i| crate::engine::world_shader::HoleData {
                        pos: Vec3::new(pos_data[i * 3], pos_data[i * 3 + 1], pos_data[i * 3 + 2]),
                        normal: Vec3::new(
                            normal_data[i * 3],
                            normal_data[i * 3 + 1],
                            normal_data[i * 3 + 2],
                        ),
                        age: age_data[i],
                    })
                    .collect();
                self.world_shader.write_holes(&self.queue, &holes);
            } else {
                self.world_shader.write_holes(&self.queue, &[]);
            }
        }

        let view_proj = projection * view;
        self.frustum.borrow_mut().update(view_proj);

        let clear = *self.clear_color.borrow();
        let grass_enabled = self.grass_distance() > 0;

        {
            let mut chunk = self.chunk_renderer.borrow_mut();
            let sun = self.sun_renderer.borrow();
            let mut grass = self.grass_renderer.borrow_mut();
            let atlas = self.atlas.borrow();
            let fbo = self.scene_fbo.borrow();
            let frustum = self.frustum.borrow();
            chunk.prepare_visible(&frustum, player_pos);

            {
                let mut pass = frame.encoder.begin_render_pass(&wgpu::RenderPassDescriptor {
                    label: Some("scene pass"),
                    color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                        view: fbo.color_view(),
                        resolve_target: None,
                        ops: wgpu::Operations {
                            load: wgpu::LoadOp::Clear(wgpu::Color {
                                r: clear[0],
                                g: clear[1],
                                b: clear[2],
                                a: clear[3],
                            }),
                            store: wgpu::StoreOp::Store,
                        },
                    })],
                    depth_stencil_attachment: Some(wgpu::RenderPassDepthStencilAttachment {
                        view: fbo.depth_view(),
                        depth_ops: Some(wgpu::Operations {
                            load: wgpu::LoadOp::Clear(1.0),
                            store: wgpu::StoreOp::Store,
                        }),
                        stencil_ops: None,
                    }),
                    timestamp_writes: None,
                    occlusion_query_set: None,
                });

                if render_sun {
                    sun.render(
                        &self.queue,
                        &mut pass,
                        view,
                        projection,
                        light_dir,
                        sky_color,
                        sunset_color,
                        zenith_color,
                    );
                }

                pass.set_pipeline(&self.world_opaque_pipeline);
                pass.set_bind_group(0, self.world_shader.bind_group(), &[]);
                pass.set_bind_group(1, &self.atlas_bind_group, &[]);
                chunk.draw_visible(&mut pass);

                pass.set_pipeline(&self.world_transparent_pipeline);
                pass.set_bind_group(0, self.world_shader.transparent_bind_group(), &[]);
                pass.set_bind_group(1, &self.atlas_bind_group, &[]);
                chunk.draw_visible(&mut pass);

                if grass_enabled {
                    if let Some(atlas_view) = atlas.texture_view() {
                        let grass_brightness = 1.0
                            - ((ambient - 0.03) / (0.4 - 0.03)).clamp(0.0, 1.0) * 0.3;
                        let count = *self.point_light_count.borrow();
                        let pos_data = self.point_light_pos_data.borrow();
                        let radius_data = self.point_light_radius_data.borrow();
                        let color_data = self.point_light_color_data.borrow();
                        grass.render(
                            &mut pass,
                            atlas_view,
                            view,
                            projection,
                            light_dir,
                            time,
                            Vec3::X,
                            player_pos,
                            self.world_saturation(),
                            ambient,
                            diffuse,
                            grass_brightness,
                            fog_density,
                            fog_color,
                            fog_start,
                            count,
                            &pos_data,
                            &radius_data,
                            &color_data,
                        );
                    }
                }
            }

            // SceneFbo → backbuffer (пост-эффект размытия).
            let mut blur = self.blur_renderer.borrow_mut();
            blur.render(
                &self.device,
                &self.queue,
                &mut frame.encoder,
                &frame.view,
                &fbo,
                BlurParams {
                    rain_blur,
                    near: 0.1,
                    far: 500.0,
                    time,
                    max_radius: 14.0,
                },
            );
        }
    }

    // ===================== HUD =====================

    pub fn hud_flush(&self, frame: &mut FrameContext) {
        let hud = self.hud_renderer.borrow();
        hud.flush(&self.device, &self.queue, &mut frame.encoder, &frame.view);
    }

    pub fn hud_clear(&self) {
        self.hud_renderer.borrow().clear();
    }

    #[allow(clippy::too_many_arguments)]
    pub fn render_hotbar(
        &self,
        hotbar: &[BlockId],
        selected_slot: i32,
        mining_progress: f32,
        mining_time: f32,
        counts: Option<&[i32]>,
        hotbar_items: Option<&[ItemId]>,
        mouse_screen_x: f32,
        mouse_screen_y: f32,
        screen_w: u32,
        screen_h: u32,
    ) {
        self.hud_renderer.borrow().render_hotbar(
            hotbar,
            selected_slot,
            mining_progress,
            mining_time,
            counts,
            hotbar_items,
            mouse_screen_x,
            mouse_screen_y,
            screen_w,
            screen_h,
        );
    }

    pub fn render_water_overlay(&self, alpha: f32) {
        self.hud_renderer.borrow().render_water_overlay(alpha);
    }

    pub fn render_death_vignette(&self, alpha: f32) {
        self.hud_renderer.borrow().render_death_vignette(alpha);
    }

    #[allow(clippy::too_many_arguments)]
    pub fn render_inventory(
        &self,
        player_storage: &Storage,
        open_storage: Option<&Storage>,
        time: f32,
        open_scroll_offset: i32,
        held_block: BlockId,
        held_item: ItemId,
        held_count: i32,
        mouse_screen_x: f32,
        mouse_screen_y: f32,
        screen_w: u32,
        screen_h: u32,
        drag_storage: Option<&Storage>,
        drag_preview: Option<&HashMap<i32, i32>>,
    ) {
        self.hud_renderer.borrow().render_inventory(
            player_storage,
            open_storage,
            time,
            open_scroll_offset,
            held_block,
            held_item,
            held_count,
            mouse_screen_x,
            mouse_screen_y,
            screen_w,
            screen_h,
            drag_storage,
            drag_preview,
        );
    }

    pub fn render_chat(
        &self,
        messages: &[ChatMessage],
        open: bool,
        input: &str,
        current_time: f32,
        cursor_pos: usize,
        suggestions: &[String],
        selected_index: usize,
    ) {
        self.hud_renderer.borrow().render_chat(
            messages,
            open,
            input,
            current_time,
            cursor_pos,
            suggestions,
            selected_index,
        );
    }

    pub fn render_fps(
        &self,
        fps: i32,
        player_pos: Vec3,
        chunk_count: i32,
        day_time: f32,
        speed: f32,
    ) {
        self.hud_renderer
            .borrow()
            .render_fps(fps, player_pos, chunk_count, day_time, speed);
    }
}
