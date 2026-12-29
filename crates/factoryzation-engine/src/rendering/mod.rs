//! GL/wgpu-инфраструктура рендера: шейдеры, текстуры, атласы, текст, FBO.

pub mod blur_renderer;
pub mod blur_shader;
pub mod font;
pub mod frustum;
pub mod lava_texture;
pub mod model_texture_registry;
pub mod scene_fbo;
pub mod shader_helper;
pub mod shader_program;
pub mod solid_texture;
pub mod text_helper;
pub mod text_renderer;
pub mod texture_atlas;
pub mod water_texture;

pub use font::Font;
pub use frustum::Frustum;
pub use text_renderer::TextRenderer;
// Реэкспорты «плоского» API `factoryzation_engine::rendering::*`.
pub use blur_renderer::BlurRenderer;
pub use lava_texture::LavaTexture;
pub use model_texture_registry::ModelTextureRegistry;
pub use scene_fbo::SceneFbo;
pub use texture_atlas::TextureAtlas;
pub use water_texture::WaterTexture;
