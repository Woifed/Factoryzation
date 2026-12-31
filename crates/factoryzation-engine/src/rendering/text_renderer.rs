use wgpu::{
    ColorTargetState, ColorWrites, CommandEncoder, Device, FragmentState, LoadOp, MultisampleState,
    Operations, PipelineLayout, PipelineLayoutDescriptor, PolygonMode, Queue, RenderPass,
    RenderPipeline, RenderPipelineDescriptor, ShaderModule, ShaderStages, StoreOp, TextureFormat,
    TextureSampleType, TextureView, VertexAttribute, VertexBufferLayout, VertexFormat, VertexState,
};

use super::font::Font;

/// Вершина квада UI: позиция (2) + цвет (4), stride = 24 байта (как в C#).
const QUAD_STRIDE: u64 = 24;
/// Вершина текста: позиция (2) + UV (2) + цвет (4), stride = 32 байта.
const TEXT_STRIDE: u64 = 32;
/// Вершина текстурированного квада: позиция (2) + UV (2), stride = 16 байт.
const TEXTURED_STRIDE: u64 = 16;
/// Сторона текстуры превью мира (`WorldPreview::PREVIEW_SIZE`).
const PREVIEW_SIZE: u32 = 64;

/// Рисователь 2D-интерфейса (аналог `TextRenderer` из C#).
///
/// Вместо немедленных `glDrawArrays` на каждый вызов вершины накапливаются
/// в CPU-буферах и одним [`TextRenderer::flush`] выгружаются на GPU двумя
/// render-проходами (квады, затем текст) — меньше draw call'ов и переключений
/// состояния, чем в GL-версии.
pub struct TextRenderer {
    quad_pipeline: RenderPipeline,
    text_pipeline: RenderPipeline,
    textured_pipeline: RenderPipeline,
    font: std::sync::Arc<Font>,
    font_sampler: wgpu::Sampler,
    quad_vertices: Vec<f32>,
    text_vertices: Vec<f32>,
    textured_vertices: Vec<f32>,
    quad_buffer: wgpu::Buffer,
    text_buffer: wgpu::Buffer,
    textured_buffer: wgpu::Buffer,
    quad_capacity: u64,
    text_capacity: u64,
    textured_capacity: u64,
    preview_texture: wgpu::Texture,
    preview_view: TextureView,
    preview_sampler: wgpu::Sampler,
    preview_bind_group: wgpu::BindGroup,
    preview_pixels: Vec<u8>,
    preview_needs_upload: bool,
}

impl TextRenderer {
    pub fn new(device: &Device, queue: &Queue, target_format: TextureFormat) -> Self {
        const QUAD_WGSL: &str = r#"
struct VsIn {
    @location(0) pos: vec2<f32>,
    @location(1) color: vec4<f32>,
};
struct VsOut {
    @builtin(position) pos: vec4<f32>,
    @location(0) color: vec4<f32>,
};
@vertex
fn vs_main(in: VsIn) -> VsOut {
    var o: VsOut;
    o.pos = vec4<f32>(in.pos, 0.0, 1.0);
    o.color = in.color;
    return o;
}
@fragment
fn fs_main(in: VsOut) -> @location(0) vec4<f32> {
    return in.color;
}
"#;
        const TEXT_WGSL: &str = r#"
@group(0) @binding(0) var u_tex: texture_2d<f32>;
@group(0) @binding(1) var u_samp: sampler;
struct VsIn {
    @location(0) pos: vec2<f32>,
    @location(1) uv: vec2<f32>,
    @location(2) color: vec4<f32>,
};
struct VsOut {
    @builtin(position) pos: vec4<f32>,
    @location(0) uv: vec2<f32>,
    @location(1) color: vec4<f32>,
};
@vertex
fn vs_main(in: VsIn) -> VsOut {
    var o: VsOut;
    o.pos = vec4<f32>(in.pos, 0.0, 1.0);
    o.uv = in.uv;
    o.color = in.color;
    return o;
}
@fragment
fn fs_main(in: VsOut) -> @location(0) vec4<f32> {
    let a = textureSample(u_tex, u_samp, in.uv).r;
    return vec4<f32>(in.color.rgb, in.color.a * a);
}
"#;
        let quad_shader = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("text_quad_shader"),
            source: wgpu::ShaderSource::Wgsl(QUAD_WGSL.into()),
        });
        let text_shader = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("text_shader"),
            source: wgpu::ShaderSource::Wgsl(TEXT_WGSL.into()),
        });
        // Аналог `Shaders/menu_preview.vert|frag` (текстурированный квад).
        const TEXTURED_WGSL: &str = r#"
@group(0) @binding(0) var u_tex: texture_2d<f32>;
@group(0) @binding(1) var u_samp: sampler;
struct VsIn {
    @location(0) pos: vec2<f32>,
    @location(1) uv: vec2<f32>,
};
struct VsOut {
    @builtin(position) pos: vec4<f32>,
    @location(0) uv: vec2<f32>,
};
@vertex
fn vs_main(in: VsIn) -> VsOut {
    var o: VsOut;
    o.pos = vec4<f32>(in.pos, 0.0, 1.0);
    o.uv = in.uv;
    return o;
}
@fragment
fn fs_main(in: VsOut) -> @location(0) vec4<f32> {
    return textureSample(u_tex, u_samp, in.uv);
}
"#;
        let textured_shader = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("textured_quad_shader"),
            source: wgpu::ShaderSource::Wgsl(TEXTURED_WGSL.into()),
        });
        let font = Font::new(device, queue, "Fonts/consola.ttf");

        let text_bgl = device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("text_bgl"),
            entries: &[
                wgpu::BindGroupLayoutEntry {
                    binding: 0,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Texture {
                        sample_type: wgpu::TextureSampleType::Float { filterable: false },
                        view_dimension: wgpu::TextureViewDimension::D2,
                        multisampled: false,
                    },
                    count: None,
                },
                wgpu::BindGroupLayoutEntry {
                    binding: 1,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Sampler(wgpu::SamplerBindingType::NonFiltering),
                    count: None,
                },
            ],
        });

        let quad_pipeline = build_pipeline(
            device,
            target_format,
            &quad_shader,
            "text_quad",
            &[
                VertexAttribute {
                    shader_location: 0,
                    offset: 0,
                    format: VertexFormat::Float32x2,
                },
                VertexAttribute {
                    shader_location: 1,
                    offset: 8,
                    format: VertexFormat::Float32x4,
                },
            ],
            QUAD_STRIDE,
            &[],
        );
        let text_pipeline = build_pipeline(
            device,
            target_format,
            &text_shader,
            "text",
            &[
                VertexAttribute {
                    shader_location: 0,
                    offset: 0,
                    format: VertexFormat::Float32x2,
                },
                VertexAttribute {
                    shader_location: 1,
                    offset: 8,
                    format: VertexFormat::Float32x2,
                },
                VertexAttribute {
                    shader_location: 2,
                    offset: 16,
                    format: VertexFormat::Float32x4,
                },
            ],
            TEXT_STRIDE,
            &[&text_bgl],
        );
        let font_sampler = device.create_sampler(&wgpu::SamplerDescriptor {
            label: Some("font_sampler"),
            address_mode_u: wgpu::AddressMode::ClampToEdge,
            address_mode_v: wgpu::AddressMode::ClampToEdge,
            mag_filter: wgpu::FilterMode::Nearest,
            min_filter: wgpu::FilterMode::Nearest,
            ..Default::default()
        });

        let textured_bgl = device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("textured_quad_bgl"),
            entries: &[
                wgpu::BindGroupLayoutEntry {
                    binding: 0,
                    visibility: ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Texture {
                        sample_type: TextureSampleType::Float { filterable: false },
                        view_dimension: wgpu::TextureViewDimension::D2,
                        multisampled: false,
                    },
                    count: None,
                },
                wgpu::BindGroupLayoutEntry {
                    binding: 1,
                    visibility: ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Sampler(wgpu::SamplerBindingType::NonFiltering),
                    count: None,
                },
            ],
        });
        let textured_pipeline = build_pipeline(
            device,
            target_format,
            &textured_shader,
            "textured_quad",
            &[
                VertexAttribute {
                    shader_location: 0,
                    offset: 0,
                    format: VertexFormat::Float32x2,
                },
                VertexAttribute {
                    shader_location: 1,
                    offset: 8,
                    format: VertexFormat::Float32x2,
                },
            ],
            TEXTURED_STRIDE,
            &[&textured_bgl],
        );

        // C#: текстура превью 64×64 RGBA8, Wrap Repeat + Nearest.
        let preview_texture = device.create_texture(&wgpu::TextureDescriptor {
            label: Some("preview_texture"),
            size: wgpu::Extent3d {
                width: PREVIEW_SIZE,
                height: PREVIEW_SIZE,
                depth_or_array_layers: 1,
            },
            mip_level_count: 1,
            sample_count: 1,
            dimension: wgpu::TextureDimension::D2,
            format: wgpu::TextureFormat::Rgba8Unorm,
            usage: wgpu::TextureUsages::TEXTURE_BINDING | wgpu::TextureUsages::COPY_DST,
            view_formats: &[],
        });
        let preview_view = preview_texture.create_view(&wgpu::TextureViewDescriptor::default());
        let preview_sampler = device.create_sampler(&wgpu::SamplerDescriptor {
            label: Some("preview_sampler"),
            address_mode_u: wgpu::AddressMode::Repeat,
            address_mode_v: wgpu::AddressMode::Repeat,
            mag_filter: wgpu::FilterMode::Nearest,
            min_filter: wgpu::FilterMode::Nearest,
            ..Default::default()
        });
        let preview_bind_group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("preview_bind_group"),
            layout: &textured_bgl,
            entries: &[
                wgpu::BindGroupEntry {
                    binding: 0,
                    resource: wgpu::BindingResource::TextureView(&preview_view),
                },
                wgpu::BindGroupEntry {
                    binding: 1,
                    resource: wgpu::BindingResource::Sampler(&preview_sampler),
                },
            ],
        });

        let initial = 64 * 1024;
        Self {
            quad_pipeline,
            text_pipeline,
            textured_pipeline,
            font,
            font_sampler,
            quad_vertices: Vec::new(),
            text_vertices: Vec::new(),
            textured_vertices: Vec::new(),
            quad_buffer: create_staging(device, initial, "text_quad_vbo"),
            text_buffer: create_staging(device, initial, "text_text_vbo"),
            textured_buffer: create_staging(device, initial, "text_textured_vbo"),
            quad_capacity: initial,
            text_capacity: initial,
            textured_capacity: initial,
            preview_texture,
            preview_view,
            preview_sampler,
            preview_bind_group,
            preview_pixels: vec![0; (PREVIEW_SIZE * PREVIEW_SIZE * 4) as usize],
            preview_needs_upload: false,
        }
    }

    /// Аналог `DrawQuad(x, y, w, h, r, g, b, a)`: два треугольника.
    pub fn draw_quad(&mut self, x: f32, y: f32, w: f32, h: f32, r: f32, g: f32, b: f32, a: f32) {
        let v = &mut self.quad_vertices;
        push_quad(v, x, y, x + w, y + h, r, g, b, a);
    }

    pub fn draw_pixel(&mut self, x: f32, y: f32, size: f32, r: f32, g: f32, b: f32) {
        self.draw_quad(x, y, size, size, r, g, b, 1.0);
    }

    /// Обновляет CPU-копию пикселей превью (загрузка на GPU — в `flush`).
    pub fn set_preview_pixels(&mut self, pixels: &[u8]) {
        let needed = (PREVIEW_SIZE * PREVIEW_SIZE * 4) as usize;
        if pixels.len() < needed {
            return;
        }
        self.preview_pixels.clear();
        self.preview_pixels.extend_from_slice(&pixels[..needed]);
        self.preview_needs_upload = true;
    }

    /// Аналог `DrawTexturedQuad`: два треугольника с UV 0..1 поверх превью.
    pub fn draw_textured_quad(&mut self, x: f32, y: f32, w: f32, h: f32) {
        let v = &mut self.textured_vertices;
        for (px, py, u, vv) in [
            (x, y, 0.0, 0.0),
            (x + w, y, 1.0, 0.0),
            (x + w, y + h, 1.0, 1.0),
            (x, y, 0.0, 0.0),
            (x + w, y + h, 1.0, 1.0),
            (x, y + h, 0.0, 1.0),
        ] {
            v.extend_from_slice(&[px, py, u, vv]);
        }
    }

    pub fn line_height(&self, scale: f32) -> f32 {
        self.font.line_height_units(scale)
    }

    /// Точная ширина строки по метрикам шрифта (для позиционирования текста).
    pub fn measure_text(&self, text: &str, scale: f32) -> f32 {
        self.font.measure(text, scale)
    }

    /// Аналог `DrawText(...)`: глифы шрифта превращаются в текстовые вершины.
    pub fn draw_text(
        &mut self,
        text: &str,
        ox: f32,
        oy: f32,
        scale: f32,
        r: f32,
        g: f32,
        b: f32,
    ) {
        let a = 1.0f32;
        if text.is_empty() {
            return;
        }

        let font = &self.font;
        let rs = font.render_scale(scale);
        let baseline = oy - font.ascent_units(scale);
        let mut pen_x = ox;

        for ch in text.chars() {
            if let Some(glyph) = font.try_get_glyph(ch) {
                if glyph.width > 0.0 && glyph.height > 0.0 {
                    let xl = pen_x + glyph.x_off * rs;
                    let yt = baseline - glyph.y_off * rs;
                    let xr = xl + glyph.width * rs;
                    let yb = yt - glyph.height * rs;

                    let v = &mut self.text_vertices;
                    push_glyph(v, xl, yb, glyph.u0, glyph.v1, r, g, b, a);
                    push_glyph(v, xr, yb, glyph.u1, glyph.v1, r, g, b, a);
                    push_glyph(v, xr, yt, glyph.u1, glyph.v0, r, g, b, a);
                    push_glyph(v, xl, yb, glyph.u0, glyph.v1, r, g, b, a);
                    push_glyph(v, xr, yt, glyph.u1, glyph.v0, r, g, b, a);
                    push_glyph(v, xl, yt, glyph.u0, glyph.v0, r, g, b, a);
                }
                pen_x += glyph.advance * rs;
            } else {
                pen_x += font.fallback_advance() * rs;
            }
        }
    }

    /// Выгружает накопленные вершины и рисует их: сначала квады, потом текст.
    /// Аналог серии немедленных GL-вызовов + `glUseProgram` туда-обратно.
    pub fn flush(
        &mut self,
        device: &Device,
        queue: &Queue,
        encoder: &mut CommandEncoder,
        target_view: &TextureView,
    ) {
        self.flush_quads(device, queue, encoder, target_view);
        self.flush_textured(device, queue, encoder, target_view);
        self.flush_text(device, queue, encoder, target_view);
    }

    /// Рисует только накопленные цветные квады (фон/панели/оверлеи).
    /// Позволяет HUD-рендереру вставить между квадами и текстом иконки
    /// блоков, как в C#-версии с немедленной отрисовкой.
    pub fn flush_quads(
        &mut self,
        device: &Device,
        queue: &Queue,
        encoder: &mut CommandEncoder,
        target_view: &TextureView,
    ) {
        if !self.quad_vertices.is_empty() {
            let bytes = as_bytes(&self.quad_vertices);
            ensure_capacity(
                device,
                &mut self.quad_buffer,
                &mut self.quad_capacity,
                bytes.len() as u64,
                "text_quad_vbo",
            );
            queue.write_buffer(&self.quad_buffer, 0, bytes);

            let count = (self.quad_vertices.len() / 6) as u32;
            {
                let mut pass = begin_pass(encoder, target_view);
                pass.set_pipeline(&self.quad_pipeline);
                pass.set_vertex_buffer(0, self.quad_buffer.slice(..));
                pass.draw(0..count, 0..1);
            }
        }
        self.quad_vertices.clear();
    }

    /// Загружает пиксели превью и рисует накопленные текстурированные квады.
    pub fn flush_textured(
        &mut self,
        device: &Device,
        queue: &Queue,
        encoder: &mut CommandEncoder,
        target_view: &TextureView,
    ) {
        if self.preview_needs_upload {
            queue.write_texture(
                wgpu::ImageCopyTexture {
                    texture: &self.preview_texture,
                    mip_level: 0,
                    origin: wgpu::Origin3d::ZERO,
                    aspect: wgpu::TextureAspect::All,
                },
                &self.preview_pixels,
                wgpu::ImageDataLayout {
                    offset: 0,
                    bytes_per_row: Some(PREVIEW_SIZE * 4),
                    rows_per_image: Some(PREVIEW_SIZE),
                },
                wgpu::Extent3d {
                    width: PREVIEW_SIZE,
                    height: PREVIEW_SIZE,
                    depth_or_array_layers: 1,
                },
            );
            self.preview_needs_upload = false;
        }

        if !self.textured_vertices.is_empty() {
            let bytes = as_bytes(&self.textured_vertices);
            ensure_capacity(
                device,
                &mut self.textured_buffer,
                &mut self.textured_capacity,
                bytes.len() as u64,
                "text_textured_vbo",
            );
            queue.write_buffer(&self.textured_buffer, 0, bytes);

            let count = (self.textured_vertices.len() / 4) as u32;
            let mut pass = begin_pass(encoder, target_view);
            pass.set_pipeline(&self.textured_pipeline);
            pass.set_bind_group(0, &self.preview_bind_group, &[]);
            pass.set_vertex_buffer(0, self.textured_buffer.slice(..));
            pass.draw(0..count, 0..1);
        }
        self.textured_vertices.clear();
    }

    /// Рисует только накопленные глифы текста (поверх всех иконок).
    pub fn flush_text(
        &mut self,
        device: &Device,
        queue: &Queue,
        encoder: &mut CommandEncoder,
        target_view: &TextureView,
    ) {
        if !self.text_vertices.is_empty() {
            let bytes = as_bytes(&self.text_vertices);
            ensure_capacity(
                device,
                &mut self.text_buffer,
                &mut self.text_capacity,
                bytes.len() as u64,
                "text_text_vbo",
            );
            queue.write_buffer(&self.text_buffer, 0, bytes);

            let count = (self.text_vertices.len() / 8) as u32;
            // Текстовый проход: текстура атласа шрифта (bind group 0, binding 0).
            let bind_group = device.create_bind_group(&wgpu::BindGroupDescriptor {
                label: Some("text_font_bg"),
                layout: &self.text_pipeline.get_bind_group_layout(0),
                entries: &[
                    wgpu::BindGroupEntry {
                        binding: 0,
                        resource: wgpu::BindingResource::TextureView(self.font.texture_view()),
                    },
                    wgpu::BindGroupEntry {
                        binding: 1,
                        resource: wgpu::BindingResource::Sampler(&self.font_sampler),
                    },
                ],
            });

            let mut pass = begin_pass(encoder, target_view);
            pass.set_pipeline(&self.text_pipeline);
            pass.set_bind_group(0, &bind_group, &[]);
            pass.set_vertex_buffer(0, self.text_buffer.slice(..));
            pass.draw(0..count, 0..1);
        }
        self.text_vertices.clear();
    }

    pub fn clear(&mut self) {
        self.quad_vertices.clear();
        self.text_vertices.clear();
        self.textured_vertices.clear();
    }
}

fn build_pipeline(
    device: &Device,
    target_format: TextureFormat,
    shader: &ShaderModule,
    label: &str,
    attributes: &[VertexAttribute],
    stride: u64,
    bind_group_layouts: &[&wgpu::BindGroupLayout],
) -> RenderPipeline {
    let layout: PipelineLayout = device.create_pipeline_layout(&PipelineLayoutDescriptor {
        label: Some(label),
        bind_group_layouts,
        push_constant_ranges: &[],
    });

    let attributes = attributes.to_vec();
    device.create_render_pipeline(&RenderPipelineDescriptor {
        label: Some(label),
        layout: Some(&layout),
        vertex: VertexState {
            module: shader,
            entry_point: "vs_main",
            compilation_options: Default::default(),
            buffers: &[VertexBufferLayout {
                array_stride: stride,
                step_mode: wgpu::VertexStepMode::Vertex,
                attributes: &attributes,
            }],
        },
        fragment: Some(FragmentState {
            module: shader,
            entry_point: "fs_main",
            compilation_options: Default::default(),
            targets: &[Some(ColorTargetState {
                format: target_format,
                blend: Some(wgpu::BlendState::ALPHA_BLENDING),
                write_mask: ColorWrites::ALL,
            })],
        }),
        primitive: wgpu::PrimitiveState {
            topology: wgpu::PrimitiveTopology::TriangleList,
            polygon_mode: PolygonMode::Fill,
            ..Default::default()
        },
        depth_stencil: None,
        multisample: MultisampleState::default(),
        multiview: None,
    })
}

fn begin_pass<'a>(encoder: &'a mut CommandEncoder, target: &'a TextureView) -> RenderPass<'a> {
    encoder.begin_render_pass(&wgpu::RenderPassDescriptor {
        label: Some("text_pass"),
        color_attachments: &[Some(wgpu::RenderPassColorAttachment {
            view: target,
            resolve_target: None,
            ops: Operations {
                load: LoadOp::Load,
                store: StoreOp::Store,
            },
        })],
        depth_stencil_attachment: None,
        timestamp_writes: None,
        occlusion_query_set: None,
    })
}

fn push_quad(v: &mut Vec<f32>, x0: f32, y0: f32, x1: f32, y1: f32, r: f32, g: f32, b: f32, a: f32) {
    for (x, y) in [(x0, y0), (x1, y0), (x1, y1), (x0, y0), (x1, y1), (x0, y1)] {
        v.extend_from_slice(&[x, y, r, g, b, a]);
    }
}

#[allow(clippy::too_many_arguments)]
fn push_glyph(v: &mut Vec<f32>, x: f32, y: f32, u: f32, w: f32, r: f32, g: f32, b: f32, a: f32) {
    v.extend_from_slice(&[x, y, u, w, r, g, b, a]);
}

fn as_bytes(data: &[f32]) -> &[u8] {
    // SAFETY: f32 POD, выравнивание 4 <= alignment slice.
    unsafe { std::slice::from_raw_parts(data.as_ptr().cast::<u8>(), std::mem::size_of_val(data)) }
}

fn create_staging(device: &Device, size: u64, label: &str) -> wgpu::Buffer {
    device.create_buffer(&wgpu::BufferDescriptor {
        label: Some(label),
        size,
        usage: wgpu::BufferUsages::VERTEX | wgpu::BufferUsages::COPY_DST,
        mapped_at_creation: false,
    })
}

fn ensure_capacity(
    device: &Device,
    buffer: &mut wgpu::Buffer,
    capacity: &mut u64,
    needed: u64,
    label: &str,
) {
    if needed <= *capacity {
        return;
    }
    let new_cap = needed.next_power_of_two();
    *buffer = create_staging(device, new_cap, label);
    *capacity = new_cap;
}
