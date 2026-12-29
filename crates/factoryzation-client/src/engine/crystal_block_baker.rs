use std::f32::consts::PI;

use glam::{Mat4, Vec3};

use factoryzation_common::world::{BlockId, BlockModelGeometry, BakedVariant, Vertex};
use factoryzation_engine::rendering::ModelTextureRegistry;

use crate::models::abstractions::{IMeshBuilder, IModelLoader};
use crate::models::bb_mesh_builder::BbMeshBuilder;
use crate::models::bb_model_loader::BbModelLoader;

/// Запекание `Models/Crystal.bbmodel` в чанковую геометрию (аналог
/// статического класса `CrystalBlockBaker` из C#). Модель стоит «на полу»
/// (основание в y=0): для каждого из 6 вариантов крепления поворачиваем
/// её так, чтобы основание прилегало к грани, на которую игрок ставит
/// блок. Варианты регистрируются в `BlockModelGeometry`; текстура модели —
/// через `ModelTextureRegistry`.
pub struct CrystalBlockBaker;

impl CrystalBlockBaker {
    /// Грузит модель и регистрирует 6 вариантов в `BlockModelGeometry`.
    /// Ошибки загрузки глотаются: блок останется без геометрии (не
    /// мешится), но игра продолжит работать.
    pub fn bake_geometry(texture_registry: &ModelTextureRegistry) {
        // Аналог try/catch в C#: при любой ошибке загрузки просто выходим —
        // блок останется без геометрии, но игра продолжит работать.
        let full_path = factoryzation_engine::ResourceLocator::resolve("Models/Crystal.bbmodel");
        let Ok(json) = std::fs::read_to_string(&full_path) else {
            return;
        };
        if serde_json::from_str::<serde_json::Value>(&json).is_err() {
            return;
        }
        let model = BbModelLoader::new().load_with_root_group("Models/Crystal.bbmodel", -1);

        // Текстура модели — отдельная GL-текстура (см. AGENTS.md), её нет
        // в атласе: регистрируем через реестр под именем "crystal".
        if model.has_external_texture {
            if let Some(file_path) = &model.texture_file_path {
                if !file_path.is_empty() {
                    texture_registry.register_texture(
                        "crystal",
                        file_path,
                        model.texture_width.max(0) as u32,
                        model.texture_height.max(0) as u32,
                    );
                }
            }
        } else if let Some(data) = &model.texture_data {
            if !data.is_empty() {
                texture_registry.register_texture_data(
                    "crystal",
                    data.clone(),
                    model.texture_width.max(0) as u32,
                    model.texture_height.max(0) as u32,
                );
            }
        }

        let mut builder = BbMeshBuilder::new();
        builder.build(&model);
        if builder.vertices().is_empty() {
            return;
        }

        // BbMeshBuilder наматывает грани E/W/Up/Down по часовой стрелке
        // снаружи (North/South — против). Рендереры моделей это не
        // замечают: BlockModelRenderer рисует без culling. Чанковый же
        // пайплайн отсекает задние грани, поэтому до запекания приводим
        // обход каждого треугольника в соответствие с его нормалью.
        let mut indices = builder.indices().to_vec();
        normalize_winding(builder.vertices(), &mut indices);

        // Повороты локальной системы: базовая модель растёт вдоль +Y из
        // точки (0,0,0); после центрирования (сдвиг на -0.5) поворот вокруг
        // центра сам укладывает основание на нужную грань ячейки:
        //   0:+Y (пол)   1:-Y (потолок)   2:+X   3:-X   4:+Z   5:-Z
        let rotations = [
            Mat4::IDENTITY,
            Mat4::from_rotation_x(PI),
            Mat4::from_rotation_z(-PI / 2.0),
            Mat4::from_rotation_z(PI / 2.0),
            Mat4::from_rotation_x(PI / 2.0),
            Mat4::from_rotation_x(-PI / 2.0),
        ];

        let center_shift = Vec3::new(-0.5, -0.5, -0.5);
        let src_verts = builder.vertices();
        let mut variants = Vec::with_capacity(rotations.len());
        for rotation in &rotations {
            let mut verts = Vec::with_capacity(src_verts.len());
            for sv in src_verts {
                let pos = rotation.transform_point3(sv.position + center_shift);
                let normal = rotation
                    .transform_vector3(sv.normal)
                    .normalize_or_zero();
                verts.push(Vertex::new(pos, normal, Vec3::ONE, 1.0, sv.uv));
            }
            variants.push(BakedVariant {
                vertices: verts,
                indices: indices.clone(),
            });
        }

        BlockModelGeometry::register(BlockId::Crystal, variants);
    }
}

/// Для каждого треугольника сравнивает геометрическую нормаль
/// (cross(p1-p0, p2-p0)) с сохранённой нормалью вершины и при расхождении
/// меняет местами второй и третий индекс, делая обход против часовой
/// стрелки при взгляде с внешней стороны грани.
fn normalize_winding(verts: &[crate::models::bb_mesh_builder::BbVertex], indices: &mut [u32]) {
    let mut t = 0;
    while t + 2 < indices.len() {
        let a = verts[indices[t] as usize].position;
        let b = verts[indices[t + 1] as usize].position;
        let c = verts[indices[t + 2] as usize].position;
        let geometric = (b - a).cross(c - a);
        if geometric.dot(verts[indices[t] as usize].normal) < 0.0 {
            indices.swap(t + 1, t + 2);
        }
        t += 3;
    }
}
