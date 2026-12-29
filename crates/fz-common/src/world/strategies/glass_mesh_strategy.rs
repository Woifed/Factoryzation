use glam::Vec2;
use glam::Vec3;
use glam::Vec4;

use crate::world::block::BlockId;
use crate::world::chunk_mesher;
use crate::world::classifier;
use crate::world::mesh_builder;
use crate::world::mesh_strategy::default_should_skip_neighbor_face;
use crate::world::mesh_strategy::MeshContext;
use crate::world::mesh_strategy::MeshStrategy;
use crate::world::vertex::Vertex;

/// Толщина рамки стекла: 1px на каждой стороне 16px тайла, так что внутренние
/// 14x14 тела никогда не затрагиваются.
const FRAME_UV: f32 = 1.0 / 16.0;

/// Стекло: рендерится кубом, но соединяется с соседним стеклом. Рамка скрывается
/// на каждом ребре, касающемся другого блока стекла, так что панели читаются как
/// одна поверхность. Центральное тело всегда сэмплируется при константном масштабе
/// (9-slice), так что текстура никогда не растягивается.
pub struct GlassMeshStrategy;

static GLASS_MESH_STRATEGY: GlassMeshStrategy = GlassMeshStrategy;

impl GlassMeshStrategy {
    pub fn instance() -> &'static Self {
        &GLASS_MESH_STRATEGY
    }
}

impl MeshStrategy for GlassMeshStrategy {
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
        // Skip internal faces between two glass blocks so a glass region reads
        // as a single pane. Must not depend on IsTransparent (leaves are also
        // transparent but keep their internal faces).
        if neighbor == BlockId::Glass {
            return true;
        }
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

    fn generate_mesh(&self, ctx: MeshContext) {
        let (size_x, size_y, size_z) =
            self.get_render_size(ctx.block_id, ctx.get_world_block, ctx.wx, ctx.wy, ctx.wz);
        let (offset_x, offset_y, offset_z) = self.get_render_offset(size_x, size_y, size_z);

        let rects = ctx.uv_rects;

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

            let normal = chunk_mesher::FACE_NORMALS[face as usize];
            let rect = rects[face as usize];

            let (u_axis, u_sign, v_axis, v_sign) = chunk_mesher::FACE_UV_AXIS[face as usize];
            let lo = chunk_mesher::axis_offset(u_axis, -u_sign);
            let hi = chunk_mesher::axis_offset(u_axis, u_sign);
            let bo = chunk_mesher::axis_offset(v_axis, -v_sign);
            let to = chunk_mesher::axis_offset(v_axis, v_sign);

            let conn_l = ctx.get_world_block(ctx.wx + lo.0, ctx.wy + lo.1, ctx.wz + lo.2) == BlockId::Glass;
            let conn_r = ctx.get_world_block(ctx.wx + hi.0, ctx.wy + hi.1, ctx.wz + hi.2) == BlockId::Glass;
            let conn_b = ctx.get_world_block(ctx.wx + bo.0, ctx.wy + bo.1, ctx.wz + bo.2) == BlockId::Glass;
            let conn_t = ctx.get_world_block(ctx.wx + to.0, ctx.wy + to.1, ctx.wz + to.2) == BlockId::Glass;

            add_connected_glass_face(
                ctx.verts,
                ctx.inds,
                ctx.world_pos,
                offset_x,
                offset_y,
                offset_z,
                size_x,
                size_y,
                size_z,
                face,
                normal,
                ctx.color,
                ctx.ao,
                rect,
                conn_l,
                conn_r,
                conn_b,
                conn_t,
                FRAME_UV,
            );
        }
    }
}

/// Строит одну грань стекла как сетку 3x3. Внешняя рамочная полоса рисуется 1:1
/// на рёбрах, НЕ соединённых со стеклом; на соединённых рёбрах рамочная полоса
/// полностью пропускается, так что граница исчезает и панель читается как
/// единая непрерывная поверхность. Центральное тело сохраняет константный масштаб 1:1.
#[allow(clippy::too_many_arguments)]
fn add_connected_glass_face(
    verts: &mut Vec<Vertex>,
    inds: &mut Vec<u32>,
    world_pos: Vec3,
    ox: f32,
    oy: f32,
    oz: f32,
    sx: f32,
    sy: f32,
    sz: f32,
    face: i32,
    normal: Vec3,
    color: Vec3,
    ao: f32,
    rect: Vec4,
    conn_l: bool,
    conn_r: bool,
    conn_b: bool,
    conn_t: bool,
    fw: f32,
) {
    let fv = chunk_mesher::FACE_VERTICES[face as usize];
    let u_min = rect.x;
    let u_max = rect.z;
    let v_min = rect.y;
    let v_max = rect.w;
    let u_span = u_max - u_min;
    let v_span = v_max - v_min;

    let pos = |s: f32, t: f32| -> Vec3 {
        let p = (1.0 - s) * (1.0 - t) * fv[2]
            + (1.0 - s) * t * fv[3]
            + s * (1.0 - t) * fv[1]
            + s * t * fv[0];
        world_pos + Vec3::new(ox + p.x * sx, oy + p.y * sy, oz + p.z * sz)
    };

    for i in 0..3 {
        for j in 0..3 {
            // Hide a frame cell only when its edge touches another glass
            // block. An edge-middle cell is dropped when that edge is
            // connected; a corner cell is dropped only when BOTH adjacent
            // edges are connected, so a non-connected frame keeps its full
            // corners. The centre body is always drawn at a constant 1:1
            // scale, so the texture never stretches.
            let skip = match (i, j) {
                (1, 1) => false,
                (0, 1) => conn_l,
                (2, 1) => conn_r,
                (1, 0) => conn_b,
                (1, 2) => conn_t,
                (0, 0) => conn_l && conn_b,
                (2, 0) => conn_r && conn_b,
                (0, 2) => conn_l && conn_t,
                (2, 2) => conn_r && conn_t,
                _ => false,
            };
            if skip {
                continue;
            }

            let s0 = if i == 0 { 0.0 } else if i == 1 { fw } else { 1.0 - fw };
            let s1 = if i == 0 { fw } else if i == 1 { 1.0 - fw } else { 1.0 };
            let t0 = if j == 0 { 0.0 } else if j == 1 { fw } else { 1.0 - fw };
            let t1 = if j == 0 { fw } else if j == 1 { 1.0 - fw } else { 1.0 };

            let (u0, u1) = if i == 0 {
                (u_min, u_min + fw * u_span)
            } else if i == 2 {
                (u_max - fw * u_span, u_max)
            } else {
                (u_min + fw * u_span, u_max - fw * u_span)
            };

            let (v0t, v1t) = if j == 0 {
                (v_min, v_min + fw * v_span)
            } else if j == 2 {
                (v_max - fw * v_span, v_max)
            } else {
                (v_min + fw * v_span, v_max - fw * v_span)
            };

            let a = pos(s1, t1);
            let b = pos(s1, t0);
            let c = pos(s0, t0);
            let d = pos(s0, t1);
            let uv_a = Vec2::new(u1, v1t);
            let uv_b = Vec2::new(u1, v0t);
            let uv_c = Vec2::new(u0, v0t);
            let uv_d = Vec2::new(u0, v1t);

            let q = mesh_builder::quad(a, b, c, d, normal, color, ao, uv_a, uv_b, uv_c, uv_d);
            let base_idx = verts.len() as u32;
            verts.extend(q.0);
            for idx in q.1 {
                inds.push(base_idx + idx);
            }
        }
    }
}