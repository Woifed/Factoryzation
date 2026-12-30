use bytemuck::{Pod, Zeroable};
use wgpu::util::DeviceExt;

use glam::{Mat4, Vec3};

use super::sun_shader::SunShader;

#[repr(C)]
#[derive(Clone, Copy, Pod, Zeroable)]
struct QuadVertex {
    pos: [f32; 2],
}

/// Рендер солнца (аналог `SunRenderer` из C#): полноэкранный квад
/// (TriangleFan → TriangleStrip), без теста глубины, стандартный альфа.
pub struct SunRenderer {
    shader: SunShader,
    pipeline: wgpu::RenderPipeline,
    vertex_buf: wgpu::Buffer,
}

impl SunRenderer {
    pub fn new(device: &wgpu::Device, queue: &wgpu::Queue, format: wgpu::TextureFormat) -> Self {
        let shader = SunShader::new(device);

        // TriangleStrip: BL, BR, TL, TR. Shared edge BR–TL.
        let quad = [
            QuadVertex { pos: [-1.0, -1.0] },
            QuadVertex { pos: [1.0, -1.0] },
            QuadVertex { pos: [-1.0, 1.0] },
            QuadVertex { pos: [1.0, 1.0] },
        ];
        let vertex_buf = device.create_buffer_init(&wgpu::util::BufferInitDescriptor {
            label: Some("sun quad"),
            contents: bytemuck::cast_slice(&quad),
            usage: wgpu::BufferUsages::VERTEX,
        });

        let pipeline_layout = device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some("sun pipeline layout"),
            bind_group_layouts: &[shader.bind_group_layout()],
            push_constant_ranges: &[],
        });

        let module = shader.module();
        let pipeline = device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
            label: Some("sun pipeline"),
            layout: Some(&pipeline_layout),
            vertex: wgpu::VertexState {
                module,
                entry_point: "vs_main",
                compilation_options: Default::default(),
                buffers: &[wgpu::VertexBufferLayout {
                    array_stride: std::mem::size_of::<QuadVertex>() as u64,
                    step_mode: wgpu::VertexStepMode::Vertex,
                    attributes: &wgpu::vertex_attr_array![0 => Float32x2],
                }],
            },
            fragment: Some(wgpu::FragmentState {
                module,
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
                topology: wgpu::PrimitiveTopology::TriangleStrip,
                cull_mode: None,
                ..Default::default()
            },
            // C#: Disable(DepthTest) — не пишем глубину, compare Always
            // для совместимости с pass'ом, у которого есть depth-вложение.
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

        let _ = queue;
        Self {
            shader,
            pipeline,
            vertex_buf,
        }
    }

    #[allow(clippy::too_many_arguments)]
    pub fn render<'a>(
        &'a self,
        queue: &wgpu::Queue,
        pass: &mut wgpu::RenderPass<'a>,
        view: Mat4,
        projection: Mat4,
        sun_dir: Vec3,
        sky_color: Vec3,
        sunset_color: Vec3,
        zenith_color: Vec3,
    ) {
        let day_factor = (sun_dir.y * 2.0 + 0.5).clamp(0.0, 1.0);
        self.shader.write_params(
            queue,
            view,
            projection,
            sun_dir,
            day_factor,
            sky_color,
            sunset_color,
            zenith_color,
        );

        pass.set_pipeline(&self.pipeline);
        pass.set_bind_group(0, self.shader.bind_group(), &[]);
        pass.set_vertex_buffer(0, self.vertex_buf.slice(..));
        pass.draw(0..4, 0..1);
    }
}
