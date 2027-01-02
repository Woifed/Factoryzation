use glam::Vec3;

use crate::math::types::AABB;
use crate::world::block;
use crate::world::classifier;
use crate::world::chunk_mesher;
use crate::world::mesh_builder;
use super::GetWorldBlock;

pub trait BlockHitbox: Sync + Send {
    fn get_local_aabbs(&self, variant: u16) -> Vec<AABB>;

    fn get_wireframe_vertices(&self, variant: u16) -> Vec<Vec3>;

    /// Точная треугольная призма (клин) в локальных координатах блока.
    /// `None` — хитбокс задаётся AABB из `get_local_aabbs`.
    fn get_local_prism(&self, _variant: u16) -> Option<WedgeShape> {
        None
    }

    fn get_local_aabbs_world(
        &self,
        _: GetWorldBlock,
        _: i32,
        _: i32,
        _: i32,
        variant: u16,
    ) -> Vec<AABB> {
        self.get_local_aabbs(variant)
    }

    fn get_wireframe_vertices_world(
        &self,
        _: GetWorldBlock,
        _: i32,
        _: i32,
        _: i32,
        variant: u16,
    ) -> Vec<Vec3> {
        self.get_wireframe_vertices(variant)
    }
}

pub fn build_wireframe_from_aabbs(aabbs: &[AABB]) -> Vec<Vec3> {
    let mut vertices = Vec::with_capacity(aabbs.len() * 24);
    for aabb in aabbs {
        let x0 = aabb.min.x;
        let y0 = aabb.min.y;
        let z0 = aabb.min.z;
        let x1 = aabb.max.x;
        let y1 = aabb.max.y;
        let z1 = aabb.max.z;

        vertices.push(Vec3::new(x0, y0, z0));
        vertices.push(Vec3::new(x1, y0, z0));
        vertices.push(Vec3::new(x1, y0, z0));
        vertices.push(Vec3::new(x1, y0, z1));
        vertices.push(Vec3::new(x1, y0, z1));
        vertices.push(Vec3::new(x0, y0, z1));
        vertices.push(Vec3::new(x0, y0, z1));
        vertices.push(Vec3::new(x0, y0, z0));

        vertices.push(Vec3::new(x0, y1, z0));
        vertices.push(Vec3::new(x1, y1, z0));
        vertices.push(Vec3::new(x1, y1, z0));
        vertices.push(Vec3::new(x1, y1, z1));
        vertices.push(Vec3::new(x1, y1, z1));
        vertices.push(Vec3::new(x0, y1, z1));
        vertices.push(Vec3::new(x0, y1, z1));
        vertices.push(Vec3::new(x0, y1, z0));

        vertices.push(Vec3::new(x0, y0, z0));
        vertices.push(Vec3::new(x0, y1, z0));
        vertices.push(Vec3::new(x1, y0, z0));
        vertices.push(Vec3::new(x1, y1, z0));
        vertices.push(Vec3::new(x1, y0, z1));
        vertices.push(Vec3::new(x1, y1, z1));
        vertices.push(Vec3::new(x0, y0, z1));
        vertices.push(Vec3::new(x0, y1, z1));
    }
    vertices
}

pub struct FullBlockHitbox;

static FULL_HITBOX: FullBlockHitbox = FullBlockHitbox;

const FULL_AABB: AABB = AABB::new(Vec3::ZERO, Vec3::ONE);

const FULL_WIREFRAME: [Vec3; 24] = [
    Vec3::new(0.0, 0.0, 0.0),
    Vec3::new(1.0, 0.0, 0.0),
    Vec3::new(1.0, 0.0, 0.0),
    Vec3::new(1.0, 1.0, 0.0),
    Vec3::new(1.0, 1.0, 0.0),
    Vec3::new(0.0, 1.0, 0.0),
    Vec3::new(0.0, 1.0, 0.0),
    Vec3::new(0.0, 0.0, 0.0),
    Vec3::new(0.0, 0.0, 1.0),
    Vec3::new(1.0, 0.0, 1.0),
    Vec3::new(1.0, 0.0, 1.0),
    Vec3::new(1.0, 1.0, 1.0),
    Vec3::new(1.0, 1.0, 1.0),
    Vec3::new(0.0, 1.0, 1.0),
    Vec3::new(0.0, 1.0, 1.0),
    Vec3::new(0.0, 0.0, 1.0),
    Vec3::new(0.0, 0.0, 0.0),
    Vec3::new(0.0, 0.0, 1.0),
    Vec3::new(1.0, 0.0, 0.0),
    Vec3::new(1.0, 0.0, 1.0),
    Vec3::new(1.0, 1.0, 0.0),
    Vec3::new(1.0, 1.0, 1.0),
    Vec3::new(0.0, 1.0, 0.0),
    Vec3::new(0.0, 1.0, 1.0),
];

impl FullBlockHitbox {
    pub fn instance() -> &'static Self {
        &FULL_HITBOX
    }
}

impl BlockHitbox for FullBlockHitbox {
    fn get_local_aabbs(&self, _: u16) -> Vec<AABB> {
        vec![FULL_AABB]
    }

    fn get_wireframe_vertices(&self, _: u16) -> Vec<Vec3> {
        FULL_WIREFRAME.to_vec()
    }
}
pub struct SlabHitbox {
    aabb: AABB,
}

static SLAB_BOTTOM: SlabHitbox = SlabHitbox {
    aabb: AABB::new(Vec3::ZERO, Vec3::new(1.0, 0.5, 1.0)),
};

static SLAB_TOP: SlabHitbox = SlabHitbox {
    aabb: AABB::new(Vec3::new(0.0, 0.5, 0.0), Vec3::ONE),
};

const SLAB_WIREFRAME_BOTTOM: [Vec3; 24] = [
    Vec3::new(0.0, 0.0, 0.0),
    Vec3::new(1.0, 0.0, 0.0),
    Vec3::new(1.0, 0.0, 0.0),
    Vec3::new(1.0, 0.5, 0.0),
    Vec3::new(1.0, 0.5, 0.0),
    Vec3::new(0.0, 0.5, 0.0),
    Vec3::new(0.0, 0.5, 0.0),
    Vec3::new(0.0, 0.0, 0.0),
    Vec3::new(0.0, 0.0, 1.0),
    Vec3::new(1.0, 0.0, 1.0),
    Vec3::new(1.0, 0.0, 1.0),
    Vec3::new(1.0, 0.5, 1.0),
    Vec3::new(1.0, 0.5, 1.0),
    Vec3::new(0.0, 0.5, 1.0),
    Vec3::new(0.0, 0.5, 1.0),
    Vec3::new(0.0, 0.0, 1.0),
    Vec3::new(0.0, 0.0, 0.0),
    Vec3::new(0.0, 0.0, 1.0),
    Vec3::new(1.0, 0.0, 0.0),
    Vec3::new(1.0, 0.0, 1.0),
    Vec3::new(1.0, 0.5, 0.0),
    Vec3::new(1.0, 0.5, 1.0),
    Vec3::new(0.0, 0.5, 0.0),
    Vec3::new(0.0, 0.5, 1.0),
];

const SLAB_WIREFRAME_TOP: [Vec3; 24] = [
    Vec3::new(0.0, 0.5, 0.0),
    Vec3::new(1.0, 0.5, 0.0),
    Vec3::new(1.0, 0.5, 0.0),
    Vec3::new(1.0, 1.0, 0.0),
    Vec3::new(1.0, 1.0, 0.0),
    Vec3::new(0.0, 1.0, 0.0),
    Vec3::new(0.0, 1.0, 0.0),
    Vec3::new(0.0, 0.5, 0.0),
    Vec3::new(0.0, 0.5, 1.0),
    Vec3::new(1.0, 0.5, 1.0),
    Vec3::new(1.0, 0.5, 1.0),
    Vec3::new(1.0, 1.0, 1.0),
    Vec3::new(1.0, 1.0, 1.0),
    Vec3::new(0.0, 1.0, 1.0),
    Vec3::new(0.0, 1.0, 1.0),
    Vec3::new(0.0, 0.5, 1.0),
    Vec3::new(0.0, 0.5, 0.0),
    Vec3::new(0.0, 0.5, 1.0),
    Vec3::new(1.0, 0.5, 0.0),
    Vec3::new(1.0, 0.5, 1.0),
    Vec3::new(1.0, 1.0, 0.0),
    Vec3::new(1.0, 1.0, 1.0),
    Vec3::new(0.0, 1.0, 0.0),
    Vec3::new(0.0, 1.0, 1.0),
];

impl SlabHitbox {
    pub fn bottom() -> &'static Self {
        &SLAB_BOTTOM
    }

    pub fn top() -> &'static Self {
        &SLAB_TOP
    }
}

impl BlockHitbox for SlabHitbox {
    fn get_local_aabbs(&self, _: u16) -> Vec<AABB> {
        vec![self.aabb]
    }

    fn get_wireframe_vertices(&self, _: u16) -> Vec<Vec3> {
        if self.aabb.min.y < 0.25 {
            SLAB_WIREFRAME_BOTTOM.to_vec()
        } else {
            SLAB_WIREFRAME_TOP.to_vec()
        }
    }
}

pub struct StairHitbox;

static STAIR_HITBOX: StairHitbox = StairHitbox;

fn stair_risers(variant: u16) -> Vec<(Vec3, Vec3)> {
    let riser_y = if variant & 0x10 != 0 { 0.0 } else { 0.5 };

    match variant & 0x0F {
        0 => vec![(Vec3::new(0.0, riser_y, 0.5), Vec3::new(1.0, riser_y + 0.5, 1.0))],
        1 => vec![(Vec3::new(0.0, riser_y, 0.0), Vec3::new(1.0, riser_y + 0.5, 0.5))],
        2 => vec![(Vec3::new(0.0, riser_y, 0.0), Vec3::new(0.5, riser_y + 0.5, 1.0))],
        3 => vec![(Vec3::new(0.5, riser_y, 0.0), Vec3::new(1.0, riser_y + 0.5, 1.0))],
        4 => vec![(Vec3::new(0.5, riser_y, 0.0), Vec3::new(1.0, riser_y + 0.5, 0.5))],
        5 => vec![(Vec3::new(0.0, riser_y, 0.0), Vec3::new(0.5, riser_y + 0.5, 0.5))],
        6 => vec![(Vec3::new(0.5, riser_y, 0.5), Vec3::new(1.0, riser_y + 0.5, 1.0))],
        7 => vec![(Vec3::new(0.0, riser_y, 0.5), Vec3::new(0.5, riser_y + 0.5, 1.0))],
        8 => vec![
            (Vec3::new(0.0, riser_y, 0.5), Vec3::new(1.0, riser_y + 0.5, 1.0)),
            (Vec3::new(0.0, riser_y, 0.0), Vec3::new(0.5, riser_y + 0.5, 1.0)),
        ],
        9 => vec![
            (Vec3::new(0.0, riser_y, 0.5), Vec3::new(1.0, riser_y + 0.5, 1.0)),
            (Vec3::new(0.5, riser_y, 0.0), Vec3::new(1.0, riser_y + 0.5, 1.0)),
        ],
        10 => vec![
            (Vec3::new(0.0, riser_y, 0.0), Vec3::new(1.0, riser_y + 0.5, 0.5)),
            (Vec3::new(0.0, riser_y, 0.0), Vec3::new(0.5, riser_y + 0.5, 1.0)),
        ],
        11 => vec![
            (Vec3::new(0.0, riser_y, 0.0), Vec3::new(1.0, riser_y + 0.5, 0.5)),
            (Vec3::new(0.5, riser_y, 0.0), Vec3::new(1.0, riser_y + 0.5, 1.0)),
        ],
        _ => vec![(Vec3::new(0.0, riser_y, 0.5), Vec3::new(1.0, riser_y + 0.5, 1.0))],
    }
}

impl StairHitbox {
    pub fn instance() -> &'static Self {
        &STAIR_HITBOX
    }
}

impl BlockHitbox for StairHitbox {
    fn get_local_aabbs(&self, variant: u16) -> Vec<AABB> {
        let upside_down = variant & 0x10 != 0;
        let slab_y = if upside_down { 0.5 } else { 0.0 };
        let slab = AABB::new(Vec3::new(0.0, slab_y, 0.0), Vec3::new(1.0, slab_y + 0.5, 1.0));
        let mut boxes = vec![slab];
        for (min, max) in stair_risers(variant) {
            boxes.push(AABB::new(min, max));
        }
        boxes
    }

    fn get_wireframe_vertices(&self, variant: u16) -> Vec<Vec3> {
        let upside_down = variant & 0x10 != 0;
        let slab_y = if upside_down { 0.5 } else { 0.0 };
        let risers = stair_risers(variant);

        let mut verts = vec![
            Vec3::new(0.0, slab_y, 0.0),
            Vec3::new(1.0, slab_y, 0.0),
            Vec3::new(1.0, slab_y, 0.0),
            Vec3::new(1.0, slab_y + 0.5, 0.0),
            Vec3::new(1.0, slab_y + 0.5, 0.0),
            Vec3::new(0.0, slab_y + 0.5, 0.0),
            Vec3::new(0.0, slab_y + 0.5, 0.0),
            Vec3::new(0.0, slab_y, 0.0),
            Vec3::new(0.0, slab_y, 1.0),
            Vec3::new(1.0, slab_y, 1.0),
            Vec3::new(1.0, slab_y, 1.0),
            Vec3::new(1.0, slab_y + 0.5, 1.0),
            Vec3::new(1.0, slab_y + 0.5, 1.0),
            Vec3::new(0.0, slab_y + 0.5, 1.0),
            Vec3::new(0.0, slab_y + 0.5, 1.0),
            Vec3::new(0.0, slab_y, 1.0),
            Vec3::new(0.0, slab_y, 0.0),
            Vec3::new(0.0, slab_y, 1.0),
            Vec3::new(1.0, slab_y, 0.0),
            Vec3::new(1.0, slab_y, 1.0),
            Vec3::new(1.0, slab_y + 0.5, 0.0),
            Vec3::new(1.0, slab_y + 0.5, 1.0),
            Vec3::new(0.0, slab_y + 0.5, 0.0),
            Vec3::new(0.0, slab_y + 0.5, 1.0),
        ];

        for (riser_min, riser_max) in risers {
            let riser_y = riser_min.y;
            let riser_max_y = riser_max.y;

            verts.push(Vec3::new(riser_min.x, riser_y, riser_min.z));
            verts.push(Vec3::new(riser_max.x, riser_y, riser_min.z));
            verts.push(Vec3::new(riser_max.x, riser_y, riser_min.z));
            verts.push(Vec3::new(riser_max.x, riser_max_y, riser_min.z));
            verts.push(Vec3::new(riser_max.x, riser_max_y, riser_min.z));
            verts.push(Vec3::new(riser_min.x, riser_max_y, riser_min.z));
            verts.push(Vec3::new(riser_min.x, riser_max_y, riser_min.z));
            verts.push(Vec3::new(riser_min.x, riser_y, riser_min.z));

            verts.push(Vec3::new(riser_min.x, riser_y, riser_min.z));
            verts.push(Vec3::new(riser_min.x, riser_y, riser_max.z));
            verts.push(Vec3::new(riser_max.x, riser_y, riser_min.z));
            verts.push(Vec3::new(riser_max.x, riser_y, riser_max.z));
            verts.push(Vec3::new(riser_max.x, riser_max_y, riser_min.z));
            verts.push(Vec3::new(riser_max.x, riser_max_y, riser_max.z));
            verts.push(Vec3::new(riser_min.x, riser_max_y, riser_min.z));
            verts.push(Vec3::new(riser_min.x, riser_max_y, riser_max.z));

            verts.push(Vec3::new(riser_min.x, riser_y, riser_max.z));
            verts.push(Vec3::new(riser_min.x, riser_max_y, riser_max.z));
            verts.push(Vec3::new(riser_max.x, riser_y, riser_max.z));
            verts.push(Vec3::new(riser_max.x, riser_max_y, riser_max.z));
        }

        verts
    }
}

/// Клин (треугольная призма): точная геометрия для коллизий/рейкаста/каркаса,
/// ступенчатые AABB оставлены как приближённый fallback для `get_local_aabbs`.
pub struct WedgeHitbox;

static WEDGE_HITBOX: WedgeHitbox = WedgeHitbox;

/// Число ступенчатых срезов вдоль склона клина (fallback AABB).
const WEDGE_SLICES: i32 = 4;

impl WedgeHitbox {
    pub fn instance() -> &'static Self {
        &WEDGE_HITBOX
    }
}

/// Полуплоскость выпуклого многогранника: внутри `normal·p <= d`.
#[derive(Clone, Copy, Debug)]
struct PrismPlane {
    normal: Vec3,
    d: f32,
}

/// Канонический клин (высокая сторона +Z): вершины в локальных координатах.
const WEDGE_PRISM_VERTICES: [Vec3; 6] = [
    Vec3::new(0.0, 0.0, 0.0), // A
    Vec3::new(1.0, 0.0, 0.0), // B
    Vec3::new(0.0, 0.0, 1.0), // C
    Vec3::new(1.0, 0.0, 1.0), // D
    Vec3::new(0.0, 1.0, 1.0), // E
    Vec3::new(1.0, 1.0, 1.0), // F
];

/// Рёбра канонической призмы (пары индексов вершин).
const WEDGE_PRISM_EDGES: [(usize, usize); 9] = [
    (0, 1),
    (0, 2),
    (0, 4),
    (1, 3),
    (1, 5),
    (2, 3),
    (2, 4),
    (3, 5),
    (4, 5),
];

/// Канонические полуплоскости (solid: `0 <= y <= z <= 1`, `0 <= x <= 1`).
const WEDGE_PRISM_PLANES: [(Vec3, f32); 5] = [
    (Vec3::new(0.0, -1.0, 0.0), 0.0),
    (Vec3::new(0.0, 0.0, 1.0), 1.0),
    (Vec3::new(-1.0, 0.0, 0.0), 0.0),
    (Vec3::new(1.0, 0.0, 0.0), 1.0),
    (
        Vec3::new(0.0, std::f32::consts::FRAC_1_SQRT_2, -std::f32::consts::FRAC_1_SQRT_2),
        0.0,
    ),
];

/// Поворот канонического клина (высокая сторона +Z) по коду направления.
fn rotate_wedge_point(p: Vec3, dir: u16) -> Vec3 {
    match dir & 0x0F {
        1 => Vec3::new(1.0 - p.x, p.y, 1.0 - p.z),
        2 => Vec3::new(1.0 - p.z, p.y, p.x),
        3 => Vec3::new(p.z, p.y, 1.0 - p.x),
        _ => p,
    }
}

/// Перевод канонической точки в локальные координаты блока.
fn map_wedge_point(p: Vec3, dir: u16, upside_down: bool) -> Vec3 {
    let mut q = rotate_wedge_point(p, dir);
    if upside_down {
        q.y = 1.0 - q.y;
    }
    q
}

/// Точная форма клина (треугольной призмы) в локальных координатах блока.
/// Выпуклый многогранник; используется для точных коллизий, рейкаста и
/// отрисовки каркаса. Направления как у ступеньки: 0:+Z, 1:-Z, 2:-X, 3:+X,
/// бит 0x10 — перевёрнутый клин.
#[derive(Clone, Copy, Debug)]
pub struct WedgeShape {
    vertices: [Vec3; 6],
    planes: [PrismPlane; 5],
}

impl WedgeShape {
    pub fn from_variant(variant: u16) -> Self {
        let dir = variant & 0x0F;
        let upside_down = variant & 0x10 != 0;
        let mut vertices = [Vec3::ZERO; 6];
        for (i, v) in WEDGE_PRISM_VERTICES.iter().enumerate() {
            vertices[i] = map_wedge_point(*v, dir, upside_down);
        }
        let t = map_wedge_point(Vec3::ZERO, dir, upside_down);
        let mut planes = [PrismPlane { normal: Vec3::Z, d: 0.0 }; 5];
        for (i, (n, d)) in WEDGE_PRISM_PLANES.iter().enumerate() {
            let n_new = (map_wedge_point(*n, dir, upside_down) - t).normalize();
            let p0 = map_wedge_point(*n * *d, dir, upside_down);
            planes[i] = PrismPlane {
                normal: n_new,
                d: n_new.dot(p0),
            };
        }
        Self { vertices, planes }
    }

    pub fn vertices(&self) -> &[Vec3; 6] {
        &self.vertices
    }

    pub fn contains_point(&self, p: Vec3) -> bool {
        self.planes
            .iter()
            .all(|pl| pl.normal.dot(p) <= pl.d + 1e-4)
    }

    /// Пересекает ли призма заданный локальный AABB (SAT: оси коробки,
    /// нормали граней и рёбра призмы × оси коробки).
    pub fn intersects_aabb(&self, aabb: &AABB) -> bool {
        let center = (aabb.min + aabb.max) * 0.5;
        let half = (aabb.max - aabb.min) * 0.5;
        let box_axes = [Vec3::X, Vec3::Y, Vec3::Z];

        for axis in box_axes.iter().copied().chain(self.planes.iter().map(|pl| pl.normal)) {
            if self.separated_axis(axis, center, half) {
                return false;
            }
        }
        for &(a, b) in &WEDGE_PRISM_EDGES {
            let edge = self.vertices[b] - self.vertices[a];
            for box_axis in box_axes {
                let axis = edge.cross(box_axis);
                if axis.length_squared() < 1e-8 {
                    continue;
                }
                if self.separated_axis(axis, center, half) {
                    return false;
                }
            }
        }
        true
    }

    fn separated_axis(&self, axis: Vec3, box_center: Vec3, box_half: Vec3) -> bool {
        let axis = axis.normalize();
        let mut prism_min = f32::MAX;
        let mut prism_max = f32::MIN;
        for v in &self.vertices {
            let p = v.dot(axis);
            prism_min = prism_min.min(p);
            prism_max = prism_max.max(p);
        }
        let c = box_center.dot(axis);
        let r = box_half.x * axis.x.abs()
            + box_half.y * axis.y.abs()
            + box_half.z * axis.z.abs();
        const EPS: f32 = 1e-5;
        prism_max <= c - r + EPS || c + r <= prism_min + EPS
    }

    /// Рейкаст по выпуклой призме отсечением полуплоскостями.
    /// Возвращает `(t, нормаль наружу)` в локальных координатах блока.
    pub fn raycast(
        &self,
        origin: Vec3,
        direction: Vec3,
        max_distance: f32,
    ) -> Option<(f32, Vec3)> {
        let mut t_enter = f32::NEG_INFINITY;
        let mut t_exit = f32::INFINITY;
        let mut enter_normal = Vec3::ZERO;
        let mut exit_normal = Vec3::ZERO;

        for pl in &self.planes {
            let denom = pl.normal.dot(direction);
            let dist = pl.d - pl.normal.dot(origin);
            if denom.abs() < 1e-8 {
                if dist < 0.0 {
                    return None;
                }
                continue;
            }
            let t = dist / denom;
            if denom > 0.0 {
                // Выход из полупространства.
                if t < t_exit {
                    t_exit = t;
                    exit_normal = pl.normal;
                }
            } else if t > t_enter {
                // Вход в полупространство; нормаль грани смотрит наружу.
                t_enter = t;
                enter_normal = pl.normal;
            }
        }

        if t_enter > t_exit || t_exit < 0.0 {
            return None;
        }
        let (t, normal) = if t_enter >= 0.0 {
            (t_enter, enter_normal)
        } else {
            (t_exit, exit_normal)
        };
        if t > max_distance || t < 0.0 {
            return None;
        }
        Some((t, normal))
    }

    /// Рёбра каркаса призмы (9 отрезков, 18 вершин).
    pub fn wireframe_vertices(&self) -> Vec<Vec3> {
        let mut verts = Vec::with_capacity(WEDGE_PRISM_EDGES.len() * 2);
        for &(a, b) in &WEDGE_PRISM_EDGES {
            verts.push(self.vertices[a]);
            verts.push(self.vertices[b]);
        }
        verts
    }
}

/// Канонический клин: высокая сторона на +Z, склон спускается к -Z.
/// Коды направлений те же, что у базовой ступеньки: 0:+Z, 1:-Z, 2:-X, 3:+X;
/// бит 0x10 — перевёрнутый клин.
fn wedge_aabbs(variant: u16) -> Vec<AABB> {
    let direction = variant & 0x0F;
    let upside_down = variant & 0x10 != 0;
    let mut boxes = Vec::with_capacity(WEDGE_SLICES as usize);
    for i in 0..WEDGE_SLICES {
        let t0 = i as f32 / WEDGE_SLICES as f32;
        let t1 = (i + 1) as f32 / WEDGE_SLICES as f32;
        let height = t1;
        let y0 = if upside_down { 1.0 - height } else { 0.0 };
        let y1 = if upside_down { 1.0 } else { height };
        let (min, max) = match direction {
            0 => (Vec3::new(0.0, y0, t0), Vec3::new(1.0, y1, t1)),
            1 => (
                Vec3::new(0.0, y0, 1.0 - t1),
                Vec3::new(1.0, y1, 1.0 - t0),
            ),
            2 => (
                Vec3::new(1.0 - t1, y0, 0.0),
                Vec3::new(1.0 - t0, y1, 1.0),
            ),
            _ => (Vec3::new(t0, y0, 0.0), Vec3::new(t1, y1, 1.0)),
        };
        boxes.push(AABB::new(min, max));
    }
    boxes
}

impl BlockHitbox for WedgeHitbox {
    fn get_local_aabbs(&self, variant: u16) -> Vec<AABB> {
        wedge_aabbs(variant)
    }

    fn get_wireframe_vertices(&self, variant: u16) -> Vec<Vec3> {
        WedgeShape::from_variant(variant).wireframe_vertices()
    }

    fn get_local_prism(&self, variant: u16) -> Option<WedgeShape> {
        Some(WedgeShape::from_variant(variant))
    }
}

pub struct HorizontalPlateHitbox;

static HORIZONTAL_PLATE_HITBOX: HorizontalPlateHitbox = HorizontalPlateHitbox;

const PLATE_BOTTOM_AABB: AABB = AABB::new(Vec3::ZERO, Vec3::new(1.0, 0.5, 1.0));
const PLATE_TOP_AABB: AABB = AABB::new(Vec3::new(0.0, 0.5, 0.0), Vec3::ONE);

fn build_plate_wireframe(y_min: f32, y_max: f32) -> [Vec3; 24] {
    [
        Vec3::new(0.0, y_min, 0.0),
        Vec3::new(1.0, y_min, 0.0),
        Vec3::new(1.0, y_min, 0.0),
        Vec3::new(1.0, y_max, 0.0),
        Vec3::new(1.0, y_max, 0.0),
        Vec3::new(0.0, y_max, 0.0),
        Vec3::new(0.0, y_max, 0.0),
        Vec3::new(0.0, y_min, 0.0),
        Vec3::new(0.0, y_min, 1.0),
        Vec3::new(1.0, y_min, 1.0),
        Vec3::new(1.0, y_min, 1.0),
        Vec3::new(1.0, y_max, 1.0),
        Vec3::new(1.0, y_max, 1.0),
        Vec3::new(0.0, y_max, 1.0),
        Vec3::new(0.0, y_max, 1.0),
        Vec3::new(0.0, y_min, 1.0),
        Vec3::new(0.0, y_min, 0.0),
        Vec3::new(0.0, y_min, 1.0),
        Vec3::new(1.0, y_min, 0.0),
        Vec3::new(1.0, y_min, 1.0),
        Vec3::new(1.0, y_max, 0.0),
        Vec3::new(1.0, y_max, 1.0),
        Vec3::new(0.0, y_max, 0.0),
        Vec3::new(0.0, y_max, 1.0),
    ]
}

impl HorizontalPlateHitbox {
    pub fn instance() -> &'static Self {
        &HORIZONTAL_PLATE_HITBOX
    }
}

impl BlockHitbox for HorizontalPlateHitbox {
    fn get_local_aabbs(&self, variant: u16) -> Vec<AABB> {
        if variant == 0 {
            vec![PLATE_BOTTOM_AABB]
        } else {
            vec![PLATE_TOP_AABB]
        }
    }

    fn get_wireframe_vertices(&self, variant: u16) -> Vec<Vec3> {
        if variant == 0 {
            build_plate_wireframe(0.0, 0.5).to_vec()
        } else {
            build_plate_wireframe(0.5, 1.0).to_vec()
        }
    }
}

pub struct VerticalPlateHitbox;

static VERTICAL_PLATE_HITBOX: VerticalPlateHitbox = VerticalPlateHitbox;

const LEFT_AABB: AABB = AABB::new(Vec3::ZERO, Vec3::new(0.5, 1.0, 1.0));
const RIGHT_AABB: AABB = AABB::new(Vec3::new(0.5, 0.0, 0.0), Vec3::ONE);
const FRONT_AABB: AABB = AABB::new(Vec3::ZERO, Vec3::new(1.0, 1.0, 0.5));
const BACK_AABB: AABB = AABB::new(Vec3::new(0.0, 0.0, 0.5), Vec3::ONE);

fn build_vertical_wireframe(x_min: f32, x_max: f32, z_min: f32, z_max: f32) -> [Vec3; 24] {
    [
        Vec3::new(x_min, 0.0, z_min),
        Vec3::new(x_max, 0.0, z_min),
        Vec3::new(x_max, 0.0, z_min),
        Vec3::new(x_max, 1.0, z_min),
        Vec3::new(x_max, 1.0, z_min),
        Vec3::new(x_min, 1.0, z_min),
        Vec3::new(x_min, 1.0, z_min),
        Vec3::new(x_min, 0.0, z_min),
        Vec3::new(x_min, 0.0, z_max),
        Vec3::new(x_max, 0.0, z_max),
        Vec3::new(x_max, 0.0, z_max),
        Vec3::new(x_max, 1.0, z_max),
        Vec3::new(x_max, 1.0, z_max),
        Vec3::new(x_min, 1.0, z_max),
        Vec3::new(x_min, 1.0, z_max),
        Vec3::new(x_min, 0.0, z_max),
        Vec3::new(x_min, 0.0, z_min),
        Vec3::new(x_min, 0.0, z_max),
        Vec3::new(x_max, 0.0, z_min),
        Vec3::new(x_max, 0.0, z_max),
        Vec3::new(x_max, 1.0, z_min),
        Vec3::new(x_max, 1.0, z_max),
        Vec3::new(x_min, 1.0, z_min),
        Vec3::new(x_min, 1.0, z_max),
    ]
}

impl VerticalPlateHitbox {
    pub fn instance() -> &'static Self {
        &VERTICAL_PLATE_HITBOX
    }
}

impl BlockHitbox for VerticalPlateHitbox {
    fn get_local_aabbs(&self, variant: u16) -> Vec<AABB> {
        match variant {
            1 => vec![RIGHT_AABB],
            2 => vec![FRONT_AABB],
            3 => vec![BACK_AABB],
            _ => vec![LEFT_AABB],
        }
    }

    fn get_wireframe_vertices(&self, variant: u16) -> Vec<Vec3> {
        match variant {
            1 => build_vertical_wireframe(0.5, 1.0, 0.0, 1.0).to_vec(),
            2 => build_vertical_wireframe(0.0, 1.0, 0.0, 0.5).to_vec(),
            3 => build_vertical_wireframe(0.0, 1.0, 0.5, 1.0).to_vec(),
            _ => build_vertical_wireframe(0.0, 0.5, 0.0, 1.0).to_vec(),
        }
    }
}

pub struct WireHitbox;

static WIRE_HITBOX: WireHitbox = WireHitbox;

const WIRE_AABB: AABB = AABB::new(Vec3::new(0.375, 0.375, 0.375), Vec3::new(0.625, 0.625, 0.625));

const WIRE_WIREFRAME: [Vec3; 24] = [
    Vec3::new(0.375, 0.375, 0.375),
    Vec3::new(0.625, 0.375, 0.375),
    Vec3::new(0.625, 0.375, 0.375),
    Vec3::new(0.625, 0.625, 0.375),
    Vec3::new(0.625, 0.625, 0.375),
    Vec3::new(0.375, 0.625, 0.375),
    Vec3::new(0.375, 0.625, 0.375),
    Vec3::new(0.375, 0.375, 0.375),
    Vec3::new(0.375, 0.375, 0.625),
    Vec3::new(0.625, 0.375, 0.625),
    Vec3::new(0.625, 0.375, 0.625),
    Vec3::new(0.625, 0.625, 0.625),
    Vec3::new(0.625, 0.625, 0.625),
    Vec3::new(0.375, 0.625, 0.625),
    Vec3::new(0.375, 0.625, 0.625),
    Vec3::new(0.375, 0.375, 0.625),
    Vec3::new(0.375, 0.375, 0.375),
    Vec3::new(0.375, 0.375, 0.625),
    Vec3::new(0.625, 0.375, 0.375),
    Vec3::new(0.625, 0.375, 0.625),
    Vec3::new(0.625, 0.625, 0.375),
    Vec3::new(0.625, 0.625, 0.625),
    Vec3::new(0.375, 0.625, 0.375),
    Vec3::new(0.375, 0.625, 0.625),
];

impl WireHitbox {
    pub fn instance() -> &'static Self {
        &WIRE_HITBOX
    }
}

impl BlockHitbox for WireHitbox {
    fn get_local_aabbs(&self, _: u16) -> Vec<AABB> {
        vec![WIRE_AABB]
    }

    fn get_wireframe_vertices(&self, _: u16) -> Vec<Vec3> {
        WIRE_WIREFRAME.to_vec()
    }

    fn get_local_aabbs_world(
        &self,
        get_world_block: GetWorldBlock,
        wx: i32,
        wy: i32,
        wz: i32,
        _variant: u16,
    ) -> Vec<AABB> {
        let w = 0.25f32;
        let thickness = 0.25f32;
        let cy = 0.5f32;
        let hw = w * 0.5;
        let hb = thickness * 0.5;

        let conn = mesh_builder::get_wire_connections(get_world_block, wx, wy, wz);

        let cx = 0.5 - hw;
        let cz = 0.5 - hw;

        let mut boxes = Vec::new();

        boxes.push(AABB::new(
            Vec3::new(cx, cy - hb, cz),
            Vec3::new(cx + w, cy + hb, cz + w),
        ));

        if conn[0] {
            boxes.push(AABB::new(Vec3::new(cx + w, cy - hb, cz), Vec3::new(1.0, cy + hb, cz + w)));
        }
        if conn[1] {
            boxes.push(AABB::new(Vec3::new(0.0, cy - hb, cz), Vec3::new(cx, cy + hb, cz + w)));
        }
        if conn[2] {
            boxes.push(AABB::new(Vec3::new(cx, cy + hb, cz), Vec3::new(cx + w, 1.0, cz + w)));
        }
        if conn[3] {
            boxes.push(AABB::new(Vec3::new(cx, 0.0, cz), Vec3::new(cx + w, cy - hb, cz + w)));
        }
        if conn[4] {
            boxes.push(AABB::new(
                Vec3::new(cx, cy - hb, cz + w),
                Vec3::new(cx + w, cy + hb, 1.0),
            ));
        }
        if conn[5] {
            boxes.push(AABB::new(Vec3::new(cx, cy - hb, 0.0), Vec3::new(cx + w, cy + hb, cz)));
        }

        boxes
    }

    fn get_wireframe_vertices_world(
        &self,
        get_world_block: GetWorldBlock,
        wx: i32,
        wy: i32,
        wz: i32,
        variant: u16,
    ) -> Vec<Vec3> {
        let aabbs = self.get_local_aabbs_world(get_world_block, wx, wy, wz, variant);
        build_wireframe_from_aabbs(&aabbs)
    }
}

pub struct CenteredColumnHitbox {
    aabb: AABB,
    wireframe: [Vec3; 24],
}

fn build_column_wireframe(x0: f32, y0: f32, z0: f32, w: f32, h: f32) -> [Vec3; 24] {
    let x1 = x0 + w;
    let y1 = y0 + h;
    let z1 = z0 + w;
    [
        Vec3::new(x0, y0, z0),
        Vec3::new(x1, y0, z0),
        Vec3::new(x1, y0, z0),
        Vec3::new(x1, y1, z0),
        Vec3::new(x1, y1, z0),
        Vec3::new(x0, y1, z0),
        Vec3::new(x0, y1, z0),
        Vec3::new(x0, y0, z0),
        Vec3::new(x0, y0, z1),
        Vec3::new(x1, y0, z1),
        Vec3::new(x1, y0, z1),
        Vec3::new(x1, y1, z1),
        Vec3::new(x1, y1, z1),
        Vec3::new(x0, y1, z1),
        Vec3::new(x0, y1, z1),
        Vec3::new(x0, y0, z1),
        Vec3::new(x0, y0, z0),
        Vec3::new(x0, y0, z1),
        Vec3::new(x1, y0, z0),
        Vec3::new(x1, y0, z1),
        Vec3::new(x1, y1, z0),
        Vec3::new(x1, y1, z1),
        Vec3::new(x0, y1, z0),
        Vec3::new(x0, y1, z1),
    ]
}

impl CenteredColumnHitbox {
    pub fn new(size: f32, height: f32) -> &'static Self {
        let half = size * 0.5;
        let ox = 0.5 - half;
        let oz = 0.5 - half;
        let aabb = AABB::new(Vec3::new(ox, 0.0, oz), Vec3::new(ox + size, height, oz + size));
        let wireframe = build_column_wireframe(ox, 0.0, oz, size, height);
        Box::leak(Box::new(CenteredColumnHitbox { aabb, wireframe }))
    }
}

impl BlockHitbox for CenteredColumnHitbox {
    fn get_local_aabbs(&self, _: u16) -> Vec<AABB> {
        vec![self.aabb]
    }

    fn get_wireframe_vertices(&self, _: u16) -> Vec<Vec3> {
        self.wireframe.to_vec()
    }
}

const QUAD_WIREFRAME: [Vec3; 24] = [
    Vec3::new(0.25, 0.0, 0.25),
    Vec3::new(0.75, 0.0, 0.25),
    Vec3::new(0.75, 0.0, 0.25),
    Vec3::new(0.75, 0.5, 0.25),
    Vec3::new(0.75, 0.5, 0.25),
    Vec3::new(0.25, 0.5, 0.25),
    Vec3::new(0.25, 0.5, 0.25),
    Vec3::new(0.25, 0.0, 0.25),
    Vec3::new(0.25, 0.0, 0.75),
    Vec3::new(0.75, 0.0, 0.75),
    Vec3::new(0.75, 0.0, 0.75),
    Vec3::new(0.75, 0.5, 0.75),
    Vec3::new(0.75, 0.5, 0.75),
    Vec3::new(0.25, 0.5, 0.75),
    Vec3::new(0.25, 0.5, 0.75),
    Vec3::new(0.25, 0.0, 0.75),
    Vec3::new(0.25, 0.0, 0.25),
    Vec3::new(0.25, 0.0, 0.75),
    Vec3::new(0.75, 0.0, 0.25),
    Vec3::new(0.75, 0.0, 0.75),
    Vec3::new(0.75, 0.5, 0.25),
    Vec3::new(0.75, 0.5, 0.75),
    Vec3::new(0.25, 0.5, 0.25),
    Vec3::new(0.25, 0.5, 0.75),
];

pub struct BranchHitbox;

static BRANCH_HITBOX: BranchHitbox = BranchHitbox;

impl BranchHitbox {
    pub fn instance() -> &'static Self {
        &BRANCH_HITBOX
    }
}

impl BlockHitbox for BranchHitbox {
    fn get_local_aabbs(&self, _: u16) -> Vec<AABB> {
        Vec::new()
    }

    fn get_wireframe_vertices(&self, _: u16) -> Vec<Vec3> {
        QUAD_WIREFRAME.to_vec()
    }

    fn get_local_aabbs_world(
        &self,
        get_world_block: GetWorldBlock,
        wx: i32,
        wy: i32,
        wz: i32,
        _variant: u16,
    ) -> Vec<AABB> {
        let self_id = get_world_block(wx, wy, wz);
        let block_size = block::get_size(self_id);
        let conn = mesh_builder::get_branch_connections(get_world_block, wx, wy, wz);

        let hw = block_size * 0.5;
        let (extra_off_x, extra_off_z) = chunk_mesher::get_branch_offset(wx, wy, wz, block_size);
        let cx = 0.5 - hw + extra_off_x;
        let cz = 0.5 - hw + extra_off_z;

        let mut boxes = Vec::new();

        boxes.push(AABB::new(
            Vec3::new(cx, 0.0, cz),
            Vec3::new(cx + block_size, block_size, cz + block_size),
        ));

        if conn[0] {
            boxes.push(AABB::new(
                Vec3::new(cx + block_size, 0.0, cz),
                Vec3::new(1.0, block_size, cz + block_size),
            ));
        }
        if conn[1] {
            boxes.push(AABB::new(Vec3::new(0.0, 0.0, cz), Vec3::new(cx, block_size, cz + block_size)));
        }
        if conn[2] {
            boxes.push(AABB::new(
                Vec3::new(cx, block_size, cz),
                Vec3::new(cx + block_size, 1.0, cz + block_size),
            ));
        }
        if conn[3] {
            boxes.push(AABB::new(
                Vec3::new(cx, 0.0, cz),
                Vec3::new(cx + block_size, 0.0, cz + block_size),
            ));
        }
        if conn[4] {
            boxes.push(AABB::new(
                Vec3::new(cx, 0.0, cz + block_size),
                Vec3::new(cx + block_size, block_size, 1.0),
            ));
        }
        if conn[5] {
            boxes.push(AABB::new(
                Vec3::new(cx, 0.0, 0.0),
                Vec3::new(cx + block_size, block_size, cz),
            ));
        }

        boxes
    }

    fn get_wireframe_vertices_world(
        &self,
        get_world_block: GetWorldBlock,
        wx: i32,
        wy: i32,
        wz: i32,
        variant: u16,
    ) -> Vec<Vec3> {
        let aabbs = self.get_local_aabbs_world(get_world_block, wx, wy, wz, variant);
        build_wireframe_from_aabbs(&aabbs)
    }
}

pub struct RootHitbox;

static ROOT_HITBOX: RootHitbox = RootHitbox;

impl RootHitbox {
    pub fn instance() -> &'static Self {
        &ROOT_HITBOX
    }
}

impl BlockHitbox for RootHitbox {
    fn get_local_aabbs(&self, _: u16) -> Vec<AABB> {
        Vec::new()
    }

    fn get_wireframe_vertices(&self, _: u16) -> Vec<Vec3> {
        QUAD_WIREFRAME.to_vec()
    }

    fn get_local_aabbs_world(
        &self,
        get_world_block: GetWorldBlock,
        wx: i32,
        wy: i32,
        wz: i32,
        _variant: u16,
    ) -> Vec<AABB> {
        let self_id = get_world_block(wx, wy, wz);
        let block_size = block::get_size(self_id);
        let conn = mesh_builder::get_branch_connections(get_world_block, wx, wy, wz);

        let mut offset_x = 0.5 - block_size * 0.5;
        let mut offset_z = 0.5 - block_size * 0.5;

        if conn[0] {
            offset_x = 0.0;
        } else if conn[1] {
            offset_x = 1.0 - block_size;
        }
        if conn[4] {
            offset_z = 0.0;
        } else if conn[5] {
            offset_z = 1.0 - block_size;
        }

        if conn[3] {
            let below = get_world_block(wx, wy - 1, wz);
            if classifier::is_root(below) {
                let below_size = block::get_size(below);
                let below_hw = below_size * 0.5;
                let mut below_offset_x = 0.5 - below_hw;
                let mut below_offset_z = 0.5 - below_hw;

                let below_conn = [
                    classifier::is_root_like(get_world_block(wx + 1, wy - 1, wz)),
                    classifier::is_root_like(get_world_block(wx - 1, wy - 1, wz)),
                    classifier::is_root_like(get_world_block(wx, wy, wz)),
                    classifier::is_root_like(get_world_block(wx, wy - 2, wz)),
                    classifier::is_root_like(get_world_block(wx, wy - 1, wz + 1)),
                    classifier::is_root_like(get_world_block(wx, wy - 1, wz - 1)),
                ];

                if below_conn[0] {
                    below_offset_x = 0.0;
                } else if below_conn[1] {
                    below_offset_x = 1.0 - below_size;
                }
                if below_conn[4] {
                    below_offset_z = 0.0;
                } else if below_conn[5] {
                    below_offset_z = 1.0 - below_size;
                }

                offset_x = below_offset_x;
                offset_z = below_offset_z;
            }
        }

        let (extra_off_x, extra_off_z) = chunk_mesher::get_branch_offset(wx, wy, wz, block_size);
        let cx = (offset_x + extra_off_x).clamp(0.0, 1.0 - block_size);
        let cz = (offset_z + extra_off_z).clamp(0.0, 1.0 - block_size);

        let mut boxes = Vec::new();

        boxes.push(AABB::new(
            Vec3::new(cx, 0.0, cz),
            Vec3::new(cx + block_size, block_size, cz + block_size),
        ));

        if conn[0] {
            boxes.push(AABB::new(
                Vec3::new(cx + block_size, 0.0, cz),
                Vec3::new(1.0, block_size, cz + block_size),
            ));
        }
        if conn[1] {
            boxes.push(AABB::new(Vec3::new(0.0, 0.0, cz), Vec3::new(cx, block_size, cz + block_size)));
        }
        if conn[2] {
            boxes.push(AABB::new(
                Vec3::new(cx, block_size, cz),
                Vec3::new(cx + block_size, 1.0, cz + block_size),
            ));
        }
        if conn[3] {
            boxes.push(AABB::new(
                Vec3::new(cx, 0.0, cz),
                Vec3::new(cx + block_size, 0.0, cz + block_size),
            ));
        }
        if conn[4] {
            boxes.push(AABB::new(
                Vec3::new(cx, 0.0, cz + block_size),
                Vec3::new(cx + block_size, block_size, 1.0),
            ));
        }
        if conn[5] {
            boxes.push(AABB::new(
                Vec3::new(cx, 0.0, 0.0),
                Vec3::new(cx + block_size, block_size, cz),
            ));
        }

        boxes
    }

    fn get_wireframe_vertices_world(
        &self,
        get_world_block: GetWorldBlock,
        wx: i32,
        wy: i32,
        wz: i32,
        variant: u16,
    ) -> Vec<Vec3> {
        let aabbs = self.get_local_aabbs_world(get_world_block, wx, wy, wz, variant);
        build_wireframe_from_aabbs(&aabbs)
    }
}

pub struct DoorHitbox;

static DOOR_HITBOX: DoorHitbox = DoorHitbox;

const DOOR_T: f32 = 0.25;
const DOOR_H: f32 = 0.0;

const CLOSED_X_AABB: AABB =
    AABB::new(Vec3::new(0.0, 0.0, DOOR_H), Vec3::new(1.0, 1.0, DOOR_H + DOOR_T));
const CLOSED_Z_AABB: AABB =
    AABB::new(Vec3::new(DOOR_H, 0.0, 0.0), Vec3::new(DOOR_H + DOOR_T, 1.0, 1.0));
const OPEN_X_AABB: AABB = CLOSED_Z_AABB;
const OPEN_Z_AABB: AABB = CLOSED_X_AABB;

fn build_door_wireframe(x_min: f32, x_max: f32, z_min: f32, z_max: f32) -> [Vec3; 24] {
    [
        Vec3::new(x_min, 0.0, z_min),
        Vec3::new(x_max, 0.0, z_min),
        Vec3::new(x_max, 0.0, z_min),
        Vec3::new(x_max, 1.0, z_min),
        Vec3::new(x_max, 1.0, z_min),
        Vec3::new(x_min, 1.0, z_min),
        Vec3::new(x_min, 1.0, z_min),
        Vec3::new(x_min, 0.0, z_min),
        Vec3::new(x_min, 0.0, z_max),
        Vec3::new(x_max, 0.0, z_max),
        Vec3::new(x_max, 0.0, z_max),
        Vec3::new(x_max, 1.0, z_max),
        Vec3::new(x_max, 1.0, z_max),
        Vec3::new(x_min, 1.0, z_max),
        Vec3::new(x_min, 1.0, z_max),
        Vec3::new(x_min, 0.0, z_max),
        Vec3::new(x_min, 0.0, z_min),
        Vec3::new(x_min, 0.0, z_max),
        Vec3::new(x_max, 0.0, z_min),
        Vec3::new(x_max, 0.0, z_max),
        Vec3::new(x_max, 1.0, z_min),
        Vec3::new(x_max, 1.0, z_max),
        Vec3::new(x_min, 1.0, z_min),
        Vec3::new(x_min, 1.0, z_max),
    ]
}

impl DoorHitbox {
    pub fn instance() -> &'static Self {
        &DOOR_HITBOX
    }
}

impl BlockHitbox for DoorHitbox {
    fn get_local_aabbs(&self, variant: u16) -> Vec<AABB> {
        let x_axis = variant & 1 == 0;
        let open = variant & 2 != 0;
        let effective_x_axis = x_axis != open;
        if effective_x_axis {
            vec![CLOSED_X_AABB]
        } else {
            vec![CLOSED_Z_AABB]
        }
    }

    fn get_wireframe_vertices(&self, variant: u16) -> Vec<Vec3> {
        let x_axis = variant & 1 == 0;
        let open = variant & 2 != 0;
        let effective_x_axis = x_axis != open;
        if effective_x_axis {
            build_door_wireframe(0.0, 1.0, DOOR_H, DOOR_H + DOOR_T).to_vec()
        } else {
            build_door_wireframe(DOOR_H, DOOR_H + DOOR_T, 0.0, 1.0).to_vec()
        }
    }
}

pub struct RockHitbox;

static ROCK_HITBOX: RockHitbox = RockHitbox;

impl RockHitbox {
    pub fn instance() -> &'static Self {
        &ROCK_HITBOX
    }
}

impl BlockHitbox for RockHitbox {
    fn get_local_aabbs(&self, _: u16) -> Vec<AABB> {
        Vec::new()
    }

    fn get_wireframe_vertices(&self, _: u16) -> Vec<Vec3> {
        QUAD_WIREFRAME.to_vec()
    }

    fn get_local_aabbs_world(
        &self,
        get_world_block: GetWorldBlock,
        wx: i32,
        wy: i32,
        wz: i32,
        _variant: u16,
    ) -> Vec<AABB> {
        let self_id = get_world_block(wx, wy, wz);
        let block_size = block::get_size(self_id);

        let (offset_x, offset_z, size_x, size_y, size_z) =
            chunk_mesher::get_rock_offset(wx, wy, wz, block_size);
        let cx = (0.5 - size_x * 0.5 + offset_x).clamp(0.0, 1.0 - size_x);
        let cz = (0.5 - size_z * 0.5 + offset_z).clamp(0.0, 1.0 - size_z);

        vec![AABB::new(
            Vec3::new(cx, 0.0, cz),
            Vec3::new(cx + size_x, size_y, cz + size_z),
        )]
    }

    fn get_wireframe_vertices_world(
        &self,
        get_world_block: GetWorldBlock,
        wx: i32,
        wy: i32,
        wz: i32,
        variant: u16,
    ) -> Vec<Vec3> {
        let aabbs = self.get_local_aabbs_world(get_world_block, wx, wy, wz, variant);
        build_wireframe_from_aabbs(&aabbs)
    }
}

pub struct LanternHitbox;

static LANTERN_HITBOX: LanternHitbox = LanternHitbox;

const LANTERN_AABB: AABB =
    AABB::new(Vec3::new(0.25, 0.0, 0.25), Vec3::new(0.75, 0.5, 0.75));

impl LanternHitbox {
    pub fn instance() -> &'static Self {
        &LANTERN_HITBOX
    }
}

impl BlockHitbox for LanternHitbox {
    fn get_local_aabbs(&self, _: u16) -> Vec<AABB> {
        vec![LANTERN_AABB]
    }

    fn get_wireframe_vertices(&self, _: u16) -> Vec<Vec3> {
        QUAD_WIREFRAME.to_vec()
    }
}

pub struct CrystalHitbox;

static CRYSTAL_HITBOX: CrystalHitbox = CrystalHitbox;

const CRYSTAL_AABB: AABB =
    AABB::new(Vec3::new(0.3, 0.3, 0.3), Vec3::new(0.7, 0.7, 0.7));

const CRYSTAL_WIREFRAME: [Vec3; 24] = [
    Vec3::new(0.3, 0.3, 0.3),
    Vec3::new(0.7, 0.3, 0.3),
    Vec3::new(0.7, 0.3, 0.3),
    Vec3::new(0.7, 0.7, 0.3),
    Vec3::new(0.7, 0.7, 0.3),
    Vec3::new(0.3, 0.7, 0.3),
    Vec3::new(0.3, 0.7, 0.3),
    Vec3::new(0.3, 0.3, 0.3),
    Vec3::new(0.3, 0.3, 0.7),
    Vec3::new(0.7, 0.3, 0.7),
    Vec3::new(0.7, 0.3, 0.7),
    Vec3::new(0.7, 0.7, 0.7),
    Vec3::new(0.7, 0.7, 0.7),
    Vec3::new(0.3, 0.7, 0.7),
    Vec3::new(0.3, 0.7, 0.7),
    Vec3::new(0.3, 0.3, 0.7),
    Vec3::new(0.3, 0.3, 0.3),
    Vec3::new(0.3, 0.3, 0.7),
    Vec3::new(0.7, 0.3, 0.3),
    Vec3::new(0.7, 0.3, 0.7),
    Vec3::new(0.7, 0.7, 0.3),
    Vec3::new(0.7, 0.7, 0.7),
    Vec3::new(0.3, 0.7, 0.3),
    Vec3::new(0.3, 0.7, 0.7),
];

impl CrystalHitbox {
    pub fn instance() -> &'static Self {
        &CRYSTAL_HITBOX
    }
}

impl BlockHitbox for CrystalHitbox {
    fn get_local_aabbs(&self, _: u16) -> Vec<AABB> {
        vec![CRYSTAL_AABB]
    }

    fn get_wireframe_vertices(&self, _: u16) -> Vec<Vec3> {
        CRYSTAL_WIREFRAME.to_vec()
    }
}

#[cfg(test)]
mod wedge_tests {
    use super::*;

    #[test]
    fn wedge_shape_contains_matches_variant_orientation() {
        let upright = WedgeShape::from_variant(0);
        assert!(upright.contains_point(Vec3::new(0.5, 0.2, 0.5)));
        assert!(!upright.contains_point(Vec3::new(0.5, 0.7, 0.5)));

        // dir 2: высокая сторона -X, solid x <= 1 - y.
        let rot = WedgeShape::from_variant(2);
        assert!(rot.contains_point(Vec3::new(0.1, 0.8, 0.5)));
        assert!(!rot.contains_point(Vec3::new(0.9, 0.2, 0.5)));

        // 0x10: перевёрнутый клин, solid y + z >= 1.
        let inverted = WedgeShape::from_variant(0x10);
        assert!(inverted.contains_point(Vec3::new(0.5, 0.8, 0.5)));
        assert!(!inverted.contains_point(Vec3::new(0.5, 0.1, 0.5)));
    }

    #[test]
    fn wedge_shape_aabb_intersection_is_triangular() {
        let shape = WedgeShape::from_variant(0);
        // Коробка над низкой частью склона не пересекает клин.
        let above = AABB::new(Vec3::new(0.0, 0.6, 0.0), Vec3::new(1.0, 1.2, 0.5));
        assert!(!shape.intersects_aabb(&above));
        // Коробка внутри склона — пересекает.
        let inside = AABB::new(Vec3::new(0.0, 0.2, 0.3), Vec3::new(1.0, 0.4, 0.6));
        assert!(shape.intersects_aabb(&inside));
        // Коробка у высокой стенки наверху — пересекает.
        let top = AABB::new(Vec3::new(0.0, 0.8, 0.9), Vec3::new(1.0, 1.2, 1.0));
        assert!(shape.intersects_aabb(&top));
    }

    #[test]
    fn wedge_shape_raycast_hits_slope_with_slope_normal() {
        let shape = WedgeShape::from_variant(0);
        let (t, normal) = shape
            .raycast(Vec3::new(0.5, 2.0, 0.5), Vec3::NEG_Y, 10.0)
            .expect("ray hits slope");
        assert!((t - 1.5).abs() < 1e-3, "t={t}");
        assert!((normal.y - std::f32::consts::FRAC_1_SQRT_2).abs() < 1e-3);
        assert!((normal.z + std::f32::consts::FRAC_1_SQRT_2).abs() < 1e-3);

        // Луч мимо проекции клина не попадает.
        let miss = shape.raycast(Vec3::new(1.5, 2.0, 0.5), Vec3::NEG_Y, 10.0);
        assert!(miss.is_none());

        assert_eq!(shape.wireframe_vertices().len(), 18);
    }
}
