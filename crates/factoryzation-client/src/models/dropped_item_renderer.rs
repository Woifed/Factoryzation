use wgpu::util::DeviceExt;
use std::collections::HashMap;
use std::sync::Arc;

use glam::{Mat4, Vec3};

use factoryzation_common::ecs::components::CDroppedItemRender;
use factoryzation_common::items::ItemId;

use super::abstractions::IMeshBuilder;
use super::bb_mesh_builder::BbMeshBuilder;
use super::bb_model_loader::BbModelLoader;
use super::block_model_renderer::{ItemPipeline, ModelUniform, MAX_UNIFORM_DRAWS};
use super::model_cache::ModelCache;

use factoryzation_engine::rendering::ModelTextureRegistry;

struct GpuMesh {
    #[allow(dead_code)]
    vertex_buffer: wgpu::Buffer,
    #[allow(dead_code)]
    index_buffer: wgpu::Buffer,
    index_count: u32,
}

struct ModelInfo {
    center: Vec3,
    scale: f32,
}

/// Рендер выпавших предметов-предметов (например, оружия) лежащими в мире
/// вращающимися 3D-моделями по Blockbench-модели и текстуре предмета
/// (аналог `DroppedItemRenderer` из C#). Блочные дропы рисует `GLRenderer`
/// отдельно как текстурированные кубы.
pub struct DroppedItemRenderer {
    item: ItemPipeline,

    model_cache: ModelCache,
    texture_registry: Arc<ModelTextureRegistry>,

    item_texture_names: HashMap<ItemId, String>,
    gpu_buffers: HashMap<ItemId, GpuMesh>,
    model_info: HashMap<ItemId, ModelInfo>,
    texture_bind_groups: HashMap<String, wgpu::BindGroup>,

    uniform_scratch: Vec<ModelUniform>,
}

impl DroppedItemRenderer {
    pub fn new(
        device: &Arc<wgpu::Device>,
        queue: &Arc<wgpu::Queue>,
        format: wgpu::TextureFormat,
        texture_registry: Arc<ModelTextureRegistry>,
    ) -> Self {
        Self {
            item: ItemPipeline::new(device, queue, format),
            model_cache: ModelCache::new(Box::new(BbModelLoader::new())),
            texture_registry,
            item_texture_names: HashMap::new(),
            gpu_buffers: HashMap::new(),
            model_info: HashMap::new(),
            texture_bind_groups: HashMap::new(),
            uniform_scratch: Vec::new(),
        }
    }

    pub fn load_item(&mut self, item_id: ItemId, model_path: &str) {
        if self.gpu_buffers.contains_key(&item_id) {
            return;
        }

        let model = self.model_cache.get_or_load(model_path, -1);

        let mut mesh = BbMeshBuilder::new();
        mesh.build(&model);

        let mut min = Vec3::splat(f32::MAX);
        let mut max = Vec3::splat(f32::MIN);
        for v in mesh.vertices() {
            min = min.min(v.position);
            max = max.max(v.position);
        }
        let center = (min + max) * 0.5;
        let span = (max.x - min.x).max(max.y - min.y).max(max.z - min.z);
        let scale = if span > 1e-4 { 0.0875 / span } else { 1.0 };

        let mut texture_name = model.name.clone();
        if model.has_external_texture {
            if let Some(file_path) = &model.texture_file_path {
                if !file_path.is_empty() {
                    texture_name = file_path.clone();
                    self.texture_registry.register_texture(
                        &texture_name,
                        file_path,
                        model.texture_width.max(0) as u32,
                        model.texture_height.max(0) as u32,
                    );
                }
            }
        } else if let Some(data) = &model.texture_data {
            if !data.is_empty() {
                self.texture_registry.register_texture_data(
                    &texture_name,
                    data.clone(),
                    model.texture_width.max(0) as u32,
                    model.texture_height.max(0) as u32,
                );
            }
        }

        self.item_texture_names.insert(item_id, texture_name.clone());
        self.model_info.insert(
            item_id,
            ModelInfo { center, scale },
        );

        self.upload_mesh(item_id, &mesh);

        if !self.texture_bind_groups.contains_key(&texture_name) {
            let texture = self
                .texture_registry
                .get_or_load_texture(&self.item.device, &self.item.queue, &texture_name);
            let bind_group = self.item.make_texture_bind_group(&texture);
            self.texture_bind_groups.insert(texture_name, bind_group);
        }
        mesh.dispose();
    }

    pub fn render_items<'a>(
        &'a mut self,
        pass: &mut wgpu::RenderPass<'a>,
        items: &[CDroppedItemRender],
        view_proj: Mat4,
    ) {
        let any = items.iter().any(|it| {
            it.item != ItemId::None && self.gpu_buffers.contains_key(&it.item)
        });
        if !any {
            return;
        }

        self.item.write_view_proj(view_proj);

        self.uniform_scratch.clear();
        // (предмет, привязка его текстуры) — займ памяти на весь кадр.
        let mut draws: Vec<(ItemId, String)> = Vec::new();

        'outer: for it in items {
            if !it.visible || it.item == ItemId::None {
                continue;
            }
            if !self.gpu_buffers.contains_key(&it.item) {
                continue;
            }
            let Some(texture_name) = self.item_texture_names.get(&it.item) else {
                continue;
            };
            if !self.texture_bind_groups.contains_key(texture_name) {
                continue;
            }
            let Some(info) = self.model_info.get(&it.item) else {
                continue;
            };

            let bob = (it.age * 3.0).sin() * 0.06;
            let rot = Mat4::from_rotation_y(it.age * 2.0);
            let scale = Mat4::from_scale(Vec3::splat(info.scale));
            let center = Mat4::from_translation(-info.center);
            let lift = Mat4::from_translation(it.position + Vec3::new(0.0, bob + 0.25, 0.0));
            // C#: center * scale * rot * lift (row-vector) → обратный порядок.
            let base_model = lift * rot * scale * center;

            let c = it.count.clamp(1, 64);
            let render_count = 1 + (c - 1) / 10;

            for s in 0..render_count {
                if self.uniform_scratch.len() >= MAX_UNIFORM_DRAWS {
                    break 'outer;
                }
                let model = if s > 0 {
                    let a = s as f32 * 2.399_963_2;
                    let r = 0.05 * (s as f32).sqrt();
                    let offset = Vec3::new(a.cos() * r, s as f32 * 0.02, a.sin() * r);
                    // C#: CreateTranslation(offset) * baseModel → base * T.
                    base_model * Mat4::from_translation(offset)
                } else {
                    base_model
                };

                self.uniform_scratch.push(ModelUniform::new(model, false));
                draws.push((it.item, texture_name.clone()));
            }
        }

        if draws.is_empty() {
            return;
        }

        let count = self.item.write_models(&self.uniform_scratch);

        let this: &'a Self = &*self;
        this.item.bind_frame(pass, false);

        for (i, (item_id, texture_name)) in draws.iter().take(count).enumerate() {
            let Some(buffers) = this.gpu_buffers.get(item_id) else {
                continue;
            };
            let Some(texture_bind) = this.texture_bind_groups.get(texture_name) else {
                continue;
            };

            this.item.draw(
                pass,
                texture_bind,
                &buffers.vertex_buffer,
                &buffers.index_buffer,
                buffers.index_count,
                i,
            );
        }
    }

    fn upload_mesh(&mut self, item_id: ItemId, mesh: &BbMeshBuilder) {
        if mesh.vertex_count() == 0 {
            return;
        }

        let vertex_buffer = self
            .item
            .device
            .create_buffer_init(&wgpu::util::BufferInitDescriptor {
                label: Some("dropped item vertex buffer"),
                contents: bytemuck::cast_slice(mesh.vertices()),
                usage: wgpu::BufferUsages::VERTEX,
            });
        let index_buffer = self
            .item
            .device
            .create_buffer_init(&wgpu::util::BufferInitDescriptor {
                label: Some("dropped item index buffer"),
                contents: bytemuck::cast_slice(mesh.indices()),
                usage: wgpu::BufferUsages::INDEX,
            });

        self.gpu_buffers.insert(
            item_id,
            GpuMesh {
                vertex_buffer,
                index_buffer,
                index_count: mesh.index_count() as u32,
            },
        );
    }

    pub fn dispose(&mut self) {
        self.gpu_buffers.clear();
        self.texture_bind_groups.clear();
    }
}
