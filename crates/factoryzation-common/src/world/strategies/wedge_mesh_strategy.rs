use glam::{Vec2, Vec3, Vec4};

use crate::world::block;
use crate::world::block::BlockId;
use crate::world::chunk_mesher;
use crate::world::mesh_builder::Faces;
use crate::world::mesh_strategy::{MeshContext, MeshStrategy};
use crate::world::vertex::Vertex;
use crate::world::GetWorldBlock;

/// Клин: прямая треугольная призма, высокая сторона — вертикальная стенка,
/// склон спускается к противоположной стороне. Коды направлений как у ступеньки:
/// 0 — высокая сторона +Z, 1 — -Z, 2 — -X, 3 — +X; бит 0x10 — перевёрнутый.
pub struct WedgeMeshStrategy;

static WEDGE_MESH_STRATEGY: WedgeMeshStrategy = WedgeMeshStrategy;

impl WedgeMeshStrategy {
    pub fn instance() -> &'static Self {
        &WEDGE_MESH_STRATEGY
    }
}

/// Поворот канонического клина (высокая сторона +Z) по коду направления.
fn rotate_point(p: Vec3, dir: u16) -> Vec3 {
    match dir & 0x0F {
        1 => Vec3::new(1.0 - p.x, p.y, 1.0 - p.z),
        2 => Vec3::new(1.0 - p.z, p.y, p.x),
        3 => Vec3::new(p.z, p.y, 1.0 - p.x),
        _ => p,
    }
}

/// Перевод канонической точки в локальные координаты блока.
fn map_point(p: Vec3, dir: u16, upside_down: bool) -> Vec3 {
    let mut q = rotate_point(p, dir);
    if upside_down {
        q.y = 1.0 - q.y;
    }
    q
}

struct WedgeEmitter<'a> {
    verts: &'a mut Vec<Vertex>,
    inds: &'a mut Vec<u32>,
    world_pos: Vec3,
    color: Vec3,
    base_ao: f32,
    uv_rects: [Vec4; 6],
    get_world_block: GetWorldBlock<'a>,
    cx: i32,
    cy: i32,
    cz: i32,
    dir: u16,
    upside_down: bool,
}

impl<'a> WedgeEmitter<'a> {
    fn axis_face_index(normal: Vec3) -> Option<usize> {
        let components = [normal.x, normal.y, normal.z];
        for (axis, value) in components.iter().enumerate() {
            if *value > 0.9 {
                return Some(match axis {
                    0 => 0,
                    1 => 2,
                    _ => 4,
                });
            }
            if *value < -0.9 {
                return Some(match axis {
                    0 => 1,
                    1 => 3,
                    _ => 5,
                });
            }
        }
        None
    }

    fn vertex_ao(&self, face: Option<usize>, local_pos: Vec3) -> f32 {
        let Some(face) = face else {
            return self.base_ao;
        };
        let face_verts = chunk_mesher::FACE_VERTICES[face];
        for v in 0..4 {
            if (face_verts[v] - local_pos).length_squared() < 1e-4 {
                return chunk_mesher::compute_vertex_ao(
                    self.get_world_block,
                    self.cx,
                    self.cy,
                    self.cz,
                    face as i32,
                    v as i32,
                );
            }
        }
        self.base_ao
    }

    fn uv_from_rect(&self, rect_idx: usize, uv: Vec2) -> Vec2 {
        let rect = self.uv_rects[rect_idx];
        Vec2::new(
            rect.x + uv.x * (rect.z - rect.x),
            rect.y + uv.y * (rect.w - rect.y),
        )
    }

    /// Треугольная грань. `points`/`uvs` заданы в каноническом пространстве
    /// в порядке обхода против часовой стрелки (нормаль наружу).
    fn emit_tri(&mut self, points: [Vec3; 3], uvs: [Vec2; 3], rect_idx: usize) {
        let mut pos = [
            map_point(points[0], self.dir, self.upside_down),
            map_point(points[1], self.dir, self.upside_down),
            map_point(points[2], self.dir, self.upside_down),
        ];
        let mut uv = uvs;
        // Отражение переворачивает обход — разворачиваем вершины обратно.
        if self.upside_down {
            pos.swap(1, 2);
            uv.swap(1, 2);
        }
        let normal = (pos[1] - pos[0]).cross(pos[2] - pos[0]).normalize();
        let face = Self::axis_face_index(normal);
        let base = self.verts.len() as u32;
        for i in 0..3 {
            let ao = self.vertex_ao(face, pos[i]);
            let tex_uv = self.uv_from_rect(rect_idx, uv[i]);
            self.verts.push(Vertex::new(
                self.world_pos + pos[i],
                normal,
                self.color,
                ao,
                tex_uv,
            ));
        }
        self.inds.push(base);
        self.inds.push(base + 1);
        self.inds.push(base + 2);
    }

    /// Четырёхугольная грань (порядок обхода 0,1,2,3 по периметру).
    fn emit_quad(&mut self, points: [Vec3; 4], uvs: [Vec2; 4], rect_idx: usize) {
        let mapped = [
            map_point(points[0], self.dir, self.upside_down),
            map_point(points[1], self.dir, self.upside_down),
            map_point(points[2], self.dir, self.upside_down),
            map_point(points[3], self.dir, self.upside_down),
        ];
        let (pos, uv) = if self.upside_down {
            (
                [mapped[0], mapped[3], mapped[2], mapped[1]],
                [uvs[0], uvs[3], uvs[2], uvs[1]],
            )
        } else {
            (mapped, uvs)
        };
        let normal = (pos[1] - pos[0]).cross(pos[3] - pos[0]).normalize();
        let face = Self::axis_face_index(normal);
        let base = self.verts.len() as u32;
        for i in 0..4 {
            let ao = self.vertex_ao(face, pos[i]);
            let tex_uv = self.uv_from_rect(rect_idx, uv[i]);
            self.verts.push(Vertex::new(
                self.world_pos + pos[i],
                normal,
                self.color,
                ao,
                tex_uv,
            ));
        }
        self.inds.push(base);
        self.inds.push(base + 1);
        self.inds.push(base + 3);
        self.inds.push(base + 1);
        self.inds.push(base + 2);
        self.inds.push(base + 3);
    }
}

impl MeshStrategy for WedgeMeshStrategy {
    fn is_solid_neighbor(&self, id: BlockId) -> bool {
        if id == BlockId::Air {
            return false;
        }
        if !block::is_solid(id) {
            return false;
        }
        // Только полноценные кубы полностью закрывают грань; против других
        // нестандартных форм (ступеньки/плиты/клинья) не куллим.
        block::get_mesh_strategy(id).is_none()
    }

    fn generate_mesh(&self, ctx: MeshContext) {
        let MeshContext {
            verts,
            inds,
            world_pos,
            get_world_block,
            wx,
            wy,
            wz,
            color,
            ao,
            uv_rects,
            variant,
            ..
        } = ctx;

        let dir = variant & 0x0F;
        let upside_down = variant & 0x10 != 0;
        let visible = self.compute_visible_faces(
            get_world_block,
            wx,
            wy,
            wz,
            Vec3::ZERO,
            Vec3::ONE,
        );

        let mut emitter = WedgeEmitter {
            verts,
            inds,
            world_pos,
            color,
            base_ao: ao,
            uv_rects,
            get_world_block,
            cx: wx,
            cy: wy,
            cz: wz,
            dir,
            upside_down,
        };

        // Нижняя/верхняя грань (при перевороте каноническое дно становится верхом).
        let bottom_bit = if upside_down { Faces::TOP } else { Faces::BOTTOM };
        if visible.has(bottom_bit) {
            // FACE_VERTS[3]: обход снизу (нормаль -Y).
            emitter.emit_quad(
                [
                    Vec3::new(0.0, 0.0, 1.0),
                    Vec3::new(0.0, 0.0, 0.0),
                    Vec3::new(1.0, 0.0, 0.0),
                    Vec3::new(1.0, 0.0, 1.0),
                ],
                [
                    Vec2::new(0.0, 0.0),
                    Vec2::new(0.0, 1.0),
                    Vec2::new(1.0, 1.0),
                    Vec2::new(1.0, 0.0),
                ],
                3,
            );
        }

        // Вертикальная стенка высокой стороны (канонически +Z).
        let back_bit = match dir {
            1 => Faces::BACK,
            2 => Faces::LEFT,
            3 => Faces::RIGHT,
            _ => Faces::FRONT,
        };
        if visible.has(back_bit) {
            // FACE_VERTS[4]: обход со стороны +Z.
            emitter.emit_quad(
                [
                    Vec3::new(1.0, 0.0, 1.0),
                    Vec3::new(1.0, 1.0, 1.0),
                    Vec3::new(0.0, 1.0, 1.0),
                    Vec3::new(0.0, 0.0, 1.0),
                ],
                [
                    Vec2::new(1.0, 1.0),
                    Vec2::new(1.0, 0.0),
                    Vec2::new(0.0, 0.0),
                    Vec2::new(0.0, 1.0),
                ],
                4,
            );
        }

        // Боковые треугольные грани.
        let left_bit = match dir {
            1 => Faces::RIGHT,
            2 => Faces::BACK,
            3 => Faces::FRONT,
            _ => Faces::LEFT,
        };
        if visible.has(left_bit) {
            emitter.emit_tri(
                [
                    Vec3::new(0.0, 0.0, 0.0),
                    Vec3::new(0.0, 0.0, 1.0),
                    Vec3::new(0.0, 1.0, 1.0),
                ],
                [
                    Vec2::new(0.0, 1.0),
                    Vec2::new(1.0, 1.0),
                    Vec2::new(1.0, 0.0),
                ],
                1,
            );
        }

        let right_bit = match dir {
            1 => Faces::LEFT,
            2 => Faces::FRONT,
            3 => Faces::BACK,
            _ => Faces::RIGHT,
        };
        if visible.has(right_bit) {
            emitter.emit_tri(
                [
                    Vec3::new(1.0, 1.0, 1.0),
                    Vec3::new(1.0, 0.0, 1.0),
                    Vec3::new(1.0, 0.0, 0.0),
                ],
                [
                    Vec2::new(1.0, 0.0),
                    Vec2::new(1.0, 1.0),
                    Vec2::new(0.0, 1.0),
                ],
                0,
            );
        }

        // Склон: диагональная грань, всегда рисуется (соседний куб её не
        // закрывает — под ним остаётся открытое пространство).
        emitter.emit_quad(
            [
                Vec3::new(0.0, 0.0, 0.0),
                Vec3::new(0.0, 1.0, 1.0),
                Vec3::new(1.0, 1.0, 1.0),
                Vec3::new(1.0, 0.0, 0.0),
            ],
            [
                Vec2::new(0.0, 1.0),
                Vec2::new(0.0, 0.0),
                Vec2::new(1.0, 0.0),
                Vec2::new(1.0, 1.0),
            ],
            2,
        );
    }
}
