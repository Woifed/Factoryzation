use glam::Vec2;
use glam::Vec3;
use glam::Vec4;

use crate::world::mesh_builder;
use crate::world::mesh_strategy::MeshContext;
use crate::world::mesh_strategy::MeshStrategy;
use crate::world::vertex::Vertex;

/// Дверь: полный квадратный столб с торцевой текстурой на боковых рёбрах.
pub struct DoorMeshStrategy;

static DOOR_MESH_STRATEGY: DoorMeshStrategy = DoorMeshStrategy;

impl DoorMeshStrategy {
    pub fn instance() -> &'static Self {
        &DOOR_MESH_STRATEGY
    }
}

impl MeshStrategy for DoorMeshStrategy {
    fn generate_mesh(&self, ctx: MeshContext) {
        const THICKNESS: f32 = 0.25;

        let uv_rect = ctx.uv_rects[0];
        let x_axis = ctx.variant & 1 == 0;
        let open = ctx.variant & 2 != 0;
        let effective_x_axis = x_axis != open;

        let origin;
        let size;

        if effective_x_axis {
            origin = Vec3::new(0.0, 0.0, 0.0);
            size = Vec3::new(1.0, 1.0, THICKNESS);
        } else {
            origin = Vec3::new(0.0, 0.0, 0.0);
            size = Vec3::new(THICKNESS, 1.0, 1.0);
        }

        let faces = mesh_builder::Faces::ALL;

        let u_min = uv_rect.x;
        let v_min = uv_rect.y;
        let u_max = uv_rect.z;
        let v_max = uv_rect.w;

        let edge_uv = mesh_builder::get_uv_rect(10);
        let edge_x_face = scale_uv(edge_uv, size.z, size.y);
        let edge_y_face = scale_uv(edge_uv, size.x, size.z);
        let edge_z_face = scale_uv(edge_uv, size.x, size.y);

        let o = ctx.world_pos + origin;
        let verts = ctx.verts;
        let inds = ctx.inds;

        if faces.has(mesh_builder::Faces::RIGHT) {
            if !effective_x_axis {
                add_quad(
                    verts,
                    inds,
                    o + Vec3::new(size.x, 0.0, 0.0),
                    o + Vec3::new(size.x, size.y, 0.0),
                    o + Vec3::new(size.x, size.y, size.z),
                    o + Vec3::new(size.x, 0.0, size.z),
                    Vec3::new(1.0, 0.0, 0.0),
                    ctx.color,
                    ctx.ao,
                    u_min,
                    v_min,
                    u_max,
                    v_max,
                );
            } else {
                add_quad(
                    verts,
                    inds,
                    o + Vec3::new(size.x, 0.0, 0.0),
                    o + Vec3::new(size.x, size.y, 0.0),
                    o + Vec3::new(size.x, size.y, size.z),
                    o + Vec3::new(size.x, 0.0, size.z),
                    Vec3::new(1.0, 0.0, 0.0),
                    ctx.color,
                    ctx.ao,
                    edge_x_face.x,
                    edge_x_face.y,
                    edge_x_face.z,
                    edge_x_face.w,
                );
            }
        }

        if faces.has(mesh_builder::Faces::LEFT) {
            if !effective_x_axis {
                add_quad(
                    verts,
                    inds,
                    o + Vec3::new(0.0, 0.0, size.z),
                    o + Vec3::new(0.0, size.y, size.z),
                    o + Vec3::new(0.0, size.y, 0.0),
                    o + Vec3::new(0.0, 0.0, 0.0),
                    Vec3::new(-1.0, 0.0, 0.0),
                    ctx.color,
                    ctx.ao,
                    u_min,
                    v_min,
                    u_max,
                    v_max,
                );
            } else {
                add_quad(
                    verts,
                    inds,
                    o + Vec3::new(0.0, 0.0, size.z),
                    o + Vec3::new(0.0, size.y, size.z),
                    o + Vec3::new(0.0, size.y, 0.0),
                    o + Vec3::new(0.0, 0.0, 0.0),
                    Vec3::new(-1.0, 0.0, 0.0),
                    ctx.color,
                    ctx.ao,
                    edge_x_face.x,
                    edge_x_face.y,
                    edge_x_face.z,
                    edge_x_face.w,
                );
            }
        }

        if faces.has(mesh_builder::Faces::TOP) {
            add_quad(
                verts,
                inds,
                o + Vec3::new(0.0, size.y, 0.0),
                o + Vec3::new(0.0, size.y, size.z),
                o + Vec3::new(size.x, size.y, size.z),
                o + Vec3::new(size.x, size.y, 0.0),
                Vec3::new(0.0, 1.0, 0.0),
                ctx.color,
                ctx.ao,
                edge_y_face.x,
                edge_y_face.y,
                edge_y_face.z,
                edge_y_face.w,
            );
        }

        if faces.has(mesh_builder::Faces::BOTTOM) {
            add_quad(
                verts,
                inds,
                o + Vec3::new(0.0, 0.0, size.z),
                o + Vec3::new(0.0, 0.0, 0.0),
                o + Vec3::new(size.x, 0.0, 0.0),
                o + Vec3::new(size.x, 0.0, size.z),
                Vec3::new(0.0, -1.0, 0.0),
                ctx.color,
                ctx.ao,
                edge_y_face.x,
                edge_y_face.y,
                edge_y_face.z,
                edge_y_face.w,
            );
        }

        if faces.has(mesh_builder::Faces::FRONT) {
            if effective_x_axis {
                add_quad(
                    verts,
                    inds,
                    o + Vec3::new(size.x, 0.0, size.z),
                    o + Vec3::new(size.x, size.y, size.z),
                    o + Vec3::new(0.0, size.y, size.z),
                    o + Vec3::new(0.0, 0.0, size.z),
                    Vec3::new(0.0, 0.0, 1.0),
                    ctx.color,
                    ctx.ao,
                    u_min,
                    v_min,
                    u_max,
                    v_max,
                );
            } else {
                add_quad(
                    verts,
                    inds,
                    o + Vec3::new(size.x, 0.0, size.z),
                    o + Vec3::new(size.x, size.y, size.z),
                    o + Vec3::new(0.0, size.y, size.z),
                    o + Vec3::new(0.0, 0.0, size.z),
                    Vec3::new(0.0, 0.0, 1.0),
                    ctx.color,
                    ctx.ao,
                    edge_z_face.x,
                    edge_z_face.y,
                    edge_z_face.z,
                    edge_z_face.w,
                );
            }
        }

        if faces.has(mesh_builder::Faces::BACK) {
            if effective_x_axis {
                add_quad(
                    verts,
                    inds,
                    o + Vec3::new(0.0, 0.0, 0.0),
                    o + Vec3::new(0.0, size.y, 0.0),
                    o + Vec3::new(size.x, size.y, 0.0),
                    o + Vec3::new(size.x, 0.0, 0.0),
                    Vec3::new(0.0, 0.0, -1.0),
                    ctx.color,
                    ctx.ao,
                    u_min,
                    v_min,
                    u_max,
                    v_max,
                );
            } else {
                add_quad(
                    verts,
                    inds,
                    o + Vec3::new(0.0, 0.0, 0.0),
                    o + Vec3::new(0.0, size.y, 0.0),
                    o + Vec3::new(size.x, size.y, 0.0),
                    o + Vec3::new(size.x, 0.0, 0.0),
                    Vec3::new(0.0, 0.0, -1.0),
                    ctx.color,
                    ctx.ao,
                    edge_z_face.x,
                    edge_z_face.y,
                    edge_z_face.z,
                    edge_z_face.w,
                );
            }
        }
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

fn scale_uv(uv: Vec4, u_scale: f32, v_scale: f32) -> Vec4 {
    let u_range = uv.z - uv.x;
    let v_range = uv.w - uv.y;
    Vec4::new(uv.x, uv.w - v_range * v_scale, uv.x + u_range * u_scale, uv.w)
}