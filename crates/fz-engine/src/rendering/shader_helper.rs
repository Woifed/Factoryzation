use std::borrow::Cow;

pub struct ShaderHelper;

impl ShaderHelper {
    pub fn load_source(path: &str) -> String {
        let full_path = crate::resource_locator::ResourceLocator::try_resolve(path)
            .unwrap_or_else(|| panic!("Shader not found: {path}"));

        std::fs::read_to_string(&full_path)
            .unwrap_or_else(|err| panic!("Failed to read shader {full_path:?}: {err}"))
    }

    pub fn compile_program(
        device: &wgpu::Device,
        vert_path: &str,
        frag_path: &str,
    ) -> (wgpu::ShaderModule, wgpu::ShaderModule) {
        let vert_source = Self::load_source(vert_path);
        let frag_source = Self::load_source(frag_path);

        let vert_module = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("vert"),
            source: wgpu::ShaderSource::Wgsl(Cow::Owned(vert_source)),
        });
        let frag_module = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("frag"),
            source: wgpu::ShaderSource::Wgsl(Cow::Owned(frag_source)),
        });

        (vert_module, frag_module)
    }
}