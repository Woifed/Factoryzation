use super::shader_helper::ShaderHelper;

pub struct ShaderProgram {
    vert_module: wgpu::ShaderModule,
    frag_module: wgpu::ShaderModule,
}

impl ShaderProgram {
    pub fn new(device: &wgpu::Device, vert_path: &str, frag_path: &str) -> Self {
        let (vert_module, frag_module) =
            ShaderHelper::compile_program(device, vert_path, frag_path);

        Self {
            vert_module,
            frag_module,
        }
    }

    pub fn vert_module(&self) -> &wgpu::ShaderModule {
        &self.vert_module
    }

    pub fn frag_module(&self) -> &wgpu::ShaderModule {
        &self.frag_module
    }
}
