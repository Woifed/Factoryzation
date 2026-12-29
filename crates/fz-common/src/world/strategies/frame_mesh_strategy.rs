use glam::Vec2;
use glam::Vec3;

use crate::world::mesh_builder;
use crate::world::mesh_strategy::MeshContext;
use crate::world::mesh_strategy::MeshStrategy;
use crate::world::vertex::Vertex;

/// Рамка: два слоя квадратов (лицевая и тыльная сторона) с отсечением по соседям.
pub struct FrameMeshStrategy;

static FRAME_MESH_STRATEGY: FrameMeshStrategy = FrameMeshStrategy;

const NORMALS: [Vec3; 6] = [
    Vec3::new(1.0, 0.0, 0.0),
    Vec3::new(-1.0, 0.0, 0.0),
    Vec3::new(0.0, 1.0, 0.0),
    Vec3::new(0.0, -1.0, 0.0),
    Vec3::new(0.0, 0.0, 1.0),
    Vec3::new(0.0, 0.0, -1.0),
];

const FACE_VERTS: [[Vec3; 4]; 6] = [
    [
        Vec3::new(1.0, 0.0, 0.0),
        Vec3::new(1.0, 1.0, 0.0),
        Vec3::new(1.0, 1.0, 1.0),
        Vec3::new(1.0, 0.0, 1.0),
    ],
    [
        Vec3::new(0.0, 0.0, 1.0),
        Vec3::new(0.0, 1.0, 1.0),
        Vec3::new(0.0, 1.0, 0.0),
        Vec3::new(0.0, 0.0, 0.0),
    ],
    [
        Vec3::new(0.0, 1.0, 0.0),
        Vec3::new(0.0, 1.0, 1.0),
        Vec3::new(1.0, 1.0, 1.0),
        Vec3::new(1.0, 1.0, 0.0),
    ],
    [
        Vec3::new(0.0, 0.0, 1.0),
        Vec3::new(0.0, 0.0, 0.0),
        Vec3::new(1.0, 0.0, 0.0),
        Vec3::new(1.0, 0.0, 1.0),
    ],
    [
        Vec3::new(1.0, 0.0, 1.0),
        Vec3::new(1.0, 1.0, 1.0),
        Vec3::new(0.0, 1.0, 1.0),
        Vec3::new(0.0, 0.0, 1.0),
    ],
    [
        Vec3::new(0.0, 0.0, 0.0),
        Vec3::new(0.0, 1.0, 0.0),
        Vec3::new(1.0, 1.0, 0.0),
        Vec3::new(1.0, 0.0, 0.0),
    ],
];

impl FrameMeshStrategy {
    pub fn instance() -> &'static Self {
        &FRAME_MESH_STRATEGY
    }
}

impl MeshStrategy for FrameMeshStrategy {
    fn generate_mesh(&self, ctx: MeshContext) {
        let uv_rect = ctx.uv_rects[0];
        let u_min = uv_rect.x;
        let v_min = uv_rect.y;
        let u_max = uv_rect.z;
        let v_max = uv_rect.w;

        for f in 0..6 {
            let face_pos = match f {
                0 => 1.0,
                1 => 0.0,
                2 => 1.0,
                3 => 0.0,
                4 => 1.0,
                5 => 0.0,
                _ => 0.0,
            };

            let cull_front = self.should_cull_face(ctx.get_world_block, ctx.wx, ctx.wy, ctx.wz, f, face_pos);

            let n = NORMALS[f as usize];
            let fv = FACE_VERTS[f as usize];

            if !cull_front {
                let b = ctx.verts.len() as u32;

                for v in 0..4 {
                    let pos = ctx.world_pos + fv[v];
                    let u = u_min + mesh_builder::QUAD_UVS[v].0 * (u_max - u_min);
                    let v_coord = v_min + mesh_builder::QUAD_UVS[v].1 * (v_max - v_min);
                    ctx.verts.push(Vertex::new(pos, n, ctx.color, ctx.ao, Vec2::new(u, v_coord)));
                }

                ctx.inds.push(b);
                ctx.inds.push(b + 1);
                ctx.inds.push(b + 3);
                ctx.inds.push(b + 1);
                ctx.inds.push(b + 2);
                ctx.inds.push(b + 3);
            }

            {
                let n_back = -n;
                let b_back = ctx.verts.len() as u32;

                ctx.verts.push(Vertex::new(ctx.world_pos + fv[0], n_back, ctx.color, ctx.ao, Vec2::new(u_min, v_max)));
                ctx.verts.push(Vertex::new(ctx.world_pos + fv[3], n_back, ctx.color, ctx.ao, Vec2::new(u_max, v_max)));
                ctx.verts.push(Vertex::new(ctx.world_pos + fv[2], n_back, ctx.color, ctx.ao, Vec2::new(u_max, v_min)));
                ctx.verts.push(Vertex::new(ctx.world_pos + fv[1], n_back, ctx.color, ctx.ao, Vec2::new(u_min, v_min)));

                ctx.inds.push(b_back);
                ctx.inds.push(b_back + 1);
                ctx.inds.push(b_back + 3);
                ctx.inds.push(b_back + 1);
                ctx.inds.push(b_back + 2);
                ctx.inds.push(b_back + 3);
            }
        }
    }
}