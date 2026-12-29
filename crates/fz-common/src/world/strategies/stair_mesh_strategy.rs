use glam::Vec3;

use crate::world::block;
use crate::world::block::BlockId;
use crate::world::mesh_builder;
use crate::world::mesh_builder::StairDirection;
use crate::world::mesh_strategy::MeshContext;
use crate::world::mesh_strategy::MeshStrategy;

/// Лестница: плита слэба плюс подъёмники (ризеры) в зависимости от направления.
pub struct StairMeshStrategy;

static STAIR_MESH_STRATEGY: StairMeshStrategy = StairMeshStrategy;

impl StairMeshStrategy {
    pub fn instance() -> &'static Self {
        &STAIR_MESH_STRATEGY
    }
}

impl MeshStrategy for StairMeshStrategy {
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
        let direction = match ctx.variant & 0x0F {
            0 => StairDirection::North,
            1 => StairDirection::South,
            2 => StairDirection::East,
            3 => StairDirection::West,
            4 => StairDirection::NorthEast,
            5 => StairDirection::NorthWest,
            6 => StairDirection::SouthEast,
            7 => StairDirection::SouthWest,
            8 => StairDirection::InnerNorthEast,
            9 => StairDirection::InnerNorthWest,
            10 => StairDirection::InnerSouthEast,
            11 => StairDirection::InnerSouthWest,
            _ => StairDirection::North,
        };
        let upside_down = ctx.variant & 0x10 != 0;

        let slab_y = if upside_down { 0.5 } else { 0.0 };
        let riser_y = if upside_down { 0.0 } else { 0.5 };

        let slab_origin = Vec3::new(0.0, slab_y, 0.0);
        let slab_size = Vec3::new(1.0, 0.5, 1.0);
        let slab_faces = self.compute_visible_faces(
            ctx.get_world_block, ctx.wx, ctx.wy, ctx.wz, slab_origin, slab_size,
        );
        if slab_faces != mesh_builder::Faces::NONE {
            mesh_builder::add_box_culled_ao(
                ctx.verts,
                ctx.inds,
                ctx.world_pos + slab_origin,
                slab_size,
                ctx.world_pos,
                ctx.color,
                &ctx.uv_rects,
                slab_faces,
                ctx.get_world_block,
                ctx.wx,
                ctx.wy,
                ctx.wz,
            );
        }

        let risers: Vec<(Vec3, Vec3)> = match direction {
            StairDirection::North => vec![(Vec3::new(0.0, riser_y, 0.5), Vec3::new(1.0, riser_y + 0.5, 1.0))],
            StairDirection::South => vec![(Vec3::new(0.0, riser_y, 0.0), Vec3::new(1.0, riser_y + 0.5, 0.5))],
            StairDirection::East => vec![(Vec3::new(0.0, riser_y, 0.0), Vec3::new(0.5, riser_y + 0.5, 1.0))],
            StairDirection::West => vec![(Vec3::new(0.5, riser_y, 0.0), Vec3::new(1.0, riser_y + 0.5, 1.0))],
            StairDirection::NorthEast => vec![(Vec3::new(0.5, riser_y, 0.0), Vec3::new(1.0, riser_y + 0.5, 0.5))],
            StairDirection::NorthWest => vec![(Vec3::new(0.0, riser_y, 0.0), Vec3::new(0.5, riser_y + 0.5, 0.5))],
            StairDirection::SouthEast => vec![(Vec3::new(0.5, riser_y, 0.5), Vec3::new(1.0, riser_y + 0.5, 1.0))],
            StairDirection::SouthWest => vec![(Vec3::new(0.0, riser_y, 0.5), Vec3::new(0.5, riser_y + 0.5, 1.0))],
            StairDirection::InnerNorthEast => vec![
                (Vec3::new(0.0, riser_y, 0.5), Vec3::new(1.0, riser_y + 0.5, 1.0)),
                (Vec3::new(0.0, riser_y, 0.0), Vec3::new(0.5, riser_y + 0.5, 1.0)),
            ],
            StairDirection::InnerNorthWest => vec![
                (Vec3::new(0.0, riser_y, 0.5), Vec3::new(1.0, riser_y + 0.5, 1.0)),
                (Vec3::new(0.5, riser_y, 0.0), Vec3::new(1.0, riser_y + 0.5, 1.0)),
            ],
            StairDirection::InnerSouthEast => vec![
                (Vec3::new(0.0, riser_y, 0.0), Vec3::new(1.0, riser_y + 0.5, 0.5)),
                (Vec3::new(0.0, riser_y, 0.0), Vec3::new(0.5, riser_y + 0.5, 1.0)),
            ],
            StairDirection::InnerSouthWest => vec![
                (Vec3::new(0.0, riser_y, 0.0), Vec3::new(1.0, riser_y + 0.5, 0.5)),
                (Vec3::new(0.5, riser_y, 0.0), Vec3::new(1.0, riser_y + 0.5, 1.0)),
            ],
        };

        for riser in risers {
            let riser_origin = riser.0;
            let riser_size = riser.1 - riser.0;
            let riser_faces = self.compute_visible_faces(
                ctx.get_world_block, ctx.wx, ctx.wy, ctx.wz, riser_origin, riser_size,
            );
            if riser_faces != mesh_builder::Faces::NONE {
                mesh_builder::add_box_culled_ao(
                    ctx.verts,
                    ctx.inds,
                    ctx.world_pos + riser_origin,
                    riser_size,
                    ctx.world_pos,
                    ctx.color,
                    &ctx.uv_rects,
                    riser_faces,
                    ctx.get_world_block,
                    ctx.wx,
                    ctx.wy,
                    ctx.wz,
                );
            }
        }
    }
}