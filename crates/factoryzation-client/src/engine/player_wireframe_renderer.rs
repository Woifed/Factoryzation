use wgpu::util::DeviceExt;

use glam::{Mat4, Vec3};

use super::player_shader::PlayerShader;

/// Рендер каркаса игрока (аналог `PlayerWireframeRenderer` из C#): 12
/// рёбер единичного куба [0..1]³, масштабируемых и сдвигаемых uniform'ом
/// PlayerShader'а.
pub struct PlayerWireframeRenderer {
    shader: PlayerShader,
    pipeline: wgpu::RenderPipeline,
    vertex_buf: wgpu::Buffer,
}

impl PlayerWireframeRenderer {
    pub fn new(device: &wgpu::Device, queue: &wgpu::Queue, format: wgpu::TextureFormat) -> Self {
        let shader = PlayerShader::new(device);

        // 12 рёбер единичного куба (24 вершины × 3 f32).
        let vertices: [f32; 72] = [
            // z=0
            0.0, 0.0, 0.0, 1.0, 0.0, 0.0, //
            1.0, 0.0, 0.0, 1.0, 1.0, 0.0, //
            1.0, 1.0, 0.0, 0.0, 1.0, 0.0, //
            0.0, 1.0, 0.0, 0.0, 0.0, 0.0, //
            // z=1
            0.0, 0.0, 1.0, 1.0, 0.0, 1.0, //
            1.0, 0.0, 1.0, 1.0, 1.0, 1.0, //
            1.0, 1.0, 1.0, 0.0, 1.0, 1.0, //
            0.0, 1.0, 1.0, 0.0, 0.0, 1.0, //
            // связи
            0.0, 0.0, 0.0, 0.0, 0.0, 1.0, //
            1.0, 0.0, 0.0, 1.0, 0.0, 1.0, //
            1.0, 1.0, 0.0, 1.0, 1.0, 1.0, //
            0.0, 1.0, 0.0, 0.0, 1.0, 1.0,
        ];
        debug_assert_eq!(vertices.len(), 24 * 3);
        let vertex_buf = device.create_buffer_init(&wgpu::util::BufferInitDescriptor {
            label: Some("player wireframe vertices"),
            contents: bytemuck::cast_slice(&vertices),
            usage: wgpu::BufferUsages::VERTEX,
        });

        let pipeline_layout = device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some("player wireframe pipeline layout"),
            bind_group_layouts: &[shader.bind_group_layout()],
            push_constant_ranges: &[],
        });

        let module = shader.module();
        let pipeline = device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
            label: Some("player wireframe pipeline"),
            layout: Some(&pipeline_layout),
            vertex: wgpu::VertexState {
                module,
                entry_point: "vs_main",
                compilation_options: Default::default(),
                buffers: &[wgpu::VertexBufferLayout {
                    array_stride: 12,
                    step_mode: wgpu::VertexStepMode::Vertex,
                    attributes: &wgpu::vertex_attr_array![0 => Float32x3],
                }],
            },
            fragment: Some(wgpu::FragmentState {
                module,
                entry_point: "fs_main",
                compilation_options: Default::default(),
                targets: &[Some(wgpu::ColorTargetState {
                    format,
                    blend: Some(wgpu::BlendState::ALPHA_BLENDING),
                    write_mask: wgpu::ColorWrites::ALL,
                })],
            }),
            primitive: wgpu::PrimitiveState {
                topology: wgpu::PrimitiveTopology::LineList,
                cull_mode: None,
                ..Default::default()
            },
            // C#: DepthTest включён.
            depth_stencil: Some(wgpu::DepthStencilState {
                format: wgpu::TextureFormat::Depth32Float,
                depth_write_enabled: true,
                // Reversed-Z: инвертированное сравнение (см. gl_renderer).
                depth_compare: wgpu::CompareFunction::Greater,
                stencil: wgpu::StencilState::default(),
                bias: wgpu::DepthBiasState::default(),
            }),
            multisample: wgpu::MultisampleState::default(),
            multiview: None,
        });

        let _ = queue;
        Self {
            shader,
            pipeline,
            vertex_buf,
        }
    }

    pub fn render<'a>(
        &'a self,
        queue: &wgpu::Queue,
        pass: &mut wgpu::RenderPass<'a>,
        view: Mat4,
        projection: Mat4,
        center: Vec3,
        size: Vec3,
        color: Vec3,
    ) {
        self.shader.write_params(
            queue,
            view,
            projection,
            center - size * 0.5,
            size,
            color,
        );

        pass.set_pipeline(&self.pipeline);
        pass.set_bind_group(0, self.shader.bind_group(), &[]);
        pass.set_vertex_buffer(0, self.vertex_buf.slice(..));
        pass.draw(0..24, 0..1);
    }
}
