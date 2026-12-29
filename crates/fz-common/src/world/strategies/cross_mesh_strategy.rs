use glam::Vec2;
use glam::Vec3;

use crate::world::mesh_strategy::MeshContext;
use crate::world::mesh_strategy::MeshStrategy;
use crate::world::vertex::Vertex;

/// Рендерит блок как две пересекающиеся диагональные плоскости
/// (cross/plus), как факелы, цветы и саженцы в Minecraft.
pub struct CrossMeshStrategy {
    size: f32,
}

impl CrossMeshStrategy {
    pub fn new(size: f32) -> &'static Self {
        Box::leak(Box::new(Self { size }))
    }
}

impl MeshStrategy for CrossMeshStrategy {
    fn generate_mesh(&self, ctx: MeshContext) {
        let uv_rect = ctx.uv_rects[0];
        let half = self.size * 0.5;
        let y0 = 0.0;
        let y1 = self.size;

        let u_min = uv_rect.x;
        let v_min = uv_rect.y;
        let u_max = uv_rect.z;
        let v_max = uv_rect.w;

        let o = ctx.world_pos;
        let color = ctx.color;
        let ao = ctx.ao;
        let verts = ctx.verts;
        let inds = ctx.inds;

        // Plane 1: diagonal from (-X,-Z) to (+X,+Z)
        add_quad(
            verts,
            inds,
            o + Vec3::new(0.5 - half, y0, 0.5 - half),
            o + Vec3::new(0.5 - half, y1, 0.5 - half),
            o + Vec3::new(0.5 + half, y1, 0.5 + half),
            o + Vec3::new(0.5 + half, y0, 0.5 + half),
            Vec3::new(1.0, 0.0, -1.0),
            color,
            ao,
            u_min,
            v_min,
            u_max,
            v_max,
        );

        // Plane 1 back face
        add_quad(
            verts,
            inds,
            o + Vec3::new(0.5 + half, y0, 0.5 + half),
            o + Vec3::new(0.5 + half, y1, 0.5 + half),
            o + Vec3::new(0.5 - half, y1, 0.5 - half),
            o + Vec3::new(0.5 - half, y0, 0.5 - half),
            Vec3::new(-1.0, 0.0, 1.0),
            color,
            ao,
            u_min,
            v_min,
            u_max,
            v_max,
        );

        // Plane 2: diagonal from (+X,-Z) to (-X,+Z)
        add_quad(
            verts,
            inds,
            o + Vec3::new(0.5 + half, y0, 0.5 - half),
            o + Vec3::new(0.5 + half, y1, 0.5 - half),
            o + Vec3::new(0.5 - half, y1, 0.5 + half),
            o + Vec3::new(0.5 - half, y0, 0.5 + half),
            Vec3::new(-1.0, 0.0, -1.0),
            color,
            ao,
            u_min,
            v_min,
            u_max,
            v_max,
        );

        // Plane 2 back face
        add_quad(
            verts,
            inds,
            o + Vec3::new(0.5 - half, y0, 0.5 + half),
            o + Vec3::new(0.5 - half, y1, 0.5 + half),
            o + Vec3::new(0.5 + half, y1, 0.5 - half),
            o + Vec3::new(0.5 + half, y0, 0.5 - half),
            Vec3::new(1.0, 0.0, 1.0),
            color,
            ao,
            u_min,
            v_min,
            u_max,
            v_max,
        );
    }
}

fn add_quad(
    verts: &mut Vec<Vertex>,
    inds: &mut Vec<u32>,
    v0: Vec3,
    v1: Vec3,
    v2: Vec3,
    v3: Vec3,
    normal: Vec3,
    color: Vec3,
    ao: f32,
    u_min: f32,
    v_min: f32,
    u_max: f32,
    v_max: f32,
) {
    let b = verts.len() as u32;
    verts.push(Vertex::new(v0, normal, color, ao, Vec2::new(u_min, v_max)));
    verts.push(Vertex::new(v1, normal, color, ao, Vec2::new(u_min, v_min)));
    verts.push(Vertex::new(v2, normal, color, ao, Vec2::new(u_max, v_min)));
    verts.push(Vertex::new(v3, normal, color, ao, Vec2::new(u_max, v_max)));
    inds.push(b);
    inds.push(b + 1);
    inds.push(b + 3);
    inds.push(b + 1);
    inds.push(b + 2);
    inds.push(b + 3);
}