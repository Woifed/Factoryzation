use glam::Vec3;

use crate::world::block;
use crate::world::block::BlockId;
use crate::world::mesh_builder;
use crate::world::mesh_builder::PlateAxis;
use crate::world::mesh_strategy::MeshContext;
use crate::world::mesh_strategy::MeshStrategy;

/// Плита: тонкая пластина на полу или вертикальной стенке.
pub struct PlateMeshStrategy {
    axis: PlateAxis,
    thickness: f32,
}

impl PlateMeshStrategy {
    pub fn new(axis: PlateAxis, thickness: f32) -> &'static Self {
        Box::leak(Box::new(Self { axis, thickness }))
    }
}

impl MeshStrategy for PlateMeshStrategy {
    fn is_solid_neighbor(&self, id: BlockId) -> bool {
        if id == BlockId::Air {
            return false;
        }
        if !block::is_solid(id) {
            return false;
        }
        // Only full-cube blocks fully cover a face; never cull against other
        // custom-shaped blocks (stairs/plates) or you see through the gaps.
        block::get_mesh_strategy(id).is_none()
    }

    fn generate_mesh(&self, ctx: MeshContext) {
        let origin;
        let size;

        if self.axis == PlateAxis::Horizontal {
            let offset_y = if ctx.variant != 0 { 0.5 } else { 0.0 };
            origin = Vec3::new(0.0, offset_y, 0.0);
            size = Vec3::new(1.0, self.thickness, 1.0);
        } else {
            match ctx.variant {
                0 => {
                    origin = Vec3::new(0.0, 0.0, 0.0);
                    size = Vec3::new(self.thickness, 1.0, 1.0);
                }
                1 => {
                    origin = Vec3::new(1.0 - self.thickness, 0.0, 0.0);
                    size = Vec3::new(self.thickness, 1.0, 1.0);
                }
                2 => {
                    origin = Vec3::new(0.0, 0.0, 0.0);
                    size = Vec3::new(1.0, 1.0, self.thickness);
                }
                3 => {
                    origin = Vec3::new(0.0, 0.0, 1.0 - self.thickness);
                    size = Vec3::new(1.0, 1.0, self.thickness);
                }
                _ => {
                    origin = Vec3::new(0.0, 0.0, 0.0);
                    size = Vec3::new(self.thickness, 1.0, 1.0);
                }
            }
        }

        let faces = self.compute_visible_faces(
            ctx.get_world_block, ctx.wx, ctx.wy, ctx.wz, origin, size,
        );
        if faces != mesh_builder::Faces::NONE {
            mesh_builder::add_box_culled_ao(
                ctx.verts,
                ctx.inds,
                ctx.world_pos + origin,
                size,
                ctx.world_pos,
                ctx.color,
                &ctx.uv_rects,
                faces,
                ctx.get_world_block,
                ctx.wx,
                ctx.wy,
                ctx.wz,
            );
        }
    }
}