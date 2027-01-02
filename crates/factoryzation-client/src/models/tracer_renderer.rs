use std::sync::Arc;

use bytemuck::{Pod, Zeroable};
use glam::{Mat4, Vec3, Vec4};

const DEFAULT_LIFE: f32 = 0.08;

/// WGSL-шейдер линий/треугольников с цветом вершины (трассеры и порталы).
pub(crate) const TRACER_SHADER: &str = r#"
struct ViewProj {
    view_proj: mat4x4<f32>,
};
@group(0) @binding(0) var<uniform> u_view_proj: ViewProj;

struct VsIn {
    @location(0) position: vec3<f32>,
    @location(1) color: vec4<f32>,
};

struct VsOut {
    @builtin(position) clip: vec4<f32>,
    @location(0) color: vec4<f32>,
};

@vertex
fn vs_main(in: VsIn) -> VsOut {
    var out: VsOut;
    out.clip = u_view_proj.view_proj * vec4<f32>(in.position, 1.0);
    out.color = in.color;
    return out;
}

@fragment
fn fs_main(in: VsOut) -> @location(0) vec4<f32> {
    return in.color;
}
"#;

#[repr(C)]
#[derive(Clone, Copy, Pod, Zeroable)]
struct ViewProjUniform {
    view_proj: [[f32; 4]; 4],
}

/// Вершина линии: позиция + цвет с уже умноженной на остаток жизни альфой.
#[repr(C)]
#[derive(Clone, Copy, Pod, Zeroable)]
struct TracerVertex {
    position: [f32; 3],
    color: [f32; 4],
}

struct Tracer {
    start: Vec3,
    end: Vec3,
    life: f32,
    max_life: f32,
    color: Vec4,
}

/// Рендер трассеров выстрелов (аналог `TracerRenderer` из C#). Вместо
/// отдельного uniform-вызова на каждую линию (как в C#) цвет с альфой
/// жизни кладётся в вершину — весь кадр рисуется ОДНИМ draw'ом.
pub struct TracerRenderer {
    device: Arc<wgpu::Device>,
    queue: Arc<wgpu::Queue>,

    pipeline: wgpu::RenderPipeline,
    view_proj_buf: wgpu::Buffer,
    view_proj_bind_group: wgpu::BindGroup,
    vertex_buf: wgpu::Buffer,
    vertex_capacity: usize,

    tracers: Vec<Tracer>,
    vertex_scratch: Vec<TracerVertex>,
}

impl TracerRenderer {
    pub fn new(
        device: &Arc<wgpu::Device>,
        queue: &Arc<wgpu::Queue>,
        format: wgpu::TextureFormat,
    ) -> Self {
        let shader = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("tracer shader"),
            source: wgpu::ShaderSource::Wgsl(TRACER_SHADER.into()),
        });

        let view_proj_layout = device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("tracer view_proj layout"),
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
            label: Some("tracer pipeline layout"),
            bind_group_layouts: &[&view_proj_layout],
            push_constant_ranges: &[],
        });

        let pipeline = device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
            label: Some("tracer pipeline"),
            layout: Some(&pipeline_layout),
            vertex: wgpu::VertexState {
                module: &shader,
                entry_point: "vs_main",
                compilation_options: Default::default(),
                buffers: &[wgpu::VertexBufferLayout {
                    array_stride: std::mem::size_of::<TracerVertex>() as u64,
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
                topology: wgpu::PrimitiveTopology::LineList,
                ..Default::default()
            },
            // DepthMask(false): трассеры пишут глубину, но не читают её.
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
            label: Some("tracer view_proj"),
            size: std::mem::size_of::<ViewProjUniform>() as u64,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        let view_proj_bind_group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("tracer view_proj bind group"),
            layout: &view_proj_layout,
            entries: &[wgpu::BindGroupEntry {
                binding: 0,
                resource: view_proj_buf.as_entire_binding(),
            }],
        });

        let vertex_capacity = 0;
        let vertex_buf = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("tracer vertices"),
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
            vertex_capacity,
            tracers: Vec::new(),
            vertex_scratch: Vec::new(),
        }
    }

    pub fn spawn(&mut self, start: Vec3, end: Vec3, color: Vec4, life: f32) {
        self.tracers.push(Tracer {
            start,
            end,
            life,
            max_life: life,
            color,
        });
    }

    pub fn spawn_default(&mut self, start: Vec3, end: Vec3, color: Vec4) {
        self.spawn(start, end, color, DEFAULT_LIFE);
    }

    pub fn update(&mut self, delta_time: f32) {
        let mut i = self.tracers.len();
        while i > 0 {
            i -= 1;
            self.tracers[i].life -= delta_time;
            if self.tracers[i].life <= 0.0 {
                self.tracers.remove(i);
            }
        }
    }

    pub fn render<'a>(&'a mut self, pass: &mut wgpu::RenderPass<'a>, view_proj: Mat4) {
        if self.tracers.is_empty() {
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
        for tracer in &self.tracers {
            let a = (tracer.life / tracer.max_life).clamp(0.0, 1.0);
            let color = [
                tracer.color.x,
                tracer.color.y,
                tracer.color.z,
                tracer.color.w * a,
            ];
            self.vertex_scratch.push(TracerVertex {
                position: tracer.start.to_array(),
                color,
            });
            self.vertex_scratch.push(TracerVertex {
                position: tracer.end.to_array(),
                color,
            });
        }

        let needed = std::mem::size_of_val(self.vertex_scratch.as_slice());
        if needed > self.vertex_capacity {
            self.vertex_capacity = needed.next_power_of_two();
            self.vertex_buf = self
                .device
                .create_buffer(&wgpu::BufferDescriptor {
                    label: Some("tracer vertices"),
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
        self.tracers.clear();
        self.vertex_scratch.clear();
    }
}
