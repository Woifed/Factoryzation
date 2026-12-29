use super::crosshair_shader::CrosshairShader;

/// Рендер прицела (аналог `CrosshairRenderer` из C#): два перекрещенных
/// прямоугольника (12 вершин по 2 f32), рисуются без теста глубины и
/// culling'а со стандартным альфа-блендингом.
pub struct CrosshairRenderer {
    pipeline: wgpu::RenderPipeline,
    vertex_buf: wgpu::Buffer,
}

impl CrosshairRenderer {
    pub fn new(device: &wgpu::Device, queue: &wgpu::Queue, format: wgpu::TextureFormat) -> Self {
        let shader = CrosshairShader::new(device);

        // Геометрия как в C#: size=0.02, t=0.001, aspect=720/1280.
        let size = 0.02f32;
        let t = 0.001f32;
        let aspect = 720.0f32 / 1280.0f32;
        let sx = size * aspect;
        let ty = t / aspect;

        // Горизонтальная и вертикальная полоски прицела.
        let vertices: [f32; 24] = [
            -sx, -ty, sx, -ty, sx, ty, -sx, -ty, sx, ty, -sx, ty, -t, -size, t, -size, t, size,
            -t, -size, t, size, -t, size,
        ];

        let vertex_buf = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("crosshair vertices"),
            size: std::mem::size_of_val(&vertices) as u64,
            usage: wgpu::BufferUsages::VERTEX | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        queue.write_buffer(&vertex_buf, 0, bytemuck::cast_slice(&vertices));

        let pipeline_layout = device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some("crosshair pipeline layout"),
            bind_group_layouts: &[],
            push_constant_ranges: &[],
        });

        let pipeline = device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
            label: Some("crosshair pipeline"),
            layout: Some(&pipeline_layout),
            vertex: wgpu::VertexState {
                module: shader.module(),
                entry_point: "vs_main",
                compilation_options: Default::default(),
                buffers: &[wgpu::VertexBufferLayout {
                    array_stride: 8,
                    step_mode: wgpu::VertexStepMode::Vertex,
                    attributes: &wgpu::vertex_attr_array![0 => Float32x2],
                }],
            },
            fragment: Some(wgpu::FragmentState {
                module: shader.module(),
                entry_point: "fs_main",
                compilation_options: Default::default(),
                targets: &[Some(wgpu::ColorTargetState {
                    format,
                    // C#: BlendFunc(SrcAlpha, OneMinusSrcAlpha).
                    blend: Some(wgpu::BlendState::ALPHA_BLENDING),
                    write_mask: wgpu::ColorWrites::ALL,
                })],
            }),
            primitive: wgpu::PrimitiveState {
                topology: wgpu::PrimitiveTopology::TriangleList,
                cull_mode: None,
                ..Default::default()
            },
            // C#: Disable(DepthTest) — не пишем и не читаем глубину,
            // compare Always: пайплайн совместим с pass'ом, у которого
            // depth-вложение есть (требование wgpu).
            depth_stencil: Some(wgpu::DepthStencilState {
                format: wgpu::TextureFormat::Depth32Float,
                depth_write_enabled: false,
                depth_compare: wgpu::CompareFunction::Always,
                stencil: wgpu::StencilState::default(),
                bias: wgpu::DepthBiasState::default(),
            }),
            multisample: wgpu::MultisampleState::default(),
            multiview: None,
        });

        Self {
            pipeline,
            vertex_buf,
        }
    }

    /// Рисует 12 вершин прицела. Ожидает pass без depth-теста
    /// (в C# глубина отключалась внутри `Render`).
    pub fn render<'a>(&'a self, pass: &mut wgpu::RenderPass<'a>) {
        pass.set_pipeline(&self.pipeline);
        pass.set_vertex_buffer(0, self.vertex_buf.slice(..));
        pass.draw(0..12, 0..1);
    }
}
