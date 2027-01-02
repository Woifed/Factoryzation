use std::sync::Arc;

use bytemuck::{Pod, Zeroable};
use glam::{Mat4, Vec3, Vec4};

use super::tracer_renderer::TRACER_SHADER;

#[repr(C)]
#[derive(Clone, Copy, Pod, Zeroable)]
struct ViewProjUniform {
    view_proj: [[f32; 4]; 4],
}

/// Вершина портала: позиция + цвет с пульсирующей альфой.
#[repr(C)]
#[derive(Clone, Copy, Pod, Zeroable)]
struct PortalVertex {
    position: [f32; 3],
    color: [f32; 4],
}

struct PortalQuad {
    vertices: [Vec3; 6],
    color: Vec4,
    age: f32,
}

/// Рендер порталов (аналог `PortalRenderer` из C#). Как и трассеры —
/// цвет с учётом пульсации пишется в вершину, весь кадр — одним draw'ом.
pub struct PortalRenderer {
    device: Arc<wgpu::Device>,
    queue: Arc<wgpu::Queue>,

    pipeline: wgpu::RenderPipeline,
    view_proj_buf: wgpu::Buffer,
    view_proj_bind_group: wgpu::BindGroup,
    vertex_buf: wgpu::Buffer,
    vertex_capacity: usize,

    portals: Vec<PortalQuad>,
    vertex_scratch: Vec<PortalVertex>,
}

impl PortalRenderer {
    pub fn new(
        device: &Arc<wgpu::Device>,
        queue: &Arc<wgpu::Queue>,
        format: wgpu::TextureFormat,
    ) -> Self {
        let shader = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("portal shader"),
            source: wgpu::ShaderSource::Wgsl(TRACER_SHADER.into()),
        });

        let view_proj_layout = device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("portal view_proj layout"),
            entries: &[wgpu::BindGroupLayoutEntry {
                binding: 0,
                visibility: wgpu::ShaderStages::VERTEX_FRAGMENT,
                ty: wgpu::BindingType::Buffer {
                    ty: wgpu::BufferBindingType::Uniform,
                    has_dynamic_offset: false,
                    min_binding_size: None,
                },
                count: None,
            }],
        });

        let pipeline_layout = device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some("portal pipeline layout"),
            bind_group_layouts: &[&view_proj_layout],
            push_constant_ranges: &[],
        });

        let pipeline = device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
            label: Some("portal pipeline"),
            layout: Some(&pipeline_layout),
            vertex: wgpu::VertexState {
                module: &shader,
                entry_point: "vs_main",
                compilation_options: Default::default(),
                buffers: &[wgpu::VertexBufferLayout {
                    array_stride: std::mem::size_of::<PortalVertex>() as u64,
                    step_mode: wgpu::VertexStepMode::Vertex,
                    attributes: &wgpu::vertex_attr_array![0 => Float32x3, 1 => Float32x4],
                }],
            },
            fragment: Some(wgpu::FragmentState {
                module: &shader,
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
                topology: wgpu::PrimitiveTopology::TriangleList,
                cull_mode: None,
                ..Default::default()
            },
            depth_stencil: Some(wgpu::DepthStencilState {
                format: wgpu::TextureFormat::Depth32Float,
                depth_write_enabled: false,
                // Reversed-Z: инвертированное сравнение (см. gl_renderer).
                depth_compare: wgpu::CompareFunction::Greater,
                stencil: wgpu::StencilState::default(),
                bias: wgpu::DepthBiasState::default(),
            }),
            multisample: wgpu::MultisampleState::default(),
            multiview: None,
        });

        let view_proj_buf = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("portal view_proj"),
            size: std::mem::size_of::<ViewProjUniform>() as u64,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        let view_proj_bind_group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("portal view_proj bind group"),
            layout: &view_proj_layout,
            entries: &[wgpu::BindGroupEntry {
                binding: 0,
                resource: view_proj_buf.as_entire_binding(),
            }],
        });

        let vertex_buf = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("portal vertices"),
            size: 1,
            usage: wgpu::BufferUsages::VERTEX | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });

        Self {
            device: Arc::clone(device),
            queue: Arc::clone(queue),
            pipeline,
            view_proj_buf,
            view_proj_bind_group,
            vertex_buf,
            vertex_capacity: 0,
            portals: Vec::new(),
            vertex_scratch: Vec::new(),
        }
    }

    pub fn set_portal(&mut self, index: usize, center: Vec3, normal: Vec3, color: Vec4) {
        let verts = generate_quad_vertices(center, normal);
        if index < self.portals.len() {
            self.portals[index] = PortalQuad {
                vertices: verts,
                color,
                age: 0.0,
            };
        } else {
            self.portals.push(PortalQuad {
                vertices: verts,
                color,
                age: 0.0,
            });
        }
    }

    pub fn clear_portal(&mut self, index: usize) {
        if index < self.portals.len() {
            self.portals.remove(index);
        }
    }

    pub fn clear_all(&mut self) {
        self.portals.clear();
    }

    pub fn update(&mut self, delta_time: f32) {
        for portal in &mut self.portals {
            portal.age += delta_time;
        }
    }

    pub fn render<'a>(&'a mut self, pass: &mut wgpu::RenderPass<'a>, view_proj: Mat4) {
        if self.portals.is_empty() {
            return;
        }

        self.queue.write_buffer(
            &self.view_proj_buf,
            0,
            bytemuck::bytes_of(&ViewProjUniform {
                view_proj: view_proj.to_cols_array_2d(),
            }),
        );

        self.vertex_scratch.clear();
        for portal in &self.portals {
            let pulse = 0.6 + 0.4 * (portal.age * 3.0).sin();
            let alpha = portal.color.w * pulse;
            // C# задаёт uColor.a = alpha и uAlpha = alpha; tracer.frag даёт uColor.a * uAlpha.
            let color = [portal.color.x, portal.color.y, portal.color.z, alpha * alpha];
            for v in &portal.vertices {
                self.vertex_scratch.push(PortalVertex {
                    position: v.to_array(),
                    color,
                });
            }
        }

        let needed = std::mem::size_of_val(self.vertex_scratch.as_slice());
        if needed > self.vertex_capacity {
            self.vertex_capacity = needed.next_power_of_two();
            self.vertex_buf = self
                .device
                .create_buffer(&wgpu::BufferDescriptor {
                    label: Some("portal vertices"),
                    size: self.vertex_capacity as u64,
                    usage: wgpu::BufferUsages::VERTEX | wgpu::BufferUsages::COPY_DST,
                    mapped_at_creation: false,
                });
        }
        self.queue
            .write_buffer(&self.vertex_buf, 0, bytemuck::cast_slice(&self.vertex_scratch));

        pass.set_pipeline(&self.pipeline);
        pass.set_bind_group(0, &self.view_proj_bind_group, &[]);
        pass.set_vertex_buffer(0, self.vertex_buf.slice(..));
        pass.draw(0..self.vertex_scratch.len() as u32, 0..1);
    }

    pub fn dispose(&mut self) {
        self.portals.clear();
        self.vertex_scratch.clear();
    }
}

fn generate_quad_vertices(center: Vec3, normal: Vec3) -> [Vec3; 6] {
    const PW: f32 = 0.5;
    const PH: f32 = 1.0;

    let abs_y = normal.y.abs();
    let abs_x = normal.x.abs();
    let (right, up) = if abs_y > 0.5 {
        (Vec3::X, Vec3::Z)
    } else if abs_x > 0.5 {
        (Vec3::Z, Vec3::Y)
    } else {
        (Vec3::X, Vec3::Y)
    };

    let v0 = center - right * PW - up * PH;
    let v1 = center + right * PW - up * PH;
    let v2 = center + right * PW + up * PH;
    let v3 = center - right * PW + up * PH;
    [v0, v1, v2, v0, v2, v3]
}
