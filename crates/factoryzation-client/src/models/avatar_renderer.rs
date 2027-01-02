use std::collections::HashMap;
use std::sync::Arc;

use glam::{Mat4, Vec3};
use wgpu::util::DeviceExt;

use factoryzation_engine::rendering::ModelTextureRegistry;

use super::abstractions::IMeshBuilder;
use super::bb_mesh_builder::BbMeshBuilder;
use super::bb_model_loader::BbModelLoader;
use super::block_model_renderer::{ItemPipeline, ModelUniform, MAX_UNIFORM_DRAWS};
use super::model_texture::register_model_texture;

/// Имя аватара по умолчанию (файл в `Avatars/`).
pub const DEFAULT_AVATAR: &str = "LucasDust.bbmodel";

/// Высота модели аватара в мировых единицах (совпадает с высотой
/// коллизии игрока).
const AVATAR_HEIGHT: f32 = 1.8;

/// Один экземпляр аватара для отрисовки в кадре.
#[derive(Clone, Debug)]
pub struct AvatarInstance {
    /// Позиция ступней игрока в мире.
    pub position: Vec3,
    /// Поворот игрока (yaw в градусах, как в `CMoveInput`).
    pub yaw_deg: f32,
    /// Имя файла в `Avatars/`.
    pub avatar: String,
}

struct AvatarMesh {
    #[allow(dead_code)]
    vertex_buffer: wgpu::Buffer,
    #[allow(dead_code)]
    index_buffer: wgpu::Buffer,
    index_count: u32,
    texture_bind: wgpu::BindGroup,
    center: Vec3,
    scale: f32,
}

/// Рендер аватаров игроков (bbmodel из каталога `Avatars/`).
///
/// Модели загружаются лениво при первом появлении имени, кэшируются как
/// статические GPU-меши (без анимации) и рисуются через общий `ItemPipeline`.
pub struct AvatarRenderer {
    item: ItemPipeline,
    texture_registry: Arc<ModelTextureRegistry>,
    /// `None` — модель не найдена/не загрузилась (не пытаемся повторно).
    avatars: HashMap<String, Option<AvatarMesh>>,
}

impl AvatarRenderer {
    pub fn new(
        device: &Arc<wgpu::Device>,
        queue: &Arc<wgpu::Queue>,
        format: wgpu::TextureFormat,
        texture_registry: Arc<ModelTextureRegistry>,
    ) -> Self {
        Self {
            item: ItemPipeline::new(device, queue, format),
            texture_registry,
            avatars: HashMap::new(),
        }
    }

    fn sanitize_name(name: &str) -> Option<&str> {
        let trimmed = name.trim();
        if trimmed.is_empty()
            || trimmed.len() > 128
            || trimmed.contains('/')
            || trimmed.contains('\\')
            || trimmed.contains("..")
            || !trimmed.to_ascii_lowercase().ends_with(".bbmodel")
        {
            return None;
        }
        Some(trimmed)
    }

    /// Загружает модели для перечисленных имён (и дефолтную как fallback).
    pub fn prepare<'a>(&mut self, names: impl IntoIterator<Item = &'a str>) {
        for name in names {
            self.ensure_loaded(name);
            if name != DEFAULT_AVATAR {
                self.ensure_loaded(DEFAULT_AVATAR);
            }
        }
    }

    fn ensure_loaded(&mut self, name: &str) {
        if self.avatars.contains_key(name) {
            return;
        }
        let mesh = Self::sanitize_name(name).and_then(|n| self.load_mesh(n));
        self.avatars.insert(name.to_string(), mesh);
    }

    fn load_mesh(&mut self, name: &str) -> Option<AvatarMesh> {
        let rel = format!("Avatars/{name}");
        let path = factoryzation_engine::ResourceLocator::try_resolve(&rel)?;
        let json = std::fs::read_to_string(path).ok()?;
        // parse_json паникует на битом JSON — проверяем заранее.
        if serde_json::from_str::<serde_json::Value>(&json).is_err() {
            eprintln!("[AvatarRenderer] invalid bbmodel: {rel}");
            return None;
        }
        let model = BbModelLoader::parse_json(&json, -1);

        let mut mesh = BbMeshBuilder::new();
        mesh.build(&model);
        if mesh.vertex_count() == 0 || mesh.index_count() == 0 {
            eprintln!("[AvatarRenderer] empty mesh: {rel}");
            return None;
        }

        let mut min = Vec3::splat(f32::MAX);
        let mut max = Vec3::splat(f32::MIN);
        for v in mesh.vertices() {
            min = min.min(v.position);
            max = max.max(v.position);
        }
        let height = max.y - min.y;
        let scale = if height > 0.001 {
            AVATAR_HEIGHT / height
        } else {
            1.0
        };
        // Ступни модели ставим в позицию игрока, центрируем по X/Z.
        let center = Vec3::new((min.x + max.x) * 0.5, min.y, (min.z + max.z) * 0.5);

        let texture_name = register_model_texture(&self.texture_registry, &model);
        let texture = self.texture_registry.get_or_load_texture(
            &self.item.device,
            &self.item.queue,
            &texture_name,
        );
        let texture_bind = self.item.make_texture_bind_group(&texture);

        let vertex_buffer =
            self.item
                .device
                .create_buffer_init(&wgpu::util::BufferInitDescriptor {
                    label: Some("avatar vertex buffer"),
                    contents: bytemuck::cast_slice(mesh.vertices()),
                    usage: wgpu::BufferUsages::VERTEX,
                });
        let index_buffer =
            self.item
                .device
                .create_buffer_init(&wgpu::util::BufferInitDescriptor {
                    label: Some("avatar index buffer"),
                    contents: bytemuck::cast_slice(mesh.indices()),
                    usage: wgpu::BufferUsages::INDEX,
                });

        let index_count = mesh.index_count() as u32;
        mesh.dispose();

        Some(AvatarMesh {
            vertex_buffer,
            index_buffer,
            index_count,
            texture_bind,
            center,
            scale,
        })
    }

    /// Есть ли готовая модель для имени (с откатом на дефолтный аватар).
    pub fn has_avatar(&self, name: &str) -> bool {
        if self.avatars.get(name).map(|m| m.is_some()).unwrap_or(false) {
            return true;
        }
        name != DEFAULT_AVATAR
            && self
                .avatars
                .get(DEFAULT_AVATAR)
                .map(|m| m.is_some())
                .unwrap_or(false)
    }

    pub fn render<'a>(
        &'a self,
        pass: &mut wgpu::RenderPass<'a>,
        view_proj: Mat4,
        instances: &[AvatarInstance],
    ) {
        if instances.is_empty() {
            return;
        }
        self.item.write_view_proj(view_proj);

        let mut draws: Vec<(&AvatarMesh, usize)> = Vec::new();
        let mut uniforms: Vec<ModelUniform> = Vec::new();
        for inst in instances {
            if uniforms.len() >= MAX_UNIFORM_DRAWS {
                break;
            }
            let mesh = self
                .avatars
                .get(&inst.avatar)
                .and_then(|m| m.as_ref())
                .or_else(|| self.avatars.get(DEFAULT_AVATAR).and_then(|m| m.as_ref()));
            let Some(mesh) = mesh else {
                continue;
            };
            // Модель Blockbench смотрит в -Z; yaw=0 в игре — +Z.
            let rot = Mat4::from_rotation_y((180.0 - inst.yaw_deg).to_radians());
            let scale = Mat4::from_scale(Vec3::splat(mesh.scale));
            let center = Mat4::from_translation(-mesh.center);
            let lift = Mat4::from_translation(inst.position);
            let model = lift * rot * scale * center;
            uniforms.push(ModelUniform::new(model, false));
            draws.push((mesh, uniforms.len() - 1));
        }
        if draws.is_empty() {
            return;
        }
        self.item.write_models(&uniforms);

        let this: &'a Self = self;
        this.item.bind_frame(pass, false);
        for (mesh, draw_index) in draws {
            this.item.draw(
                pass,
                &mesh.texture_bind,
                &mesh.vertex_buffer,
                &mesh.index_buffer,
                mesh.index_count,
                draw_index,
            );
        }
    }
}
