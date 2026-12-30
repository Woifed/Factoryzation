use glam::Vec2;
use glam::Vec3;
use glam::Vec4;

use crate::world::atlas_config::{DOOR_DOWN_TEX, DOOR_UP_TEX};
use crate::world::mesh_builder;
use crate::world::mesh_strategy::MeshContext;
use crate::world::mesh_strategy::MeshStrategy;
use crate::world::multiblock::DOOR_UPPER_BIT;
use crate::world::vertex::Vertex;

/// Дверь: мультиблок из двух половин (низ/верх). При меше якоря
/// (variant без бита `DOOR_UPPER_BIT`) генерируются обе половины, при
/// установленном бите — только верхняя.
pub struct DoorMeshStrategy;

static DOOR_MESH_STRATEGY: DoorMeshStrategy = DoorMeshStrategy;

impl DoorMeshStrategy {
    pub fn instance() -> &'static Self {
        &DOOR_MESH_STRATEGY
    }
}

impl MeshStrategy for DoorMeshStrategy {
    fn generate_mesh(&self, ctx: MeshContext) {
        let upper_only = ctx.variant & DOOR_UPPER_BIT != 0;
        let variant = ctx.variant & 3;

        let lower_uv = mesh_builder::get_uv_rect(DOOR_DOWN_TEX);
        let upper_uv = mesh_builder::get_uv_rect(DOOR_UP_TEX);

        if upper_only {
            generate_door_half_tex(
                ctx.verts,
                ctx.inds,
                ctx.world_pos + Vec3::new(0.0, 1.0, 0.0),
                variant,
                upper_uv,
                ctx.color,
                ctx.ao,
            );
        } else {
            generate_door_half_tex(
                ctx.verts,
                ctx.inds,
                ctx.world_pos,
                variant,
                lower_uv,
                ctx.color,
                ctx.ao,
            );
            generate_door_half_tex(
                ctx.verts,
                ctx.inds,
                ctx.world_pos + Vec3::new(0.0, 1.0, 0.0),
                variant,
                upper_uv,
                ctx.color,
                ctx.ao,
            );
        }
    }
}

#[allow(clippy::too_many_arguments)]
fn generate_door_half_tex(
    verts: &mut Vec<Vertex>,
    inds: &mut Vec<u32>,
    base: Vec3,
    variant: u16,
    uv_rect: Vec4,
    color: Vec3,
    ao: f32,
) {
    const THICKNESS: f32 = 0.25;

    let x_axis = variant & 1 == 0;
    let open = variant & 2 != 0;
    let effective_x_axis = x_axis != open;

    let size = if effective_x_axis {
        Vec3::new(1.0, 1.0, THICKNESS)
    } else {
        Vec3::new(THICKNESS, 1.0, 1.0)
    };

    let faces = mesh_builder::Faces::ALL;

    let u_min = uv_rect.x;
    let v_min = uv_rect.y;
    let u_max = uv_rect.z;
    let v_max = uv_rect.w;

    let edge_uv = mesh_builder::get_uv_rect(10);
    let edge_x_face = scale_uv(edge_uv, size.z, size.y);
    let edge_y_face = scale_uv(edge_uv, size.x, size.z);
    let edge_z_face = scale_uv(edge_uv, size.x, size.y);

    let o = base;

    if faces.has(mesh_builder::Faces::RIGHT) {
        if !effective_x_axis {
            add_quad(
                verts, inds,
                o + Vec3::new(size.x, 0.0, 0.0),
                o + Vec3::new(size.x, size.y, 0.0),
                o + Vec3::new(size.x, size.y, size.z),
                o + Vec3::new(size.x, 0.0, size.z),
                Vec3::new(1.0, 0.0, 0.0),
                color, ao,
                u_min, v_min, u_max, v_max,
            );
        } else {
            add_quad(
                verts, inds,
                o + Vec3::new(size.x, 0.0, 0.0),
                o + Vec3::new(size.x, size.y, 0.0),
                o + Vec3::new(size.x, size.y, size.z),
                o + Vec3::new(size.x, 0.0, size.z),
                Vec3::new(1.0, 0.0, 0.0),
                color, ao,
                edge_x_face.x, edge_x_face.y, edge_x_face.z, edge_x_face.w,
            );
        }
    }

    if faces.has(mesh_builder::Faces::LEFT) {
        if !effective_x_axis {
            add_quad(
                verts, inds,
                o + Vec3::new(0.0, 0.0, size.z),
                o + Vec3::new(0.0, size.y, size.z),
                o + Vec3::new(0.0, size.y, 0.0),
                o + Vec3::new(0.0, 0.0, 0.0),
                Vec3::new(-1.0, 0.0, 0.0),
                color, ao,
                u_min, v_min, u_max, v_max,
            );
        } else {
            add_quad(
                verts, inds,
                o + Vec3::new(0.0, 0.0, size.z),
                o + Vec3::new(0.0, size.y, size.z),
                o + Vec3::new(0.0, size.y, 0.0),
                o + Vec3::new(0.0, 0.0, 0.0),
                Vec3::new(-1.0, 0.0, 0.0),
                color, ao,
                edge_x_face.x, edge_x_face.y, edge_x_face.z, edge_x_face.w,
            );
        }
    }

    if faces.has(mesh_builder::Faces::TOP) {
        add_quad(
            verts, inds,
            o + Vec3::new(0.0, size.y, 0.0),
            o + Vec3::new(0.0, size.y, size.z),
            o + Vec3::new(size.x, size.y, size.z),
            o + Vec3::new(size.x, size.y, 0.0),
            Vec3::new(0.0, 1.0, 0.0),
            color, ao,
            edge_y_face.x, edge_y_face.y, edge_y_face.z, edge_y_face.w,
        );
    }

    if faces.has(mesh_builder::Faces::BOTTOM) {
        add_quad(
            verts, inds,
            o + Vec3::new(0.0, 0.0, size.z),
            o + Vec3::new(0.0, 0.0, 0.0),
            o + Vec3::new(size.x, 0.0, 0.0),
            o + Vec3::new(size.x, 0.0, size.z),
            Vec3::new(0.0, -1.0, 0.0),
            color, ao,
            edge_y_face.x, edge_y_face.y, edge_y_face.z, edge_y_face.w,
        );
    }

    if faces.has(mesh_builder::Faces::FRONT) {
        if effective_x_axis {
            add_quad(
                verts, inds,
                o + Vec3::new(size.x, 0.0, size.z),
                o + Vec3::new(size.x, size.y, size.z),
                o + Vec3::new(0.0, size.y, size.z),
                o + Vec3::new(0.0, 0.0, size.z),
                Vec3::new(0.0, 0.0, 1.0),
                color, ao,
                u_min, v_min, u_max, v_max,
            );
        } else {
            add_quad(
                verts, inds,
                o + Vec3::new(size.x, 0.0, size.z),
                o + Vec3::new(size.x, size.y, size.z),
                o + Vec3::new(0.0, size.y, size.z),
                o + Vec3::new(0.0, 0.0, size.z),
                Vec3::new(0.0, 0.0, 1.0),
                color, ao,
                edge_z_face.x, edge_z_face.y, edge_z_face.z, edge_z_face.w,
            );
        }
    }

    if faces.has(mesh_builder::Faces::BACK) {
        if effective_x_axis {
            add_quad(
                verts, inds,
                o + Vec3::new(0.0, 0.0, 0.0),
                o + Vec3::new(0.0, size.y, 0.0),
                o + Vec3::new(size.x, size.y, 0.0),
                o + Vec3::new(size.x, 0.0, 0.0),
                Vec3::new(0.0, 0.0, -1.0),
                color, ao,
                u_min, v_min, u_max, v_max,
            );
        } else {
            add_quad(
                verts, inds,
                o + Vec3::new(0.0, 0.0, 0.0),
                o + Vec3::new(0.0, size.y, 0.0),
                o + Vec3::new(size.x, size.y, 0.0),
                o + Vec3::new(size.x, 0.0, 0.0),
                Vec3::new(0.0, 0.0, -1.0),
                color, ao,
                edge_z_face.x, edge_z_face.y, edge_z_face.z, edge_z_face.w,
            );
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
