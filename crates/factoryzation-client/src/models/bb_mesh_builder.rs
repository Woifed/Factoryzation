use glam::{Vec2, Vec3};

use super::bb_math_helper::BbMathHelper;
use super::bb_model_data::{BbElement, BbFace, BbMeshData, BbModelData};
use super::abstractions::IMeshBuilder;

/// Вершина bbmodel-меша (аналог `BbVertex` из C#, stride 32 байта).
#[repr(C)]
#[derive(Clone, Copy, Debug, Default, bytemuck::Pod, bytemuck::Zeroable)]
pub struct BbVertex {
    pub position: Vec3,
    pub normal: Vec3,
    pub uv: Vec2,
}

impl BbVertex {
    pub const STRIDE: u32 = 32;

    pub fn new(position: Vec3, normal: Vec3, uv: Vec2) -> Self {
        Self {
            position,
            normal,
            uv,
        }
    }
}

/// Строитель меша из bbmodel-данных (аналог `BbMeshBuilder` из C#).
pub struct BbMeshBuilder {
    vertices: Vec<BbVertex>,
    indices: Vec<u32>,
    /// Копия вершин после `build` — база для скелетной анимации.
    pub(crate) base_vertices: Vec<BbVertex>,
    /// Начало вершин каждого элемента (для поиска диапазона по element index).
    pub(crate) element_vertex_ranges: Vec<usize>,
}

impl Default for BbMeshBuilder {
    fn default() -> Self {
        Self::new()
    }
}

impl BbMeshBuilder {
    pub fn new() -> Self {
        Self {
            vertices: Vec::new(),
            indices: Vec::new(),
            base_vertices: Vec::new(),
            element_vertex_ranges: Vec::new(),
        }
    }

    pub fn base_vertices(&self) -> &[BbVertex] {
        &self.base_vertices
    }

    pub fn element_vertex_ranges(&self) -> &[usize] {
        &self.element_vertex_ranges
    }

    fn build_cube(
        elem: &BbElement,
        vertices: &mut Vec<BbVertex>,
        indices: &mut Vec<u32>,
        vertex_offset: &mut u32,
        tex_w: i32,
        tex_h: i32,
    ) {
        const SCALE: f32 = 1.0 / 16.0;

        let mut from = elem.from * SCALE;
        let mut to = elem.to * SCALE;
        let inflate = elem.inflate * SCALE;

        from -= Vec3::new(inflate, inflate, inflate);
        to += Vec3::new(inflate, inflate, inflate);

        let size = to - from;
        if size.x <= 0.0 || size.y <= 0.0 || size.z <= 0.0 {
            return;
        }

        let elem_origin = elem.origin * SCALE;
        let has_elem_rotation = elem.rotation != Vec3::ZERO;
        let elem_rot_matrix = if has_elem_rotation {
            BbMathHelper::create_from_euler_degrees(elem.rotation)
        } else {
            glam::Mat4::IDENTITY
        };

        let (fx, fy, fz) = (from.x, from.y, from.z);
        let (tx, ty, tz) = (to.x, to.y, to.z);

        let faces = &elem.faces;

        Self::add_face(
            vertices, indices, vertex_offset, tex_w, tex_h,
            &faces.north, Vec3::new(0.0, 0.0, -1.0),
            Vec3::new(fx, ty, fz), Vec3::new(tx, ty, fz),
            Vec3::new(tx, fy, fz), Vec3::new(fx, fy, fz),
            &elem_rot_matrix, elem_origin, has_elem_rotation,
        );
        Self::add_face(
            vertices, indices, vertex_offset, tex_w, tex_h,
            &faces.south, Vec3::new(0.0, 0.0, 1.0),
            Vec3::new(tx, ty, tz), Vec3::new(fx, ty, tz),
            Vec3::new(fx, fy, tz), Vec3::new(tx, fy, tz),
            &elem_rot_matrix, elem_origin, has_elem_rotation,
        );
        Self::add_face(
            vertices, indices, vertex_offset, tex_w, tex_h,
            &faces.east, Vec3::new(1.0, 0.0, 0.0),
            Vec3::new(tx, ty, tz), Vec3::new(tx, ty, fz),
            Vec3::new(tx, fy, fz), Vec3::new(tx, fy, tz),
            &elem_rot_matrix, elem_origin, has_elem_rotation,
        );
        Self::add_face(
            vertices, indices, vertex_offset, tex_w, tex_h,
            &faces.west, Vec3::new(-1.0, 0.0, 0.0),
            Vec3::new(fx, ty, fz), Vec3::new(fx, ty, tz),
            Vec3::new(fx, fy, tz), Vec3::new(fx, fy, fz),
            &elem_rot_matrix, elem_origin, has_elem_rotation,
        );
        Self::add_face(
            vertices, indices, vertex_offset, tex_w, tex_h,
            &faces.up, Vec3::new(0.0, 1.0, 0.0),
            Vec3::new(fx, ty, fz), Vec3::new(tx, ty, fz),
            Vec3::new(tx, ty, tz), Vec3::new(fx, ty, tz),
            &elem_rot_matrix, elem_origin, has_elem_rotation,
        );
        Self::add_face(
            vertices, indices, vertex_offset, tex_w, tex_h,
            &faces.down, Vec3::new(0.0, -1.0, 0.0),
            Vec3::new(fx, fy, tz), Vec3::new(tx, fy, tz),
            Vec3::new(tx, fy, fz), Vec3::new(fx, fy, fz),
            &elem_rot_matrix, elem_origin, has_elem_rotation,
        );
    }

    /// Строит mesh-элемент (произвольные вершины/грани с per-vertex UV).
    /// вершины в `BbMeshData` заданы локально относительно `elem.origin`,
    /// а `elem.origin` здесь уже сдвинут на `-parent_bone.origin`.
    fn build_mesh(
        elem: &BbElement,
        mesh: &BbMeshData,
        vertices: &mut Vec<BbVertex>,
        indices: &mut Vec<u32>,
        vertex_offset: &mut u32,
        tex_w: i32,
        tex_h: i32,
    ) {
        const SCALE: f32 = 1.0 / 16.0;

        let origin = elem.origin * SCALE;
        let has_elem_rotation = elem.rotation != Vec3::ZERO;
        let elem_rot_matrix = if has_elem_rotation {
            BbMathHelper::create_from_euler_degrees(elem.rotation)
        } else {
            glam::Mat4::IDENTITY
        };

        for face in &mesh.faces {
            if face.vertices.len() < 3 {
                continue;
            }
            let mut points: Vec<Vec3> = Vec::with_capacity(face.vertices.len());
            let mut uvs: Vec<Vec2> = Vec::with_capacity(face.vertices.len());
            let mut valid = true;
            for (i, &vertex_index) in face.vertices.iter().enumerate() {
                let Some(v) = mesh.vertices.get(vertex_index as usize) else {
                    valid = false;
                    break;
                };
                let local = *v * SCALE;
                let rotated = if has_elem_rotation {
                    elem_rot_matrix.transform_vector3(local)
                } else {
                    local
                };
                points.push(origin + rotated);
                let uv = face.uvs.get(i).copied().unwrap_or([0.0, 0.0]);
                uvs.push(Vec2::new(uv[0] / tex_w as f32, uv[1] / tex_h as f32));
            }
            if !valid {
                continue;
            }

            let normal = (points[1] - points[0])
                .cross(points[2] - points[0])
                .normalize_or_zero();

            // Триангулируем веером из первой вершины.
            for i in 1..points.len() - 1 {
                for (point, uv) in [
                    (points[0], uvs[0]),
                    (points[i], uvs[i]),
                    (points[i + 1], uvs[i + 1]),
                ] {
                    let v = *vertex_offset;
                    vertices.push(BbVertex::new(point, normal, uv));
                    indices.push(v);
                    *vertex_offset += 1;
                }
            }
        }
    }

    fn rotate_vertex(pos: Vec3, rot_matrix: &glam::Mat4, origin: Vec3) -> Vec3 {
        let p = pos - origin;
        let p = rot_matrix.transform_point3(p);
        p + origin
    }

    #[allow(clippy::too_many_arguments)]
    fn add_face(
        vertices: &mut Vec<BbVertex>,
        indices: &mut Vec<u32>,
        vertex_offset: &mut u32,
        tex_w: i32,
        tex_h: i32,
        face: &BbFace,
        normal: Vec3,
        mut p0: Vec3,
        mut p1: Vec3,
        mut p2: Vec3,
        mut p3: Vec3,
        elem_rot_matrix: &glam::Mat4,
        elem_origin: Vec3,
        has_elem_rotation: bool,
    ) {
        let uv = face.uv;
        let u0 = uv[0] / tex_w as f32;
        let v0 = uv[1] / tex_h as f32;
        let u1 = uv[2] / tex_w as f32;
        let v1 = uv[3] / tex_h as f32;

        if u0 == u1 || v0 == v1 {
            return;
        }

        let mut normal = normal;
        if has_elem_rotation {
            p0 = Self::rotate_vertex(p0, elem_rot_matrix, elem_origin);
            p1 = Self::rotate_vertex(p1, elem_rot_matrix, elem_origin);
            p2 = Self::rotate_vertex(p2, elem_rot_matrix, elem_origin);
            p3 = Self::rotate_vertex(p3, elem_rot_matrix, elem_origin);
            normal = elem_rot_matrix
                .transform_vector3(normal)
                .normalize_or_zero();
        }

        let v = *vertex_offset;

        vertices.push(BbVertex::new(p0, normal, Vec2::new(u0, v0)));
        vertices.push(BbVertex::new(p1, normal, Vec2::new(u1, v0)));
        vertices.push(BbVertex::new(p2, normal, Vec2::new(u1, v1)));
        vertices.push(BbVertex::new(p0, normal, Vec2::new(u0, v0)));
        vertices.push(BbVertex::new(p2, normal, Vec2::new(u1, v1)));
        vertices.push(BbVertex::new(p3, normal, Vec2::new(u0, v1)));

        indices.push(v);
        indices.push(v + 1);
        indices.push(v + 2);
        indices.push(v + 3);
        indices.push(v + 4);
        indices.push(v + 5);

        *vertex_offset += 6;
    }
}

impl IMeshBuilder for BbMeshBuilder {
    fn build(&mut self, model: &BbModelData) {
        let mut vertices: Vec<BbVertex> = Vec::new();
        let mut indices: Vec<u32> = Vec::new();
        let mut vertex_offset: u32 = 0;

        let tex_w = if model.texture_width > 0 {
            model.texture_width
        } else {
            64
        };
        let tex_h = if model.texture_height > 0 {
            model.texture_height
        } else {
            64
        };

        let mut elem_ranges: Vec<usize> = Vec::new();

        for elem in &model.elements {
            if elem.hidden {
                elem_ranges.push(vertices.len());
                continue;
            }
            let mut parent_origin_bb = Vec3::ZERO;
            let parent_uuid = elem.parent_bone_uuid.as_deref().unwrap_or("");
            if !parent_uuid.is_empty() {
                for bone in &model.bones {
                    if bone.uuid == parent_uuid {
                        parent_origin_bb = bone.origin;
                        break;
                    }
                }
            }

            let local_elem = BbElement {
                uuid: elem.uuid.clone(),
                name: elem.name.clone(),
                from: elem.from - parent_origin_bb,
                to: elem.to - parent_origin_bb,
                origin: elem.origin - parent_origin_bb,
                rotation: elem.rotation,
                inflate: elem.inflate,
                parent_bone_uuid: elem.parent_bone_uuid.clone(),
                root_group_uuid: elem.root_group_uuid.clone(),
                faces: elem.faces.clone(),
                mesh: elem.mesh.clone(),
                hidden: elem.hidden,
            };

            let start_vertex = vertices.len();
            if let Some(mesh) = &local_elem.mesh {
                Self::build_mesh(
                    &local_elem,
                    mesh,
                    &mut vertices,
                    &mut indices,
                    &mut vertex_offset,
                    tex_w,
                    tex_h,
                );
            } else {
                Self::build_cube(
                    &local_elem,
                    &mut vertices,
                    &mut indices,
                    &mut vertex_offset,
                    tex_w,
                    tex_h,
                );
            }
            elem_ranges.push(start_vertex);
        }

        self.vertices = vertices;
        self.indices = indices;
        self.base_vertices = self.vertices.clone();
        self.element_vertex_ranges = elem_ranges;
    }

    fn vertices(&self) -> &[BbVertex] {
        &self.vertices
    }

    fn indices(&self) -> &[u32] {
        &self.indices
    }
}

impl BbMeshBuilder {
    /// Освобождает буферы (аналог `Dispose`).
    pub fn dispose(&mut self) {
        self.vertices.clear();
        self.indices.clear();
        self.base_vertices.clear();
        self.element_vertex_ranges.clear();
    }
}
