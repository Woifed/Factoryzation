use std::sync::Arc;

use glam::{Mat4, Vec3};

use factoryzation_common::world::ChunkMeshData;
use factoryzation_common::world::vertex::Vertex;

use super::block_preview_shader::BlockPreviewShader;

/// Превью устанавливаемого мультиблока: полупрозрачная геометрия блока
/// (для двери — обе половины) поверх мира, alpha ~45%.
pub struct BlockPreviewRenderer {
    device: Arc<wgpu::Device>,
    shader: BlockPreviewShader,
    pipeline: wgpu::RenderPipeline,
    vertex_buf: wgpu::Buffer,
    index_buf: wgpu::Buffer,
    vertex_capacity: usize,
    index_capacity: usize,
    vertex_count: u32,
    index_count: u32,
    origin: Vec3,
    has_mesh: bool,
}

const PREVIEW_ALPHA: f32 = 0.45;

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

impl BlockPreviewRenderer {
    pub fn new(
        device: &Arc<wgpu::Device>,
        format: wgpu::TextureFormat,
        texture_bind_group_layout: &wgpu::BindGroupLayout,
    ) -> Self {
        let shader = BlockPreviewShader::new(device);

        let pipeline_layout = device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some("block preview pipeline layout"),
            bind_group_layouts: &[shader.bind_group_layout(), texture_bind_group_layout],
            push_constant_ranges: &[],
        });

        let pipeline = device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
            label: Some("block preview pipeline"),
            layout: Some(&pipeline_layout),
            vertex: wgpu::VertexState {
                module: shader.module(),
                entry_point: "vs_main",
                compilation_options: Default::default(),
                buffers: &[vertex_layout()],
            },
            fragment: Some(wgpu::FragmentState {
                module: shader.module(),
                entry_point: "fs_main",
                compilation_options: Default::default(),
                targets: &[Some(wgpu::ColorTargetState {
                    format,
                    blend: Some(wgpu::BlendState::ALPHA_BLENDING),
                    write_mask: wgpu::ColorWrites::ALL,
                })],
            }),
            primitive: wgpu::PrimitiveState {
                topology: wgpu::PrimitiveTopology::TriangleList,
                cull_mode: Some(wgpu::Face::Back),
                front_face: wgpu::FrontFace::Ccw,
                ..Default::default()
            },
            depth_stencil: Some(wgpu::DepthStencilState {
                format: wgpu::TextureFormat::Depth32Float,
                depth_write_enabled: false,
                // Reversed-Z: инвертированное сравнение (см. gl_renderer).
                depth_compare: wgpu::CompareFunction::GreaterEqual,
                stencil: wgpu::StencilState::default(),
                bias: wgpu::DepthBiasState::default(),
            }),
            multisample: wgpu::MultisampleState::default(),
            multiview: None,
        });

        let vertex_buf = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("block preview vertices"),
            size: 1,
            usage: wgpu::BufferUsages::VERTEX | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        let index_buf = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("block preview indices"),
            size: 1,
            usage: wgpu::BufferUsages::INDEX | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });

        Self {
            device: Arc::clone(device),
            shader,
            pipeline,
            vertex_buf,
            index_buf,
            vertex_capacity: 0,
            index_capacity: 0,
            vertex_count: 0,
            index_count: 0,
            origin: Vec3::ZERO,
            has_mesh: false,
        }
    }

    pub fn upload(
        &mut self,
        queue: &wgpu::Queue,
        mesh: &ChunkMeshData,
        origin: Vec3,
    ) {
        let verts: &[Vertex] = &mesh.vertices;
        let inds: &[u32] = &mesh.indices;
        if verts.is_empty() || inds.is_empty() {
            self.clear();
            return;
        }

        let v_bytes = std::mem::size_of_val(verts);
        if v_bytes > self.vertex_capacity {
            self.vertex_capacity = v_bytes.next_power_of_two();
            self.vertex_buf = self.device.create_buffer(&wgpu::BufferDescriptor {
                label: Some("block preview vertices"),
                size: self.vertex_capacity as u64,
                usage: wgpu::BufferUsages::VERTEX | wgpu::BufferUsages::COPY_DST,
                mapped_at_creation: false,
            });
        }
        let i_bytes = std::mem::size_of_val(inds);
        if i_bytes > self.index_capacity {
            self.index_capacity = i_bytes.next_power_of_two();
            self.index_buf = self.device.create_buffer(&wgpu::BufferDescriptor {
                label: Some("block preview indices"),
                size: self.index_capacity as u64,
                usage: wgpu::BufferUsages::INDEX | wgpu::BufferUsages::COPY_DST,
                mapped_at_creation: false,
            });
        }

        queue.write_buffer(&self.vertex_buf, 0, bytemuck::cast_slice(verts));
        queue.write_buffer(&self.index_buf, 0, bytemuck::cast_slice(inds));
        self.vertex_count = verts.len() as u32;
        self.index_count = inds.len() as u32;
        self.origin = origin;
        self.has_mesh = true;
    }

    pub fn clear(&mut self) {
        self.has_mesh = false;
        self.vertex_count = 0;
        self.index_count = 0;
    }

    pub fn render<'a>(
        &'a mut self,
        queue: &wgpu::Queue,
        pass: &mut wgpu::RenderPass<'a>,
        view: Mat4,
        projection: Mat4,
        atlas_bind_group: &'a wgpu::BindGroup,
    ) {
        if !self.has_mesh || self.index_count == 0 || self.vertex_count == 0 {
            return;
        }
        let model = Mat4::from_translation(self.origin);
        self.shader
            .write_uniform(queue, view, projection, model, PREVIEW_ALPHA);

        pass.set_pipeline(&self.pipeline);
        pass.set_bind_group(0, self.shader.bind_group(), &[]);
        pass.set_bind_group(1, atlas_bind_group, &[]);
        pass.set_vertex_buffer(0, self.vertex_buf.slice(..));
        pass.set_index_buffer(self.index_buf.slice(..), wgpu::IndexFormat::Uint32);
        pass.draw_indexed(0..self.index_count, 0, 0..1);
    }
}
