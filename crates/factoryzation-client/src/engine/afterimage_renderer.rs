use bytemuck::{Pod, Zeroable};

use super::afterimage_shader::AfterimageShader;

#[repr(C)]
#[derive(Clone, Copy, Pod, Zeroable)]
struct QuadVertex {
    pos: [f32; 2],
}

/// Рендер afterimage-следа (аналог `AfterimageRenderer` из C#):
/// полноэкранный квад, аддитивный блендинг, без теста глубины.
pub struct AfterimageRenderer {
    shader: AfterimageShader,
    pipeline: wgpu::RenderPipeline,
    vertex_buf: wgpu::Buffer,
}

impl AfterimageRenderer {
    pub fn new(device: &wgpu::Device, queue: &wgpu::Queue, format: wgpu::TextureFormat) -> Self {
        let shader = AfterimageShader::new(device);

        // C# TriangleFan(4) → wgpu TriangleStrip(4).
        // TriangleStrip: BL, BR, TL, TR. Shared edge BR–TL.
        let quad = [
            QuadVertex { pos: [-1.0, -1.0] },
            QuadVertex { pos: [1.0, -1.0] },
            QuadVertex { pos: [-1.0, 1.0] },
            QuadVertex { pos: [1.0, 1.0] },
        ];
        let vertex_buf = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("afterimage quad"),
            size: std::mem::size_of_val(&quad) as u64,
            usage: wgpu::BufferUsages::VERTEX | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        queue.write_buffer(&vertex_buf, 0, bytemuck::cast_slice(&quad));

        let pipeline_layout = device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some("afterimage pipeline layout"),
            bind_group_layouts: &[shader.bind_group_layout()],
            push_constant_ranges: &[],
        });

        let pipeline = device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
            label: Some("afterimage pipeline"),
            layout: Some(&pipeline_layout),
            vertex: wgpu::VertexState {
                module: shader.module(),
                entry_point: "vs_main",
                compilation_options: Default::default(),
                buffers: &[wgpu::VertexBufferLayout {
                    array_stride: std::mem::size_of::<QuadVertex>() as u64,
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
                    // C#: BlendFunc(SrcAlpha, One) — аддитивное смешивание.
                    blend: Some(wgpu::BlendState {
                        color: wgpu::BlendComponent {
                            src_factor: wgpu::BlendFactor::SrcAlpha,
                            dst_factor: wgpu::BlendFactor::One,
                            operation: wgpu::BlendOperation::Add,
                        },
                        alpha: wgpu::BlendComponent {
                            src_factor: wgpu::BlendFactor::One,
                            dst_factor: wgpu::BlendFactor::One,
                            operation: wgpu::BlendOperation::Add,
                        },
                    }),
                    write_mask: wgpu::ColorWrites::ALL,
                })],
            }),
            primitive: wgpu::PrimitiveState {
                topology: wgpu::PrimitiveTopology::TriangleStrip,
                cull_mode: None,
                ..Default::default()
            },
            // C#: Disable(DepthTest) — не пишем глубину, compare Always,
            // чтобы пайплайн был совместим с pass'ом, у которого есть
            // depth-вложение (требование wgpu).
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
            shader,
            pipeline,
            vertex_buf,
        }
    }

    pub fn render<'a>(
        &'a self,
        queue: &wgpu::Queue,
        pass: &mut wgpu::RenderPass<'a>,
        intensity: f32,
        aspect_ratio: f32,
    ) {
        if intensity <= 0.001 {
            return;
        }

        self.shader.write_params(queue, intensity, aspect_ratio);

        pass.set_pipeline(&self.pipeline);
        pass.set_bind_group(0, self.shader.bind_group(), &[]);
        pass.set_vertex_buffer(0, self.vertex_buf.slice(..));
        pass.draw(0..4, 0..1);
    }
}
