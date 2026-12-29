use glam::Vec3;

use crate::world::mesh_builder;
use crate::world::mesh_strategy::MeshContext;
use crate::world::mesh_strategy::MeshStrategy;

/// Провод: тонкий перекрёсток в центре блока плюс мостики к соседям-проводникам.
pub struct WireMeshStrategy;

static WIRE_MESH_STRATEGY: WireMeshStrategy = WireMeshStrategy;

impl WireMeshStrategy {
    pub fn instance() -> &'static Self {
        &WIRE_MESH_STRATEGY
    }
}

impl MeshStrategy for WireMeshStrategy {
    fn generate_mesh(&self, ctx: MeshContext) {
        const W: f32 = 0.25;
        const THICKNESS: f32 = 0.25;
        const CY: f32 = 0.5;
        let hw = W * 0.5;
        let hb = THICKNESS * 0.5;

        let conn = mesh_builder::get_wire_connections(ctx.get_world_block, ctx.wx, ctx.wy, ctx.wz);

        let verts = ctx.verts;
        let inds = ctx.inds;

        let center_origin = Vec3::new(0.5 - hw, CY - hb, 0.5 - hw);
        let center_size = Vec3::new(W, THICKNESS, W);
        let center_faces = self.compute_visible_faces(
            ctx.get_world_block, ctx.wx, ctx.wy, ctx.wz, center_origin, center_size,
        );
        if center_faces != mesh_builder::Faces::NONE {
            mesh_builder::add_box_culled(
                verts,
                inds,
                ctx.world_pos + center_origin,
                center_size,
                ctx.world_pos,
                ctx.color,
                ctx.ao,
                &ctx.uv_rects,
                center_faces,
            );
        }

        let bridges: [(Vec3, Vec3, bool); 6] = [
            (Vec3::new(0.5 + hw, CY - hb, 0.5 - hw), Vec3::new(0.5 - hw, THICKNESS, W), conn[0]),
            (Vec3::new(0.0, CY - hb, 0.5 - hw), Vec3::new(0.5 - hw, THICKNESS, W), conn[1]),
            (Vec3::new(0.5 - hw, CY + hb, 0.5 - hw), Vec3::new(W, 1.0 - CY - hb, W), conn[2]),
            (Vec3::new(0.5 - hw, 0.0, 0.5 - hw), Vec3::new(W, CY - hb, W), conn[3]),
            (Vec3::new(0.5 - hw, CY - hb, 0.5 + hw), Vec3::new(W, THICKNESS, 0.5 - hw), conn[4]),
            (Vec3::new(0.5 - hw, CY - hb, 0.0), Vec3::new(W, THICKNESS, 0.5 - hw), conn[5]),
        ];

        for (origin, size, active) in bridges {
            if !active {
                continue;
            }
            let faces = self.compute_visible_faces(
                ctx.get_world_block, ctx.wx, ctx.wy, ctx.wz, origin, size,
            );
            if faces != mesh_builder::Faces::NONE {
                mesh_builder::add_box_culled(
                    verts,
                    inds,
                    ctx.world_pos + origin,
                    size,
                    ctx.world_pos,
                    ctx.color,
                    ctx.ao,
                    &ctx.uv_rects,
                    faces,
                );
            }
        }
    }
}