use glam::Vec2;
use glam::Vec3;
use glam::Vec4;

use crate::world::atlas_config;
use crate::world::block::BlockId;
use crate::world::block_connection;
use crate::world::chunk_mesher;
use crate::world::classifier;
use crate::world::vertex::Vertex;
use super::GetWorldBlock;

#[derive(Clone, Copy, PartialEq, Eq)]
pub struct Faces(pub u8);

impl Faces {
    pub const NONE: Self = Self(0);
    pub const RIGHT: Self = Self(1 << 0);
    pub const LEFT: Self = Self(1 << 1);
    pub const TOP: Self = Self(1 << 2);
    pub const BOTTOM: Self = Self(1 << 3);
    pub const FRONT: Self = Self(1 << 4);
    pub const BACK: Self = Self(1 << 5);
    pub const ALL: Self = Self(0x3F);

    pub const fn has(self, other: Self) -> bool {
        (self.0 & other.0) == other.0
    }
}

impl std::ops::BitOr for Faces {
    type Output = Self;

    fn bitor(self, rhs: Self) -> Self {
        Self(self.0 | rhs.0)
    }
}

impl std::ops::BitOrAssign for Faces {
    fn bitor_assign(&mut self, rhs: Self) {
        self.0 |= rhs.0;
    }
}

#[derive(Clone, Copy, PartialEq, Eq)]
#[repr(u8)]
pub enum StairDirection {
    North = 0,
    South = 1,
    East = 2,
    West = 3,
    NorthEast = 4,
    NorthWest = 5,
    SouthEast = 6,
    SouthWest = 7,
    InnerNorthEast = 8,
    InnerNorthWest = 9,
    InnerSouthEast = 10,
    InnerSouthWest = 11,
}

#[derive(Clone, Copy, PartialEq, Eq)]
#[repr(u8)]
pub enum PlateAxis {
    Horizontal = 0,
    VerticalX = 1,
    VerticalZ = 2,
}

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

pub(crate) const QUAD_UVS: [(f32, f32); 4] = [(0.0, 1.0), (0.0, 0.0), (1.0, 0.0), (1.0, 1.0)];

pub fn get_uv_rect(tex_idx: i32) -> Vec4 {
    let columns = atlas_config::columns() as i32;
    let rows = atlas_config::rows() as i32;
    let col = tex_idx % columns;
    let row = tex_idx / columns;
    Vec4::new(
        col as f32 / columns as f32,
        row as f32 / rows as f32,
        (col + 1) as f32 / columns as f32,
        (row + 1) as f32 / rows as f32,
    )
}

pub fn triangle(
    v0: Vec3,
    v1: Vec3,
    v2: Vec3,
    normal: Vec3,
    color: Vec3,
    ao: f32,
    uv0: Vec2,
    uv1: Vec2,
    uv2: Vec2,
) -> (Vec<Vertex>, Vec<u32>) {
    (
        vec![
            Vertex::new(v0, normal, color, ao, uv0),
            Vertex::new(v1, normal, color, ao, uv1),
            Vertex::new(v2, normal, color, ao, uv2),
        ],
        vec![0, 1, 2],
    )
}

pub fn quad(
    v0: Vec3,
    v1: Vec3,
    v2: Vec3,
    v3: Vec3,
    normal: Vec3,
    color: Vec3,
    ao: f32,
    uv0: Vec2,
    uv1: Vec2,
    uv2: Vec2,
    uv3: Vec2,
) -> (Vec<Vertex>, Vec<u32>) {
    (
        vec![
            Vertex::new(v0, normal, color, ao, uv0),
            Vertex::new(v1, normal, color, ao, uv1),
            Vertex::new(v2, normal, color, ao, uv2),
            Vertex::new(v3, normal, color, ao, uv3),
        ],
        vec![0, 1, 3, 1, 2, 3],
    )
}
pub fn cube(
    origin: Vec3,
    size: Vec3,
    faces: Faces,
    color: Vec3,
    ao: f32,
    uv_rect: Vec4,
) -> (Vec<Vertex>, Vec<u32>) {
    let mut verts: Vec<Vertex> = Vec::with_capacity(24);
    let mut inds: Vec<u32> = Vec::with_capacity(36);
    let mut base_idx: u32 = 0;

    let u_min = uv_rect.x;
    let v_min = uv_rect.y;
    let u_max = uv_rect.z;
    let v_max = uv_rect.w;

    for f in 0..6 {
        if !faces.has(Faces(1 << f)) {
            continue;
        }

        let n = NORMALS[f];
        let fv = FACE_VERTS[f];

        for v in 0..4 {
            let pos = origin + fv[v] * size;
            let u = u_min + QUAD_UVS[v].0 * (u_max - u_min);
            let v_ = v_min + QUAD_UVS[v].1 * (v_max - v_min);
            verts.push(Vertex::new(pos, n, color, ao, Vec2::new(u, v_)));
        }

        inds.push(base_idx);
        inds.push(base_idx + 1);
        inds.push(base_idx + 3);
        inds.push(base_idx + 1);
        inds.push(base_idx + 2);
        inds.push(base_idx + 3);
        base_idx += 4;
    }

    (verts, inds)
}

pub fn full_cube(
    origin: Vec3,
    size: Vec3,
    color: Vec3,
    ao: f32,
    uv_rect: Vec4,
) -> (Vec<Vertex>, Vec<u32>) {
    cube(origin, size, Faces::ALL, color, ao, uv_rect)
}

#[allow(clippy::too_many_arguments)]
pub fn stair(
    verts: &mut Vec<Vertex>,
    inds: &mut Vec<u32>,
    origin: Vec3,
    direction: StairDirection,
    upside_down: bool,
    color: Vec3,
    ao: f32,
    uv_rect: Vec4,
) {
    let slab_y = if upside_down { 0.5 } else { 0.0 };
    let riser_y = if upside_down { 0.0 } else { 0.5 };

    add_box_tiled(
        verts,
        inds,
        origin + Vec3::new(0.0, slab_y, 0.0),
        Vec3::new(1.0, 0.5, 1.0),
        origin,
        color,
        ao,
        uv_rect,
    );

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
        add_box_tiled(
            verts,
            inds,
            origin + riser.0,
            riser.1 - riser.0,
            origin,
            color,
            ao,
            uv_rect,
        );
    }
}

#[allow(clippy::too_many_arguments)]
pub fn plate(
    verts: &mut Vec<Vertex>,
    inds: &mut Vec<u32>,
    origin: Vec3,
    axis: PlateAxis,
    thickness: f32,
    color: Vec3,
    ao: f32,
    uv_rect: Vec4,
) {
    let size = match axis {
        PlateAxis::Horizontal => Vec3::new(1.0, thickness, 1.0),
        PlateAxis::VerticalX => Vec3::new(thickness, 1.0, 1.0),
        PlateAxis::VerticalZ => Vec3::new(1.0, 1.0, thickness),
    };

    add_box_tiled(verts, inds, origin, size, origin, color, ao, uv_rect);
}

fn is_wire_like(id: BlockId) -> bool {
    id == BlockId::Wire
}

pub fn get_wire_connections(
    get_world_block: GetWorldBlock,
    wx: i32,
    wy: i32,
    wz: i32,
) -> [bool; 6] {
    [
        is_wire_like(get_world_block(wx + 1, wy, wz)),
        is_wire_like(get_world_block(wx - 1, wy, wz)),
        is_wire_like(get_world_block(wx, wy + 1, wz)),
        is_wire_like(get_world_block(wx, wy - 1, wz)),
        is_wire_like(get_world_block(wx, wy, wz + 1)),
        is_wire_like(get_world_block(wx, wy, wz - 1)),
    ]
}

pub fn get_branch_connections(
    get_world_block: GetWorldBlock,
    wx: i32,
    wy: i32,
    wz: i32,
) -> [bool; 6] {
    let self_id = get_world_block(wx, wy, wz);
    let strategy = block_connection::for_block(self_id);
    strategy.get_connections(get_world_block, wx, wy, wz)
}

/// C#: статический класс `MeshBuilder` — обёртка над свободными функциями.
pub struct MeshBuilder;

impl MeshBuilder {
    pub fn get_branch_connections(
        get_world_block: GetWorldBlock,
        wx: i32,
        wy: i32,
        wz: i32,
    ) -> [bool; 6] {
        get_branch_connections(get_world_block, wx, wy, wz)
    }
}

#[allow(clippy::too_many_arguments)]
pub fn branch(
    verts: &mut Vec<Vertex>,
    inds: &mut Vec<u32>,
    origin: Vec3,
    conn: &[bool; 6],
    size: f32,
    color: Vec3,
    ao: f32,
    uv_rect: Vec4,
    offset_x: f32,
    offset_z: f32,
) {
    let hw = size * 0.5;
    let cx = 0.5 - hw + offset_x;
    let cz = 0.5 - hw + offset_z;

    add_box_tiled(verts, inds, origin + Vec3::new(cx, 0.0, cz), Vec3::new(size, size, size), origin, color, ao, uv_rect);

    if conn[0] {
        add_box_tiled(verts, inds, origin + Vec3::new(cx + size, 0.0, cz), Vec3::new(1.0 - cx - size, size, size), origin, color, ao, uv_rect);
    }
    if conn[1] {
        add_box_tiled(verts, inds, origin + Vec3::new(0.0, 0.0, cz), Vec3::new(cx, size, size), origin, color, ao, uv_rect);
    }
    if conn[2] {
        add_box_tiled(verts, inds, origin + Vec3::new(cx, size, cz), Vec3::new(size, 1.0 - size, size), origin, color, ao, uv_rect);
    }
    if conn[3] {
        add_box_tiled(verts, inds, origin + Vec3::new(cx, 0.0, cz), Vec3::new(size, 0.5 - hw, size), origin, color, ao, uv_rect);
    }
    if conn[4] {
        add_box_tiled(verts, inds, origin + Vec3::new(cx, 0.0, cz + size), Vec3::new(size, size, 1.0 - cz - size), origin, color, ao, uv_rect);
    }
    if conn[5] {
        add_box_tiled(verts, inds, origin + Vec3::new(cx, 0.0, 0.0), Vec3::new(size, size, cz), origin, color, ao, uv_rect);
    }
}

#[allow(clippy::too_many_arguments)]
pub fn root(
    verts: &mut Vec<Vertex>,
    inds: &mut Vec<u32>,
    origin: Vec3,
    conn: &[bool; 6],
    size: f32,
    color: Vec3,
    ao: f32,
    uv_rect: Vec4,
    extra_offset_x: f32,
    extra_offset_z: f32,
    get_world_block: Option<GetWorldBlock>,
    wx: i32,
    wy: i32,
    wz: i32,
) {
    let mut offset_x = 0.5 - size * 0.5;
    let mut offset_z = 0.5 - size * 0.5;

    if conn[0] {
        offset_x = 0.0;
    } else if conn[1] {
        offset_x = 1.0 - size;
    }
    if conn[4] {
        offset_z = 0.0;
    } else if conn[5] {
        offset_z = 1.0 - size;
    }

    if conn[3] {
        if let Some(get_world_block) = get_world_block {
            let below = get_world_block(wx, wy - 1, wz);
            if classifier::is_root(below) {
                let below_size = crate::world::block::get_size(below);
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
    }

    let mut cx = offset_x + extra_offset_x;
    let mut cz = offset_z + extra_offset_z;
    cx = cx.clamp(0.0, 1.0 - size);
    cz = cz.clamp(0.0, 1.0 - size);

    add_box_tiled(verts, inds, origin + Vec3::new(cx, 0.0, cz), Vec3::new(size, size, size), origin, color, ao, uv_rect);

    if conn[0] {
        add_box_tiled(verts, inds, origin + Vec3::new(cx + size, 0.0, cz), Vec3::new(1.0 - cx - size, size, size), origin, color, ao, uv_rect);
    }
    if conn[1] {
        add_box_tiled(verts, inds, origin + Vec3::new(0.0, 0.0, cz), Vec3::new(cx, size, size), origin, color, ao, uv_rect);
    }
    if conn[2] {
        add_box_tiled(verts, inds, origin + Vec3::new(cx, size, cz), Vec3::new(size, 1.0 - size, size), origin, color, ao, uv_rect);
    }
    if conn[3] {
        add_box_tiled(verts, inds, origin + Vec3::new(cx, 0.0, cz), Vec3::new(size, 0.0, size), origin, color, ao, uv_rect);
    }
    if conn[4] {
        add_box_tiled(verts, inds, origin + Vec3::new(cx, 0.0, cz + size), Vec3::new(size, size, 1.0 - cz - size), origin, color, ao, uv_rect);
    }
    if conn[5] {
        add_box_tiled(verts, inds, origin + Vec3::new(cx, 0.0, 0.0), Vec3::new(size, size, cz), origin, color, ao, uv_rect);
    }
}

#[allow(clippy::too_many_arguments)]
pub fn trunk_branch(
    verts: &mut Vec<Vertex>,
    inds: &mut Vec<u32>,
    origin: Vec3,
    conn: &[bool; 6],
    size: f32,
    color: Vec3,
    ao: f32,
    uv_rect: Vec4,
    offset_x: f32,
    offset_z: f32,
) {
    let hw = size * 0.5;
    let cx = 0.5 - hw + offset_x;
    let cz = 0.5 - hw + offset_z;

    add_box_tiled(verts, inds, origin + Vec3::new(cx, 0.0, cz), Vec3::new(size, 1.0, size), origin, color, ao, uv_rect);

    if conn[0] {
        add_box_tiled(verts, inds, origin + Vec3::new(cx + size, 0.0, cz), Vec3::new(1.0 - cx - size, size, size), origin, color, ao, uv_rect);
    }
    if conn[1] {
        add_box_tiled(verts, inds, origin + Vec3::new(0.0, 0.0, cz), Vec3::new(cx, size, size), origin, color, ao, uv_rect);
    }
    if conn[2] {
        add_box_tiled(verts, inds, origin + Vec3::new(cx, 0.5 + hw, cz), Vec3::new(size, 0.5 - hw, size), origin, color, ao, uv_rect);
    }
    if conn[3] {
        add_box_tiled(verts, inds, origin + Vec3::new(cx, 0.0, cz), Vec3::new(size, 0.5 - hw, size), origin, color, ao, uv_rect);
    }
    if conn[4] {
        add_box_tiled(verts, inds, origin + Vec3::new(cx, 0.0, cz + size), Vec3::new(size, size, 1.0 - cz - size), origin, color, ao, uv_rect);
    }
    if conn[5] {
        add_box_tiled(verts, inds, origin + Vec3::new(cx, 0.0, 0.0), Vec3::new(size, size, cz), origin, color, ao, uv_rect);
    }
}

#[allow(clippy::too_many_arguments)]
pub fn wire(
    verts: &mut Vec<Vertex>,
    inds: &mut Vec<u32>,
    origin: Vec3,
    conn: &[bool; 6],
    color: Vec3,
    ao: f32,
    uv_rect: Vec4,
) {
    let w = 0.25f32;
    let h = 0.125f32;
    let hw = w * 0.5;

    add_box_tiled(verts, inds, origin + Vec3::new(0.5 - hw, 0.0, 0.5 - hw), Vec3::new(w, h, w), origin, color, ao, uv_rect);

    if conn[0] {
        add_box_tiled(verts, inds, origin + Vec3::new(0.5 + hw, 0.0, 0.5 - hw), Vec3::new(0.5 - hw, h, w), origin, color, ao, uv_rect);
    }
    if conn[1] {
        add_box_tiled(verts, inds, origin + Vec3::new(0.0, 0.0, 0.5 - hw), Vec3::new(0.5 - hw, h, w), origin, color, ao, uv_rect);
    }
    if conn[2] {
        add_box_tiled(verts, inds, origin + Vec3::new(0.5 - hw, 0.5 + hw, 0.5 - hw), Vec3::new(w, 0.5 - hw, w), origin, color, ao, uv_rect);
    }
    if conn[3] {
        add_box_tiled(verts, inds, origin + Vec3::new(0.5 - hw, 0.0, 0.5 - hw), Vec3::new(w, 0.5 - hw, w), origin, color, ao, uv_rect);
    }
    if conn[4] {
        add_box_tiled(verts, inds, origin + Vec3::new(0.5 - hw, 0.0, 0.5 + hw), Vec3::new(w, h, 0.5 - hw), origin, color, ao, uv_rect);
    }
    if conn[5] {
        add_box_tiled(verts, inds, origin + Vec3::new(0.5 - hw, 0.0, 0.0), Vec3::new(w, h, 0.5 - hw), origin, color, ao, uv_rect);
    }
}

#[allow(clippy::too_many_arguments)]
fn add_box(
    verts: &mut Vec<Vertex>,
    inds: &mut Vec<u32>,
    origin: Vec3,
    size: Vec3,
    color: Vec3,
    ao: f32,
    uv_rect: Vec4,
) {
    let u_min = uv_rect.x;
    let v_min = uv_rect.y;
    let u_max = uv_rect.z;
    let v_max = uv_rect.w;
    let mut base_idx = verts.len() as u32;

    for f in 0..6 {
        let n = NORMALS[f];
        let fv = FACE_VERTS[f];

        for v in 0..4 {
            let pos = origin + fv[v] * size;
            let u = u_min + QUAD_UVS[v].0 * (u_max - u_min);
            let v_ = v_min + QUAD_UVS[v].1 * (v_max - v_min);
            verts.push(Vertex::new(pos, n, color, ao, Vec2::new(u, v_)));
        }

        inds.push(base_idx);
        inds.push(base_idx + 1);
        inds.push(base_idx + 3);
        inds.push(base_idx + 1);
        inds.push(base_idx + 2);
        inds.push(base_idx + 3);
        base_idx += 4;
    }
}

#[allow(clippy::too_many_arguments)]
fn add_box_tiled(
    verts: &mut Vec<Vertex>,
    inds: &mut Vec<u32>,
    seg_origin: Vec3,
    seg_size: Vec3,
    block_origin: Vec3,
    color: Vec3,
    ao: f32,
    uv_rect: Vec4,
) {
    let u_min = uv_rect.x;
    let v_min = uv_rect.y;
    let u_max = uv_rect.z;
    let v_max = uv_rect.w;
    let mut base_idx = verts.len() as u32;

    for f in 0..6 {
        let n = NORMALS[f];
        let fv = FACE_VERTS[f];

        for v in 0..4 {
            let pos = seg_origin + fv[v] * seg_size;
            let rel = pos - block_origin;

            let u;
            let v_;
            if f == 2 || f == 3 {
                u = u_min + rel.x * (u_max - u_min);
                v_ = v_min + rel.z * (v_max - v_min);
            } else if f == 0 || f == 1 {
                u = u_min + rel.z * (u_max - u_min);
                v_ = v_min + rel.y * (v_max - v_min);
            } else {
                u = u_min + rel.x * (u_max - u_min);
                v_ = v_min + rel.y * (v_max - v_min);
            }

            verts.push(Vertex::new(pos, n, color, ao, Vec2::new(u, v_)));
        }

        inds.push(base_idx);
        inds.push(base_idx + 1);
        inds.push(base_idx + 3);
        inds.push(base_idx + 1);
        inds.push(base_idx + 2);
        inds.push(base_idx + 3);
        base_idx += 4;
    }
}

#[allow(clippy::too_many_arguments)]
pub fn add_box_culled(
    verts: &mut Vec<Vertex>,
    inds: &mut Vec<u32>,
    seg_origin: Vec3,
    seg_size: Vec3,
    block_origin: Vec3,
    color: Vec3,
    ao: f32,
    uv_rects: &[Vec4; 6],
    faces: Faces,
) {
    let mut base_idx = verts.len() as u32;

    for f in 0..6 {
        if !faces.has(Faces(1 << f)) {
            continue;
        }

        let uv_rect = uv_rects[f as usize];
        let u_min = uv_rect.x;
        let v_min = uv_rect.y;
        let u_max = uv_rect.z;
        let v_max = uv_rect.w;

        let n = NORMALS[f];
        let fv = FACE_VERTS[f];

        for v in 0..4 {
            let pos = seg_origin + fv[v] * seg_size;
            let rel = pos - block_origin;

            let u;
            let v_;
            if f == 2 || f == 3 {
                u = u_min + rel.x * (u_max - u_min);
                v_ = v_min + (1.0 - rel.z) * (v_max - v_min);
            } else if f == 0 || f == 1 {
                u = u_min + rel.z * (u_max - u_min);
                v_ = v_min + (1.0 - rel.y) * (v_max - v_min);
            } else {
                u = u_min + rel.x * (u_max - u_min);
                v_ = v_min + (1.0 - rel.y) * (v_max - v_min);
            }

            verts.push(Vertex::new(pos, n, color, ao, Vec2::new(u, v_)));
        }

        inds.push(base_idx);
        inds.push(base_idx + 1);
        inds.push(base_idx + 3);
        inds.push(base_idx + 1);
        inds.push(base_idx + 2);
        inds.push(base_idx + 3);
        base_idx += 4;
    }
}

#[allow(clippy::too_many_arguments)]
pub fn add_box_culled_ao(
    verts: &mut Vec<Vertex>,
    inds: &mut Vec<u32>,
    seg_origin: Vec3,
    seg_size: Vec3,
    block_origin: Vec3,
    color: Vec3,
    uv_rects: &[Vec4; 6],
    faces: Faces,
    get_world_block: GetWorldBlock,
    cell_x: i32,
    cell_y: i32,
    cell_z: i32,
) {
    let mut base_idx = verts.len() as u32;

    for f in 0..6 {
        if !faces.has(Faces(1 << f)) {
            continue;
        }

        let uv_rect = uv_rects[f as usize];
        let u_min = uv_rect.x;
        let v_min = uv_rect.y;
        let u_max = uv_rect.z;
        let v_max = uv_rect.w;

        let n = NORMALS[f];
        let fv = FACE_VERTS[f];

        for v in 0..4 {
            let pos = seg_origin + fv[v] * seg_size;
            let rel = pos - block_origin;

            let u;
            let v_;
            if f == 2 || f == 3 {
                u = u_min + rel.x * (u_max - u_min);
                v_ = v_min + (1.0 - rel.z) * (v_max - v_min);
            } else if f == 0 || f == 1 {
                u = u_min + rel.z * (u_max - u_min);
                v_ = v_min + (1.0 - rel.y) * (v_max - v_min);
            } else {
                u = u_min + rel.x * (u_max - u_min);
                v_ = v_min + (1.0 - rel.y) * (v_max - v_min);
            }

            let ao = chunk_mesher::compute_vertex_ao(get_world_block, cell_x, cell_y, cell_z, f as i32, v as i32);
            verts.push(Vertex::new(pos, n, color, ao, Vec2::new(u, v_)));
        }

        inds.push(base_idx);
        inds.push(base_idx + 1);
        inds.push(base_idx + 3);
        inds.push(base_idx + 1);
        inds.push(base_idx + 2);
        inds.push(base_idx + 3);
        base_idx += 4;
    }
}

pub fn add_geometry(
    verts: &mut Vec<Vertex>,
    inds: &mut Vec<u32>,
    new_verts: &[Vertex],
    new_inds: &[u32],
) {
    let offset = verts.len() as u32;
    verts.extend_from_slice(new_verts);
    for idx in new_inds {
        inds.push(*idx + offset);
    }
}
