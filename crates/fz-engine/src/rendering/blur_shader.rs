/// Юниформы пост-эффекта размытия (аналог `BlurShader` из C#).
///
/// В OpenGL юниформы задавались через `Gl.Uniform*` по локации; в wgpu/Vulkan
/// локаций нет — все значения собираются в [`BlurUniforms`] и одним блоком
/// записываются в uniform-буфер (bind group 0, binding 0 шейдера `blur`).
#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub struct BlurUniforms {
    pub resolution: [f32; 2],
    pub blur: f32,
    pub near: f32,
    pub far: f32,
    pub max_radius: f32,
    pub time: f32,
    /// Текстурные юниты (GL) заменены на индексы текстур в bind group.
    pub scene_index: u32,
    pub depth_index: u32,
    /// Хвост до 16-байтовой кратности WGSL uniform-структуры (size = 48).
    pub _pad: [f32; 3],
}

/// Обёртка над шейдером блюра: хранит текущие значения юниформ.
pub struct BlurShader {
    uniforms: BlurUniforms,
}

impl Default for BlurShader {
    fn default() -> Self {
        Self::new()
    }
}

impl BlurShader {
    pub fn new() -> Self {
        Self {
            uniforms: BlurUniforms::default(),
        }
    }

    /// Аналог `SetScene(unit)` — индекс текстуры сцены в bind group.
    pub fn set_scene(&mut self, index: u32) {
        self.uniforms.scene_index = index;
    }

    /// Аналог `SetDepth(unit)` — индекс текстуры глубины в bind group.
    pub fn set_depth(&mut self, index: u32) {
        self.uniforms.depth_index = index;
    }

    pub fn set_resolution(&mut self, w: f32, h: f32) {
        self.uniforms.resolution = [w, h];
    }

    pub fn set_blur(&mut self, blur: f32) {
        self.uniforms.blur = blur;
    }

    pub fn set_near(&mut self, near: f32) {
        self.uniforms.near = near;
    }

    pub fn set_far(&mut self, far: f32) {
        self.uniforms.far = far;
    }

    pub fn set_max_radius(&mut self, radius: f32) {
        self.uniforms.max_radius = radius;
    }

    pub fn set_time(&mut self, time: f32) {
        self.uniforms.time = time;
    }

    pub fn uniforms(&self) -> &BlurUniforms {
        &self.uniforms
    }

    /// Данные для `queue.write_buffer` в uniform-буфер.
    pub fn uniform_bytes(&self) -> &[u8] {
        // SAFETY: BlurUniforms — repr(C), POD без внутренних ссылок.
        unsafe {
            std::slice::from_raw_parts(
                (&self.uniforms as *const BlurUniforms).cast::<u8>(),
                std::mem::size_of::<BlurUniforms>(),
            )
        }
    }
}
