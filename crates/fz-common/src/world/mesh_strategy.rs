use std::collections::HashSet;

use glam::Vec2;
use glam::Vec3;
use glam::Vec4;

use crate::world::block::{self, BlockId};
use crate::world::classifier;
use crate::world::chunk_mesher;
use crate::world::mesh_builder;
use crate::world::vertex::Vertex;
use super::GetWorldBlock;

pub const EPSILON: f32 = 0.001;
pub const LOG_TOP_TEX_INDEX: i32 = 6;

pub struct MeshContext<'a> {
    pub verts: &'a mut Vec<Vertex>,
    pub inds: &'a mut Vec<u32>,
    pub world_pos: Vec3,
    pub block_id: BlockId,
    pub get_world_block: GetWorldBlock<'a>,
    pub wx: i32,
    pub wy: i32,
    pub wz: i32,
    pub color: Vec3,
    pub ao: f32,
    pub uv_rects: [Vec4; 6],
    pub variant: u16,
    pub exposed_log_tops: Option<&'a HashSet<(i32, i32, i32)>>,
}

impl<'a> MeshContext<'a> {
    pub fn get_world_block(&self, wx: i32, wy: i32, wz: i32) -> BlockId {
        (self.get_world_block)(wx, wy, wz)
    }
}

pub fn default_should_skip_neighbor_face(
    neighbor: BlockId,
    face: i32,
    current_axis_size: f32,
    neighbor_axis_size: f32,
    fills_perpendicular: bool,
    _size_x: f32,
    _size_y: f32,
    _size_z: f32,
) -> bool {
    !classifier::is_transparent(neighbor)
        && neighbor_axis_size >= current_axis_size
        && fills_perpendicular
        && classifier::neighbor_fills_perpendicular(neighbor, face)
}

pub trait MeshStrategy: Sync + Send {
    fn generate_mesh(&self, mut ctx: MeshContext) {
        self.generate_full_cube(&mut ctx)
    }

    fn is_solid_neighbor(&self, id: BlockId) -> bool {
        id != BlockId::Air && block::is_solid(id)
    }

    fn should_cull_face(
        &self,
        get_world_block: GetWorldBlock,
        wx: i32,
        wy: i32,
        wz: i32,
        face: i32,
        face_pos: f32,
    ) -> bool {
        match face {
            0 => face_pos >= 1.0 - EPSILON && self.is_solid_neighbor(get_world_block(wx + 1, wy, wz)),
            1 => face_pos <= EPSILON && self.is_solid_neighbor(get_world_block(wx - 1, wy, wz)),
            2 => face_pos >= 1.0 - EPSILON && self.is_solid_neighbor(get_world_block(wx, wy + 1, wz)),
            3 => face_pos <= EPSILON && self.is_solid_neighbor(get_world_block(wx, wy - 1, wz)),
            4 => face_pos >= 1.0 - EPSILON && self.is_solid_neighbor(get_world_block(wx, wy, wz + 1)),
            5 => face_pos <= EPSILON && self.is_solid_neighbor(get_world_block(wx, wy, wz - 1)),
            _ => false,
        }
    }

    fn compute_visible_faces(
        &self,
        get_world_block: GetWorldBlock,
        wx: i32,
        wy: i32,
        wz: i32,
        sub_origin: Vec3,
        sub_size: Vec3,
    ) -> mesh_builder::Faces {
        let mut visible_faces = mesh_builder::Faces::NONE;

        if !self.should_cull_face(get_world_block, wx, wy, wz, 0, sub_origin.x + sub_size.x) {
            visible_faces |= mesh_builder::Faces::RIGHT;
        }
        if !self.should_cull_face(get_world_block, wx, wy, wz, 1, sub_origin.x) {
            visible_faces |= mesh_builder::Faces::LEFT;
        }
        if !self.should_cull_face(get_world_block, wx, wy, wz, 2, sub_origin.y + sub_size.y) {
            visible_faces |= mesh_builder::Faces::TOP;
        }
        if !self.should_cull_face(get_world_block, wx, wy, wz, 3, sub_origin.y) {
            visible_faces |= mesh_builder::Faces::BOTTOM;
        }
        if !self.should_cull_face(get_world_block, wx, wy, wz, 4, sub_origin.z + sub_size.z) {
            visible_faces |= mesh_builder::Faces::FRONT;
        }
        if !self.should_cull_face(get_world_block, wx, wy, wz, 5, sub_origin.z) {
            visible_faces |= mesh_builder::Faces::BACK;
        }

        visible_faces
    }

    fn get_render_size(
        &self,
        block_id: BlockId,
        _get_world_block: GetWorldBlock,
        _wx: i32,
        _wy: i32,
        _wz: i32,
    ) -> (f32, f32, f32) {
        let block_size = block::get_size(block_id);
        let width_only = block::get_scale_width_only(block_id);
        let size_xz = block_size;
        let size_y = if width_only { 1.0 } else { block_size };
        (size_xz, size_y, size_xz)
    }

    fn get_render_offset(&self, size_x: f32, size_y: f32, size_z: f32) -> (f32, f32, f32) {
        ((1.0 - size_x) * 0.5, (1.0 - size_y) * 0.5, (1.0 - size_z) * 0.5)
    }

    fn should_skip_neighbor_face(
        &self,
        neighbor: BlockId,
        face: i32,
        current_axis_size: f32,
        neighbor_axis_size: f32,
        fills_perpendicular: bool,
        size_x: f32,
        size_y: f32,
        size_z: f32,
    ) -> bool {
        default_should_skip_neighbor_face(
            neighbor,
            face,
            current_axis_size,
            neighbor_axis_size,
            fills_perpendicular,
            size_x,
            size_y,
            size_z,
        )
    }

    fn get_vertex_ao(
        &self,
        get_world_block: GetWorldBlock,
        wx: i32,
        wy: i32,
        wz: i32,
        face: i32,
        vertex: i32,
        _block_id: BlockId,
    ) -> f32 {
        chunk_mesher::compute_vertex_ao(get_world_block, wx, wy, wz, face, vertex)
    }

    fn get_vertex_uv(
        &self,
        _block_id: BlockId,
        face: i32,
        vertex: i32,
        u_min: f32,
        u_max: f32,
        v_min: f32,
        v_max: f32,
        size_x: f32,
        size_y: f32,
        _get_world_block: GetWorldBlock,
        _wx: i32,
        _wy: i32,
        _wz: i32,
    ) -> (f32, f32) {
        let uv_crop_x = (1.0 - size_x) * 0.5;
        let uv_crop_y = (1.0 - size_y) * 0.5;
        let (u, v) = chunk_mesher::FACE_UVS[face as usize][vertex as usize];
        let uv_u = u_min + (uv_crop_x + u * size_x) * (u_max - u_min);
        let uv_v = v_min + (uv_crop_y + v * size_y) * (v_max - v_min);
        (uv_u, uv_v)
    }

    fn generate_full_cube(&self, ctx: &mut MeshContext) {
        let (size_x, size_y, size_z) =
            self.get_render_size(ctx.block_id, ctx.get_world_block, ctx.wx, ctx.wy, ctx.wz);
        let (offset_x, offset_y, offset_z) = self.get_render_offset(size_x, size_y, size_z);

        let mut rects = ctx.uv_rects;
        if let Some(tops) = ctx.exposed_log_tops {
            if tops.contains(&(ctx.wx, ctx.wy, ctx.wz)) {
                rects[2] = mesh_builder::get_uv_rect(LOG_TOP_TEX_INDEX);
            }
        }

        for face in 0..6 {
            let (nx, ny, nz) = chunk_mesher::NEIGHBOR_OFFSETS[face as usize];
            let neighbor = ctx.get_world_block(ctx.wx + nx, ctx.wy + ny, ctx.wz + nz);

            let current_axis_size = match face {
                0 | 1 => size_x,
                2 | 3 => size_y,
                _ => size_z,
            };
            let neighbor_axis_size = classifier::get_axis_size(neighbor, face);
            let fills_perpendicular = if face == 0 || face == 1 {
                size_y >= 1.0 && size_z >= 1.0
            } else if face == 2 || face == 3 {
                size_x >= 1.0 && size_z >= 1.0
            } else {
                size_x >= 1.0 && size_y >= 1.0
            };

            if self.should_skip_neighbor_face(
                neighbor,
                face,
                current_axis_size,
                neighbor_axis_size,
                fills_perpendicular,
                size_x,
                size_y,
                size_z,
            ) {
                continue;
            }

            let base_index = ctx.verts.len() as u32;
            let face_verts = chunk_mesher::FACE_VERTICES[face as usize];
            let normal = chunk_mesher::FACE_NORMALS[face as usize];
            let rect = rects[face as usize];

            for v in 0..4 {
                let ao = self.get_vertex_ao(
                    ctx.get_world_block, ctx.wx, ctx.wy, ctx.wz, face, v, ctx.block_id,
                );
                let (uv_u, uv_v) = self.get_vertex_uv(
                    ctx.block_id,
                    face,
                    v,
                    rect.x,
                    rect.z,
                    rect.y,
                    rect.w,
                    size_x,
                    size_y,
                    ctx.get_world_block,
                    ctx.wx,
                    ctx.wy,
                    ctx.wz,
                );

                let scaled_vert = Vec3::new(
                    offset_x + face_verts[v as usize].x * size_x,
                    offset_y + face_verts[v as usize].y * size_y,
                    offset_z + face_verts[v as usize].z * size_z,
                );

                ctx.verts.push(Vertex::new(
                    ctx.world_pos + scaled_vert,
                    normal,
                    ctx.color,
                    ao,
                    Vec2::new(uv_u, uv_v),
                ));
            }

            ctx.inds.push(base_index);
            ctx.inds.push(base_index + 1);
            ctx.inds.push(base_index + 3);
            ctx.inds.push(base_index + 1);
            ctx.inds.push(base_index + 2);
            ctx.inds.push(base_index + 3);
        }
    }
}
