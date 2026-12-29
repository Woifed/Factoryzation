use std::sync::Arc;

use glam::{Mat4, Vec3};

use super::highlight_shader::HighlightShader;

/// Подсветка блока под прицелом: динамический линейный меш из рёбер
/// (аналог `BlockHighlightRenderer` из C#). Рёбра смещаются на `e = -0.02`
/// от центра блока, чтобы контур не совпадал с геометрией блока.
pub struct BlockHighlightRenderer {
    device: Arc<wgpu::Device>,
    shader: HighlightShader,
    vertex_buf: wgpu::Buffer,
    vertex_capacity: usize,
    line_pipeline: wgpu::RenderPipeline,
}

impl BlockHighlightRenderer {
    pub fn new(device: &Arc<wgpu::Device>, queue: &wgpu::Queue, format: wgpu::TextureFormat) -> Self {
        let shader = HighlightShader::new(device);

        let pipeline_layout = device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some("block highlight pipeline layout"),
            bind_group_layouts: &[shader.bind_group_layout()],
            push_constant_ranges: &[],
        });

        let line_pipeline = device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
            label: Some("block highlight pipeline"),
            layout: Some(&pipeline_layout),
            vertex: wgpu::VertexState {
                module: shader.module(),
                entry_point: "vs_main",
                compilation_options: Default::default(),
                buffers: &[wgpu::VertexBufferLayout {
                    array_stride: 12,
                    step_mode: wgpu::VertexStepMode::Vertex,
                    attributes: &wgpu::vertex_attr_array![0 => Float32x3],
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
                topology: wgpu::PrimitiveTopology::LineList,
                cull_mode: None,
                ..Default::default()
            },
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

        let vertex_buf = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("block highlight vertices"),
            size: 1,
            usage: wgpu::BufferUsages::VERTEX | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });

        let _ = queue;
        Self {
            device: Arc::clone(device),
            shader,
            vertex_buf,
            vertex_capacity: 0,
            line_pipeline,
        }
    }

    /// Рисует каркас `wireframe` (пары вершин) относительно `block_pos`.
    /// В C# здесь включался `LineWidth(3)` — wgpu рисует линии толщиной
    /// 1 пиксель без фичи `POLYGON_MODE_LINE`-аналога `line_width`;
    /// толщина 3 недостижима на большинстве бэкендов.
    pub fn render<'a>(
        &'a mut self,
        queue: &wgpu::Queue,
        pass: &mut wgpu::RenderPass<'a>,
        view: Mat4,
        projection: Mat4,
        block_pos: Vec3,
        wireframe: &[Vec3],
    ) {
        if wireframe.is_empty() {
            return;
        }

        self.shader.write_uniform(queue, view, projection, block_pos);

        let e = -0.02f32;
        let mut buffer: Vec<f32> = Vec::with_capacity(wireframe.len() * 3);
        for v in wireframe {
            buffer.push(v.x + if v.x < 0.5 { e } else { -e });
            buffer.push(v.y + if v.y < 0.5 { e } else { -e });
            buffer.push(v.z + if v.z < 0.5 { e } else { -e });
        }

        let needed = std::mem::size_of_val(buffer.as_slice());
        if needed > self.vertex_capacity {
            self.vertex_capacity = needed.next_power_of_two();
            self.vertex_buf = self
                .device
                .create_buffer(&wgpu::BufferDescriptor {
                    label: Some("block highlight vertices"),
                    size: self.vertex_capacity as u64,
                    usage: wgpu::BufferUsages::VERTEX | wgpu::BufferUsages::COPY_DST,
                    mapped_at_creation: false,
                });
        }
        queue.write_buffer(&self.vertex_buf, 0, bytemuck::cast_slice(&buffer));

        pass.set_pipeline(&self.line_pipeline);
        pass.set_bind_group(0, self.shader.bind_group(), &[]);
        pass.set_vertex_buffer(0, self.vertex_buf.slice(..));
        pass.draw(0..wireframe.len() as u32, 0..1);
    }
}
