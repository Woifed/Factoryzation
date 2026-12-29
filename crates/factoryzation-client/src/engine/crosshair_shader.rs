/// Шейдер прицела (аналог `CrosshairShader : ShaderProgram` из C# —
/// наследник лишь привязывал пару `crosshair.vert`/`crosshair.frag`).
///
/// WGSL-аналог той пары: вершина несёт 2D-позицию, фрагмент отдаёт
/// непрозрачный белый цвет (как `crosshair.frag`).
pub struct CrosshairShader {
    module: wgpu::ShaderModule,
}

impl CrosshairShader {
    pub const WGSL: &'static str = r#"
struct VsIn {
    @location(0) pos: vec2<f32>,
};

@vertex
fn vs_main(in: VsIn) -> @builtin(position) vec4<f32> {
    return vec4<f32>(in.pos, 0.0, 1.0);
}

@fragment
fn fs_main() -> @location(0) vec4<f32> {
    // C# crosshair.frag: outColor = vec4(1.0, 1.0, 1.0, 1.0).
    return vec4<f32>(1.0, 1.0, 1.0, 1.0);
}
"#;

    pub fn new(device: &wgpu::Device) -> Self {
        Self {
            module: device.create_shader_module(wgpu::ShaderModuleDescriptor {
                label: Some("crosshair shader"),
                source: wgpu::ShaderSource::Wgsl(Self::WGSL.into()),
            }),
        }
    }

    pub fn module(&self) -> &wgpu::ShaderModule {
        &self.module
    }
}
