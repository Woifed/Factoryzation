use glam::Vec3;

use crate::math::types::AABB;
use crate::world::block;
use crate::world::classifier;
use crate::world::chunk_mesher;
use crate::world::mesh_builder;
use super::GetWorldBlock;

pub trait BlockHitbox: Sync + Send {
    fn get_local_aabbs(&self, variant: u16) -> Vec<AABB>;

    fn get_wireframe_vertices(&self, variant: u16) -> Vec<Vec3>;

    fn get_local_aabbs_world(
        &self,
        _: GetWorldBlock,
        _: i32,
        _: i32,
        _: i32,
        variant: u16,
    ) -> Vec<AABB> {
        self.get_local_aabbs(variant)
    }

    fn get_wireframe_vertices_world(
        &self,
        _: GetWorldBlock,
        _: i32,
        _: i32,
        _: i32,
        variant: u16,
    ) -> Vec<Vec3> {
        self.get_wireframe_vertices(variant)
    }
}

pub fn build_wireframe_from_aabbs(aabbs: &[AABB]) -> Vec<Vec3> {
    let mut vertices = Vec::with_capacity(aabbs.len() * 24);
    for aabb in aabbs {
        let x0 = aabb.min.x;
        let y0 = aabb.min.y;
        let z0 = aabb.min.z;
        let x1 = aabb.max.x;
        let y1 = aabb.max.y;
        let z1 = aabb.max.z;

        vertices.push(Vec3::new(x0, y0, z0));
        vertices.push(Vec3::new(x1, y0, z0));
        vertices.push(Vec3::new(x1, y0, z0));
        vertices.push(Vec3::new(x1, y0, z1));
        vertices.push(Vec3::new(x1, y0, z1));
        vertices.push(Vec3::new(x0, y0, z1));
        vertices.push(Vec3::new(x0, y0, z1));
        vertices.push(Vec3::new(x0, y0, z0));

        vertices.push(Vec3::new(x0, y1, z0));
        vertices.push(Vec3::new(x1, y1, z0));
        vertices.push(Vec3::new(x1, y1, z0));
        vertices.push(Vec3::new(x1, y1, z1));
        vertices.push(Vec3::new(x1, y1, z1));
        vertices.push(Vec3::new(x0, y1, z1));
        vertices.push(Vec3::new(x0, y1, z1));
        vertices.push(Vec3::new(x0, y1, z0));

        vertices.push(Vec3::new(x0, y0, z0));
        vertices.push(Vec3::new(x0, y1, z0));
        vertices.push(Vec3::new(x1, y0, z0));
        vertices.push(Vec3::new(x1, y1, z0));
        vertices.push(Vec3::new(x1, y0, z1));
        vertices.push(Vec3::new(x1, y1, z1));
        vertices.push(Vec3::new(x0, y0, z1));
        vertices.push(Vec3::new(x0, y1, z1));
    }
    vertices
}

pub struct FullBlockHitbox;

static FULL_HITBOX: FullBlockHitbox = FullBlockHitbox;

const FULL_AABB: AABB = AABB::new(Vec3::ZERO, Vec3::ONE);

const FULL_WIREFRAME: [Vec3; 24] = [
    Vec3::new(0.0, 0.0, 0.0),
    Vec3::new(1.0, 0.0, 0.0),
    Vec3::new(1.0, 0.0, 0.0),
    Vec3::new(1.0, 1.0, 0.0),
    Vec3::new(1.0, 1.0, 0.0),
    Vec3::new(0.0, 1.0, 0.0),
    Vec3::new(0.0, 1.0, 0.0),
    Vec3::new(0.0, 0.0, 0.0),
    Vec3::new(0.0, 0.0, 1.0),
    Vec3::new(1.0, 0.0, 1.0),
    Vec3::new(1.0, 0.0, 1.0),
    Vec3::new(1.0, 1.0, 1.0),
    Vec3::new(1.0, 1.0, 1.0),
    Vec3::new(0.0, 1.0, 1.0),
    Vec3::new(0.0, 1.0, 1.0),
    Vec3::new(0.0, 0.0, 1.0),
    Vec3::new(0.0, 0.0, 0.0),
    Vec3::new(0.0, 0.0, 1.0),
    Vec3::new(1.0, 0.0, 0.0),
    Vec3::new(1.0, 0.0, 1.0),
    Vec3::new(1.0, 1.0, 0.0),
    Vec3::new(1.0, 1.0, 1.0),
    Vec3::new(0.0, 1.0, 0.0),
    Vec3::new(0.0, 1.0, 1.0),
];

impl FullBlockHitbox {
    pub fn instance() -> &'static Self {
        &FULL_HITBOX
    }
}

impl BlockHitbox for FullBlockHitbox {
    fn get_local_aabbs(&self, _: u16) -> Vec<AABB> {
        vec![FULL_AABB]
    }

    fn get_wireframe_vertices(&self, _: u16) -> Vec<Vec3> {
        FULL_WIREFRAME.to_vec()
    }
}
pub struct SlabHitbox {
    aabb: AABB,
}

static SLAB_BOTTOM: SlabHitbox = SlabHitbox {
    aabb: AABB::new(Vec3::ZERO, Vec3::new(1.0, 0.5, 1.0)),
};

static SLAB_TOP: SlabHitbox = SlabHitbox {
    aabb: AABB::new(Vec3::new(0.0, 0.5, 0.0), Vec3::ONE),
};

const SLAB_WIREFRAME_BOTTOM: [Vec3; 24] = [
    Vec3::new(0.0, 0.0, 0.0),
    Vec3::new(1.0, 0.0, 0.0),
    Vec3::new(1.0, 0.0, 0.0),
    Vec3::new(1.0, 0.5, 0.0),
    Vec3::new(1.0, 0.5, 0.0),
    Vec3::new(0.0, 0.5, 0.0),
    Vec3::new(0.0, 0.5, 0.0),
    Vec3::new(0.0, 0.0, 0.0),
    Vec3::new(0.0, 0.0, 1.0),
    Vec3::new(1.0, 0.0, 1.0),
    Vec3::new(1.0, 0.0, 1.0),
    Vec3::new(1.0, 0.5, 1.0),
    Vec3::new(1.0, 0.5, 1.0),
    Vec3::new(0.0, 0.5, 1.0),
    Vec3::new(0.0, 0.5, 1.0),
    Vec3::new(0.0, 0.0, 1.0),
    Vec3::new(0.0, 0.0, 0.0),
    Vec3::new(0.0, 0.0, 1.0),
    Vec3::new(1.0, 0.0, 0.0),
    Vec3::new(1.0, 0.0, 1.0),
    Vec3::new(1.0, 0.5, 0.0),
    Vec3::new(1.0, 0.5, 1.0),
    Vec3::new(0.0, 0.5, 0.0),
    Vec3::new(0.0, 0.5, 1.0),
];

const SLAB_WIREFRAME_TOP: [Vec3; 24] = [
    Vec3::new(0.0, 0.5, 0.0),
    Vec3::new(1.0, 0.5, 0.0),
    Vec3::new(1.0, 0.5, 0.0),
    Vec3::new(1.0, 1.0, 0.0),
    Vec3::new(1.0, 1.0, 0.0),
    Vec3::new(0.0, 1.0, 0.0),
    Vec3::new(0.0, 1.0, 0.0),
    Vec3::new(0.0, 0.5, 0.0),
    Vec3::new(0.0, 0.5, 1.0),
    Vec3::new(1.0, 0.5, 1.0),
    Vec3::new(1.0, 0.5, 1.0),
    Vec3::new(1.0, 1.0, 1.0),
    Vec3::new(1.0, 1.0, 1.0),
    Vec3::new(0.0, 1.0, 1.0),
    Vec3::new(0.0, 1.0, 1.0),
    Vec3::new(0.0, 0.5, 1.0),
    Vec3::new(0.0, 0.5, 0.0),
    Vec3::new(0.0, 0.5, 1.0),
    Vec3::new(1.0, 0.5, 0.0),
    Vec3::new(1.0, 0.5, 1.0),
    Vec3::new(1.0, 1.0, 0.0),
    Vec3::new(1.0, 1.0, 1.0),
    Vec3::new(0.0, 1.0, 0.0),
    Vec3::new(0.0, 1.0, 1.0),
];

impl SlabHitbox {
    pub fn bottom() -> &'static Self {
        &SLAB_BOTTOM
    }

    pub fn top() -> &'static Self {
        &SLAB_TOP
    }
}

impl BlockHitbox for SlabHitbox {
    fn get_local_aabbs(&self, _: u16) -> Vec<AABB> {
        vec![self.aabb]
    }

    fn get_wireframe_vertices(&self, _: u16) -> Vec<Vec3> {
        if self.aabb.min.y < 0.25 {
            SLAB_WIREFRAME_BOTTOM.to_vec()
        } else {
            SLAB_WIREFRAME_TOP.to_vec()
        }
    }
}

pub struct StairHitbox;

static STAIR_HITBOX: StairHitbox = StairHitbox;

fn stair_risers(variant: u16) -> Vec<(Vec3, Vec3)> {
    let riser_y = if variant & 0x10 != 0 { 0.0 } else { 0.5 };

    match variant & 0x0F {
        0 => vec![(Vec3::new(0.0, riser_y, 0.5), Vec3::new(1.0, riser_y + 0.5, 1.0))],
        1 => vec![(Vec3::new(0.0, riser_y, 0.0), Vec3::new(1.0, riser_y + 0.5, 0.5))],
        2 => vec![(Vec3::new(0.0, riser_y, 0.0), Vec3::new(0.5, riser_y + 0.5, 1.0))],
        3 => vec![(Vec3::new(0.5, riser_y, 0.0), Vec3::new(1.0, riser_y + 0.5, 1.0))],
        4 => vec![(Vec3::new(0.5, riser_y, 0.0), Vec3::new(1.0, riser_y + 0.5, 0.5))],
        5 => vec![(Vec3::new(0.0, riser_y, 0.0), Vec3::new(0.5, riser_y + 0.5, 0.5))],
        6 => vec![(Vec3::new(0.5, riser_y, 0.5), Vec3::new(1.0, riser_y + 0.5, 1.0))],
        7 => vec![(Vec3::new(0.0, riser_y, 0.5), Vec3::new(0.5, riser_y + 0.5, 1.0))],
        8 => vec![
            (Vec3::new(0.0, riser_y, 0.5), Vec3::new(1.0, riser_y + 0.5, 1.0)),
            (Vec3::new(0.0, riser_y, 0.0), Vec3::new(0.5, riser_y + 0.5, 1.0)),
        ],
        9 => vec![
            (Vec3::new(0.0, riser_y, 0.5), Vec3::new(1.0, riser_y + 0.5, 1.0)),
            (Vec3::new(0.5, riser_y, 0.0), Vec3::new(1.0, riser_y + 0.5, 1.0)),
        ],
        10 => vec![
            (Vec3::new(0.0, riser_y, 0.0), Vec3::new(1.0, riser_y + 0.5, 0.5)),
            (Vec3::new(0.0, riser_y, 0.0), Vec3::new(0.5, riser_y + 0.5, 1.0)),
        ],
        11 => vec![
            (Vec3::new(0.0, riser_y, 0.0), Vec3::new(1.0, riser_y + 0.5, 0.5)),
            (Vec3::new(0.5, riser_y, 0.0), Vec3::new(1.0, riser_y + 0.5, 1.0)),
        ],
        _ => vec![(Vec3::new(0.0, riser_y, 0.5), Vec3::new(1.0, riser_y + 0.5, 1.0))],
    }
}

impl StairHitbox {
    pub fn instance() -> &'static Self {
        &STAIR_HITBOX
    }
}

impl BlockHitbox for StairHitbox {
    fn get_local_aabbs(&self, variant: u16) -> Vec<AABB> {
        let upside_down = variant & 0x10 != 0;
        let slab_y = if upside_down { 0.5 } else { 0.0 };
        let slab = AABB::new(Vec3::new(0.0, slab_y, 0.0), Vec3::new(1.0, slab_y + 0.5, 1.0));
        let mut boxes = vec![slab];
        for (min, max) in stair_risers(variant) {
            boxes.push(AABB::new(min, max));
        }
        boxes
    }

    fn get_wireframe_vertices(&self, variant: u16) -> Vec<Vec3> {
        let upside_down = variant & 0x10 != 0;
        let slab_y = if upside_down { 0.5 } else { 0.0 };
        let risers = stair_risers(variant);

        let mut verts = vec![
            Vec3::new(0.0, slab_y, 0.0),
            Vec3::new(1.0, slab_y, 0.0),
            Vec3::new(1.0, slab_y, 0.0),
            Vec3::new(1.0, slab_y + 0.5, 0.0),
            Vec3::new(1.0, slab_y + 0.5, 0.0),
            Vec3::new(0.0, slab_y + 0.5, 0.0),
            Vec3::new(0.0, slab_y + 0.5, 0.0),
            Vec3::new(0.0, slab_y, 0.0),
            Vec3::new(0.0, slab_y, 1.0),
            Vec3::new(1.0, slab_y, 1.0),
            Vec3::new(1.0, slab_y, 1.0),
            Vec3::new(1.0, slab_y + 0.5, 1.0),
            Vec3::new(1.0, slab_y + 0.5, 1.0),
            Vec3::new(0.0, slab_y + 0.5, 1.0),
            Vec3::new(0.0, slab_y + 0.5, 1.0),
            Vec3::new(0.0, slab_y, 1.0),
            Vec3::new(0.0, slab_y, 0.0),
            Vec3::new(0.0, slab_y, 1.0),
            Vec3::new(1.0, slab_y, 0.0),
            Vec3::new(1.0, slab_y, 1.0),
            Vec3::new(1.0, slab_y + 0.5, 0.0),
            Vec3::new(1.0, slab_y + 0.5, 1.0),
            Vec3::new(0.0, slab_y + 0.5, 0.0),
            Vec3::new(0.0, slab_y + 0.5, 1.0),
        ];

        for (riser_min, riser_max) in risers {
            let riser_y = riser_min.y;
            let riser_max_y = riser_max.y;

            verts.push(Vec3::new(riser_min.x, riser_y, riser_min.z));
            verts.push(Vec3::new(riser_max.x, riser_y, riser_min.z));
            verts.push(Vec3::new(riser_max.x, riser_y, riser_min.z));
            verts.push(Vec3::new(riser_max.x, riser_max_y, riser_min.z));
            verts.push(Vec3::new(riser_max.x, riser_max_y, riser_min.z));
            verts.push(Vec3::new(riser_min.x, riser_max_y, riser_min.z));
            verts.push(Vec3::new(riser_min.x, riser_max_y, riser_min.z));
            verts.push(Vec3::new(riser_min.x, riser_y, riser_min.z));

            verts.push(Vec3::new(riser_min.x, riser_y, riser_min.z));
            verts.push(Vec3::new(riser_min.x, riser_y, riser_max.z));
            verts.push(Vec3::new(riser_max.x, riser_y, riser_min.z));
            verts.push(Vec3::new(riser_max.x, riser_y, riser_max.z));
            verts.push(Vec3::new(riser_max.x, riser_max_y, riser_min.z));
            verts.push(Vec3::new(riser_max.x, riser_max_y, riser_max.z));
            verts.push(Vec3::new(riser_min.x, riser_max_y, riser_min.z));
            verts.push(Vec3::new(riser_min.x, riser_max_y, riser_max.z));

            verts.push(Vec3::new(riser_min.x, riser_y, riser_max.z));
            verts.push(Vec3::new(riser_min.x, riser_max_y, riser_max.z));
            verts.push(Vec3::new(riser_max.x, riser_y, riser_max.z));
            verts.push(Vec3::new(riser_max.x, riser_max_y, riser_max.z));
        }

        verts
    }
}

pub struct HorizontalPlateHitbox;

static HORIZONTAL_PLATE_HITBOX: HorizontalPlateHitbox = HorizontalPlateHitbox;

const PLATE_BOTTOM_AABB: AABB = AABB::new(Vec3::ZERO, Vec3::new(1.0, 0.5, 1.0));
const PLATE_TOP_AABB: AABB = AABB::new(Vec3::new(0.0, 0.5, 0.0), Vec3::ONE);

fn build_plate_wireframe(y_min: f32, y_max: f32) -> [Vec3; 24] {
    [
        Vec3::new(0.0, y_min, 0.0),
        Vec3::new(1.0, y_min, 0.0),
        Vec3::new(1.0, y_min, 0.0),
        Vec3::new(1.0, y_max, 0.0),
        Vec3::new(1.0, y_max, 0.0),
        Vec3::new(0.0, y_max, 0.0),
        Vec3::new(0.0, y_max, 0.0),
        Vec3::new(0.0, y_min, 0.0),
        Vec3::new(0.0, y_min, 1.0),
        Vec3::new(1.0, y_min, 1.0),
        Vec3::new(1.0, y_min, 1.0),
        Vec3::new(1.0, y_max, 1.0),
        Vec3::new(1.0, y_max, 1.0),
        Vec3::new(0.0, y_max, 1.0),
        Vec3::new(0.0, y_max, 1.0),
        Vec3::new(0.0, y_min, 1.0),
        Vec3::new(0.0, y_min, 0.0),
        Vec3::new(0.0, y_min, 1.0),
        Vec3::new(1.0, y_min, 0.0),
        Vec3::new(1.0, y_min, 1.0),
        Vec3::new(1.0, y_max, 0.0),
        Vec3::new(1.0, y_max, 1.0),
        Vec3::new(0.0, y_max, 0.0),
        Vec3::new(0.0, y_max, 1.0),
    ]
}

impl HorizontalPlateHitbox {
    pub fn instance() -> &'static Self {
        &HORIZONTAL_PLATE_HITBOX
    }
}

impl BlockHitbox for HorizontalPlateHitbox {
    fn get_local_aabbs(&self, variant: u16) -> Vec<AABB> {
        if variant == 0 {
            vec![PLATE_BOTTOM_AABB]
        } else {
            vec![PLATE_TOP_AABB]
        }
    }

    fn get_wireframe_vertices(&self, variant: u16) -> Vec<Vec3> {
        if variant == 0 {
            build_plate_wireframe(0.0, 0.5).to_vec()
        } else {
            build_plate_wireframe(0.5, 1.0).to_vec()
        }
    }
}

pub struct VerticalPlateHitbox;

static VERTICAL_PLATE_HITBOX: VerticalPlateHitbox = VerticalPlateHitbox;

const LEFT_AABB: AABB = AABB::new(Vec3::ZERO, Vec3::new(0.5, 1.0, 1.0));
const RIGHT_AABB: AABB = AABB::new(Vec3::new(0.5, 0.0, 0.0), Vec3::ONE);
const FRONT_AABB: AABB = AABB::new(Vec3::ZERO, Vec3::new(1.0, 1.0, 0.5));
const BACK_AABB: AABB = AABB::new(Vec3::new(0.0, 0.0, 0.5), Vec3::ONE);

fn build_vertical_wireframe(x_min: f32, x_max: f32, z_min: f32, z_max: f32) -> [Vec3; 24] {
    [
        Vec3::new(x_min, 0.0, z_min),
        Vec3::new(x_max, 0.0, z_min),
        Vec3::new(x_max, 0.0, z_min),
        Vec3::new(x_max, 1.0, z_min),
        Vec3::new(x_max, 1.0, z_min),
        Vec3::new(x_min, 1.0, z_min),
        Vec3::new(x_min, 1.0, z_min),
        Vec3::new(x_min, 0.0, z_min),
        Vec3::new(x_min, 0.0, z_max),
        Vec3::new(x_max, 0.0, z_max),
        Vec3::new(x_max, 0.0, z_max),
        Vec3::new(x_max, 1.0, z_max),
        Vec3::new(x_max, 1.0, z_max),
        Vec3::new(x_min, 1.0, z_max),
        Vec3::new(x_min, 1.0, z_max),
        Vec3::new(x_min, 0.0, z_max),
        Vec3::new(x_min, 0.0, z_min),
        Vec3::new(x_min, 0.0, z_max),
        Vec3::new(x_max, 0.0, z_min),
        Vec3::new(x_max, 0.0, z_max),
        Vec3::new(x_max, 1.0, z_min),
        Vec3::new(x_max, 1.0, z_max),
        Vec3::new(x_min, 1.0, z_min),
        Vec3::new(x_min, 1.0, z_max),
    ]
}

impl VerticalPlateHitbox {
    pub fn instance() -> &'static Self {
        &VERTICAL_PLATE_HITBOX
    }
}

impl BlockHitbox for VerticalPlateHitbox {
    fn get_local_aabbs(&self, variant: u16) -> Vec<AABB> {
        match variant {
            1 => vec![RIGHT_AABB],
            2 => vec![FRONT_AABB],
            3 => vec![BACK_AABB],
            _ => vec![LEFT_AABB],
        }
    }

    fn get_wireframe_vertices(&self, variant: u16) -> Vec<Vec3> {
        match variant {
            1 => build_vertical_wireframe(0.5, 1.0, 0.0, 1.0).to_vec(),
            2 => build_vertical_wireframe(0.0, 1.0, 0.0, 0.5).to_vec(),
            3 => build_vertical_wireframe(0.0, 1.0, 0.5, 1.0).to_vec(),
            _ => build_vertical_wireframe(0.0, 0.5, 0.0, 1.0).to_vec(),
        }
    }
}

pub struct WireHitbox;

static WIRE_HITBOX: WireHitbox = WireHitbox;

const WIRE_AABB: AABB = AABB::new(Vec3::new(0.375, 0.375, 0.375), Vec3::new(0.625, 0.625, 0.625));

const WIRE_WIREFRAME: [Vec3; 24] = [
    Vec3::new(0.375, 0.375, 0.375),
    Vec3::new(0.625, 0.375, 0.375),
    Vec3::new(0.625, 0.375, 0.375),
    Vec3::new(0.625, 0.625, 0.375),
    Vec3::new(0.625, 0.625, 0.375),
    Vec3::new(0.375, 0.625, 0.375),
    Vec3::new(0.375, 0.625, 0.375),
    Vec3::new(0.375, 0.375, 0.375),
    Vec3::new(0.375, 0.375, 0.625),
    Vec3::new(0.625, 0.375, 0.625),
    Vec3::new(0.625, 0.375, 0.625),
    Vec3::new(0.625, 0.625, 0.625),
    Vec3::new(0.625, 0.625, 0.625),
    Vec3::new(0.375, 0.625, 0.625),
    Vec3::new(0.375, 0.625, 0.625),
    Vec3::new(0.375, 0.375, 0.625),
    Vec3::new(0.375, 0.375, 0.375),
    Vec3::new(0.375, 0.375, 0.625),
    Vec3::new(0.625, 0.375, 0.375),
    Vec3::new(0.625, 0.375, 0.625),
    Vec3::new(0.625, 0.625, 0.375),
    Vec3::new(0.625, 0.625, 0.625),
    Vec3::new(0.375, 0.625, 0.375),
    Vec3::new(0.375, 0.625, 0.625),
];

impl WireHitbox {
    pub fn instance() -> &'static Self {
        &WIRE_HITBOX
    }
}

impl BlockHitbox for WireHitbox {
    fn get_local_aabbs(&self, _: u16) -> Vec<AABB> {
        vec![WIRE_AABB]
    }

    fn get_wireframe_vertices(&self, _: u16) -> Vec<Vec3> {
        WIRE_WIREFRAME.to_vec()
    }

    fn get_local_aabbs_world(
        &self,
        get_world_block: GetWorldBlock,
        wx: i32,
        wy: i32,
        wz: i32,
        _variant: u16,
    ) -> Vec<AABB> {
        let w = 0.25f32;
        let thickness = 0.25f32;
        let cy = 0.5f32;
        let hw = w * 0.5;
        let hb = thickness * 0.5;

        let conn = mesh_builder::get_wire_connections(get_world_block, wx, wy, wz);

        let cx = 0.5 - hw;
        let cz = 0.5 - hw;

        let mut boxes = Vec::new();

        boxes.push(AABB::new(
            Vec3::new(cx, cy - hb, cz),
            Vec3::new(cx + w, cy + hb, cz + w),
        ));

        if conn[0] {
            boxes.push(AABB::new(Vec3::new(cx + w, cy - hb, cz), Vec3::new(1.0, cy + hb, cz + w)));
        }
        if conn[1] {
            boxes.push(AABB::new(Vec3::new(0.0, cy - hb, cz), Vec3::new(cx, cy + hb, cz + w)));
        }
        if conn[2] {
            boxes.push(AABB::new(Vec3::new(cx, cy + hb, cz), Vec3::new(cx + w, 1.0, cz + w)));
        }
        if conn[3] {
            boxes.push(AABB::new(Vec3::new(cx, 0.0, cz), Vec3::new(cx + w, cy - hb, cz + w)));
        }
        if conn[4] {
            boxes.push(AABB::new(
                Vec3::new(cx, cy - hb, cz + w),
                Vec3::new(cx + w, cy + hb, 1.0),
            ));
        }
        if conn[5] {
            boxes.push(AABB::new(Vec3::new(cx, cy - hb, 0.0), Vec3::new(cx + w, cy + hb, cz)));
        }

        boxes
    }

    fn get_wireframe_vertices_world(
        &self,
        get_world_block: GetWorldBlock,
        wx: i32,
        wy: i32,
        wz: i32,
        variant: u16,
    ) -> Vec<Vec3> {
        let aabbs = self.get_local_aabbs_world(get_world_block, wx, wy, wz, variant);
        build_wireframe_from_aabbs(&aabbs)
    }
}

pub struct CenteredColumnHitbox {
    aabb: AABB,
    wireframe: [Vec3; 24],
}

fn build_column_wireframe(x0: f32, y0: f32, z0: f32, w: f32, h: f32) -> [Vec3; 24] {
    let x1 = x0 + w;
    let y1 = y0 + h;
    let z1 = z0 + w;
    [
        Vec3::new(x0, y0, z0),
        Vec3::new(x1, y0, z0),
        Vec3::new(x1, y0, z0),
        Vec3::new(x1, y1, z0),
        Vec3::new(x1, y1, z0),
        Vec3::new(x0, y1, z0),
        Vec3::new(x0, y1, z0),
        Vec3::new(x0, y0, z0),
        Vec3::new(x0, y0, z1),
        Vec3::new(x1, y0, z1),
        Vec3::new(x1, y0, z1),
        Vec3::new(x1, y1, z1),
        Vec3::new(x1, y1, z1),
        Vec3::new(x0, y1, z1),
        Vec3::new(x0, y1, z1),
        Vec3::new(x0, y0, z1),
        Vec3::new(x0, y0, z0),
        Vec3::new(x0, y0, z1),
        Vec3::new(x1, y0, z0),
        Vec3::new(x1, y0, z1),
        Vec3::new(x1, y1, z0),
        Vec3::new(x1, y1, z1),
        Vec3::new(x0, y1, z0),
        Vec3::new(x0, y1, z1),
    ]
}

impl CenteredColumnHitbox {
    pub fn new(size: f32, height: f32) -> &'static Self {
        let half = size * 0.5;
        let ox = 0.5 - half;
        let oz = 0.5 - half;
        let aabb = AABB::new(Vec3::new(ox, 0.0, oz), Vec3::new(ox + size, height, oz + size));
        let wireframe = build_column_wireframe(ox, 0.0, oz, size, height);
        Box::leak(Box::new(CenteredColumnHitbox { aabb, wireframe }))
    }
}

impl BlockHitbox for CenteredColumnHitbox {
    fn get_local_aabbs(&self, _: u16) -> Vec<AABB> {
        vec![self.aabb]
    }

    fn get_wireframe_vertices(&self, _: u16) -> Vec<Vec3> {
        self.wireframe.to_vec()
    }
}

const QUAD_WIREFRAME: [Vec3; 24] = [
    Vec3::new(0.25, 0.0, 0.25),
    Vec3::new(0.75, 0.0, 0.25),
    Vec3::new(0.75, 0.0, 0.25),
    Vec3::new(0.75, 0.5, 0.25),
    Vec3::new(0.75, 0.5, 0.25),
    Vec3::new(0.25, 0.5, 0.25),
    Vec3::new(0.25, 0.5, 0.25),
    Vec3::new(0.25, 0.0, 0.25),
    Vec3::new(0.25, 0.0, 0.75),
    Vec3::new(0.75, 0.0, 0.75),
    Vec3::new(0.75, 0.0, 0.75),
    Vec3::new(0.75, 0.5, 0.75),
    Vec3::new(0.75, 0.5, 0.75),
    Vec3::new(0.25, 0.5, 0.75),
    Vec3::new(0.25, 0.5, 0.75),
    Vec3::new(0.25, 0.0, 0.75),
    Vec3::new(0.25, 0.0, 0.25),
    Vec3::new(0.25, 0.0, 0.75),
    Vec3::new(0.75, 0.0, 0.25),
    Vec3::new(0.75, 0.0, 0.75),
    Vec3::new(0.75, 0.5, 0.25),
    Vec3::new(0.75, 0.5, 0.75),
    Vec3::new(0.25, 0.5, 0.25),
    Vec3::new(0.25, 0.5, 0.75),
];

pub struct BranchHitbox;

static BRANCH_HITBOX: BranchHitbox = BranchHitbox;

impl BranchHitbox {
    pub fn instance() -> &'static Self {
        &BRANCH_HITBOX
    }
}

impl BlockHitbox for BranchHitbox {
    fn get_local_aabbs(&self, _: u16) -> Vec<AABB> {
        Vec::new()
    }

    fn get_wireframe_vertices(&self, _: u16) -> Vec<Vec3> {
        QUAD_WIREFRAME.to_vec()
    }

    fn get_local_aabbs_world(
        &self,
        get_world_block: GetWorldBlock,
        wx: i32,
        wy: i32,
        wz: i32,
        _variant: u16,
    ) -> Vec<AABB> {
        let self_id = get_world_block(wx, wy, wz);
        let block_size = block::get_size(self_id);
        let conn = mesh_builder::get_branch_connections(get_world_block, wx, wy, wz);

        let hw = block_size * 0.5;
        let (extra_off_x, extra_off_z) = chunk_mesher::get_branch_offset(wx, wy, wz, block_size);
        let cx = 0.5 - hw + extra_off_x;
        let cz = 0.5 - hw + extra_off_z;

        let mut boxes = Vec::new();

        boxes.push(AABB::new(
            Vec3::new(cx, 0.0, cz),
            Vec3::new(cx + block_size, block_size, cz + block_size),
        ));

        if conn[0] {
            boxes.push(AABB::new(
                Vec3::new(cx + block_size, 0.0, cz),
                Vec3::new(1.0, block_size, cz + block_size),
            ));
        }
        if conn[1] {
            boxes.push(AABB::new(Vec3::new(0.0, 0.0, cz), Vec3::new(cx, block_size, cz + block_size)));
        }
        if conn[2] {
            boxes.push(AABB::new(
                Vec3::new(cx, block_size, cz),
                Vec3::new(cx + block_size, 1.0, cz + block_size),
            ));
        }
        if conn[3] {
            boxes.push(AABB::new(
                Vec3::new(cx, 0.0, cz),
                Vec3::new(cx + block_size, 0.0, cz + block_size),
            ));
        }
        if conn[4] {
            boxes.push(AABB::new(
                Vec3::new(cx, 0.0, cz + block_size),
                Vec3::new(cx + block_size, block_size, 1.0),
            ));
        }
        if conn[5] {
            boxes.push(AABB::new(
                Vec3::new(cx, 0.0, 0.0),
                Vec3::new(cx + block_size, block_size, cz),
            ));
        }

        boxes
    }

    fn get_wireframe_vertices_world(
        &self,
        get_world_block: GetWorldBlock,
        wx: i32,
        wy: i32,
        wz: i32,
        variant: u16,
    ) -> Vec<Vec3> {
        let aabbs = self.get_local_aabbs_world(get_world_block, wx, wy, wz, variant);
        build_wireframe_from_aabbs(&aabbs)
    }
}

pub struct RootHitbox;

static ROOT_HITBOX: RootHitbox = RootHitbox;

impl RootHitbox {
    pub fn instance() -> &'static Self {
        &ROOT_HITBOX
    }
}

impl BlockHitbox for RootHitbox {
    fn get_local_aabbs(&self, _: u16) -> Vec<AABB> {
        Vec::new()
    }

    fn get_wireframe_vertices(&self, _: u16) -> Vec<Vec3> {
        QUAD_WIREFRAME.to_vec()
    }

    fn get_local_aabbs_world(
        &self,
        get_world_block: GetWorldBlock,
        wx: i32,
        wy: i32,
        wz: i32,
        _variant: u16,
    ) -> Vec<AABB> {
        let self_id = get_world_block(wx, wy, wz);
        let block_size = block::get_size(self_id);
        let conn = mesh_builder::get_branch_connections(get_world_block, wx, wy, wz);

        let mut offset_x = 0.5 - block_size * 0.5;
        let mut offset_z = 0.5 - block_size * 0.5;

        if conn[0] {
            offset_x = 0.0;
        } else if conn[1] {
            offset_x = 1.0 - block_size;
        }
        if conn[4] {
            offset_z = 0.0;
        } else if conn[5] {
            offset_z = 1.0 - block_size;
        }

        if conn[3] {
            let below = get_world_block(wx, wy - 1, wz);
            if classifier::is_root(below) {
                let below_size = block::get_size(below);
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

        let (extra_off_x, extra_off_z) = chunk_mesher::get_branch_offset(wx, wy, wz, block_size);
        let cx = (offset_x + extra_off_x).clamp(0.0, 1.0 - block_size);
        let cz = (offset_z + extra_off_z).clamp(0.0, 1.0 - block_size);

        let mut boxes = Vec::new();

        boxes.push(AABB::new(
            Vec3::new(cx, 0.0, cz),
            Vec3::new(cx + block_size, block_size, cz + block_size),
        ));

        if conn[0] {
            boxes.push(AABB::new(
                Vec3::new(cx + block_size, 0.0, cz),
                Vec3::new(1.0, block_size, cz + block_size),
            ));
        }
        if conn[1] {
            boxes.push(AABB::new(Vec3::new(0.0, 0.0, cz), Vec3::new(cx, block_size, cz + block_size)));
        }
        if conn[2] {
            boxes.push(AABB::new(
                Vec3::new(cx, block_size, cz),
                Vec3::new(cx + block_size, 1.0, cz + block_size),
            ));
        }
        if conn[3] {
            boxes.push(AABB::new(
                Vec3::new(cx, 0.0, cz),
                Vec3::new(cx + block_size, 0.0, cz + block_size),
            ));
        }
        if conn[4] {
            boxes.push(AABB::new(
                Vec3::new(cx, 0.0, cz + block_size),
                Vec3::new(cx + block_size, block_size, 1.0),
            ));
        }
        if conn[5] {
            boxes.push(AABB::new(
                Vec3::new(cx, 0.0, 0.0),
                Vec3::new(cx + block_size, block_size, cz),
            ));
        }

        boxes
    }

    fn get_wireframe_vertices_world(
        &self,
        get_world_block: GetWorldBlock,
        wx: i32,
        wy: i32,
        wz: i32,
        variant: u16,
    ) -> Vec<Vec3> {
        let aabbs = self.get_local_aabbs_world(get_world_block, wx, wy, wz, variant);
        build_wireframe_from_aabbs(&aabbs)
    }
}

pub struct DoorHitbox;

static DOOR_HITBOX: DoorHitbox = DoorHitbox;

const DOOR_T: f32 = 0.25;
const DOOR_H: f32 = 0.0;

const CLOSED_X_AABB: AABB =
    AABB::new(Vec3::new(0.0, 0.0, DOOR_H), Vec3::new(1.0, 1.0, DOOR_H + DOOR_T));
const CLOSED_Z_AABB: AABB =
    AABB::new(Vec3::new(DOOR_H, 0.0, 0.0), Vec3::new(DOOR_H + DOOR_T, 1.0, 1.0));
const OPEN_X_AABB: AABB = CLOSED_Z_AABB;
const OPEN_Z_AABB: AABB = CLOSED_X_AABB;

fn build_door_wireframe(x_min: f32, x_max: f32, z_min: f32, z_max: f32) -> [Vec3; 24] {
    [
        Vec3::new(x_min, 0.0, z_min),
        Vec3::new(x_max, 0.0, z_min),
        Vec3::new(x_max, 0.0, z_min),
        Vec3::new(x_max, 1.0, z_min),
        Vec3::new(x_max, 1.0, z_min),
        Vec3::new(x_min, 1.0, z_min),
        Vec3::new(x_min, 1.0, z_min),
        Vec3::new(x_min, 0.0, z_min),
        Vec3::new(x_min, 0.0, z_max),
        Vec3::new(x_max, 0.0, z_max),
        Vec3::new(x_max, 0.0, z_max),
        Vec3::new(x_max, 1.0, z_max),
        Vec3::new(x_max, 1.0, z_max),
        Vec3::new(x_min, 1.0, z_max),
        Vec3::new(x_min, 1.0, z_max),
        Vec3::new(x_min, 0.0, z_max),
        Vec3::new(x_min, 0.0, z_min),
        Vec3::new(x_min, 0.0, z_max),
        Vec3::new(x_max, 0.0, z_min),
        Vec3::new(x_max, 0.0, z_max),
        Vec3::new(x_max, 1.0, z_min),
        Vec3::new(x_max, 1.0, z_max),
        Vec3::new(x_min, 1.0, z_min),
        Vec3::new(x_min, 1.0, z_max),
    ]
}

impl DoorHitbox {
    pub fn instance() -> &'static Self {
        &DOOR_HITBOX
    }
}

impl BlockHitbox for DoorHitbox {
    fn get_local_aabbs(&self, variant: u16) -> Vec<AABB> {
        let x_axis = variant & 1 == 0;
        let open = variant & 2 != 0;
        let effective_x_axis = x_axis != open;
        if effective_x_axis {
            vec![CLOSED_X_AABB]
        } else {
            vec![CLOSED_Z_AABB]
        }
    }

    fn get_wireframe_vertices(&self, variant: u16) -> Vec<Vec3> {
        let x_axis = variant & 1 == 0;
        let open = variant & 2 != 0;
        let effective_x_axis = x_axis != open;
        if effective_x_axis {
            build_door_wireframe(0.0, 1.0, DOOR_H, DOOR_H + DOOR_T).to_vec()
        } else {
            build_door_wireframe(DOOR_H, DOOR_H + DOOR_T, 0.0, 1.0).to_vec()
        }
    }
}

pub struct RockHitbox;

static ROCK_HITBOX: RockHitbox = RockHitbox;

impl RockHitbox {
    pub fn instance() -> &'static Self {
        &ROCK_HITBOX
    }
}

impl BlockHitbox for RockHitbox {
    fn get_local_aabbs(&self, _: u16) -> Vec<AABB> {
        Vec::new()
    }

    fn get_wireframe_vertices(&self, _: u16) -> Vec<Vec3> {
        QUAD_WIREFRAME.to_vec()
    }

    fn get_local_aabbs_world(
        &self,
        get_world_block: GetWorldBlock,
        wx: i32,
        wy: i32,
        wz: i32,
        _variant: u16,
    ) -> Vec<AABB> {
        let self_id = get_world_block(wx, wy, wz);
        let block_size = block::get_size(self_id);

        let (offset_x, offset_z, size_x, size_y, size_z) =
            chunk_mesher::get_rock_offset(wx, wy, wz, block_size);
        let cx = (0.5 - size_x * 0.5 + offset_x).clamp(0.0, 1.0 - size_x);
        let cz = (0.5 - size_z * 0.5 + offset_z).clamp(0.0, 1.0 - size_z);

        vec![AABB::new(
            Vec3::new(cx, 0.0, cz),
            Vec3::new(cx + size_x, size_y, cz + size_z),
        )]
    }

    fn get_wireframe_vertices_world(
        &self,
        get_world_block: GetWorldBlock,
        wx: i32,
        wy: i32,
        wz: i32,
        variant: u16,
    ) -> Vec<Vec3> {
        let aabbs = self.get_local_aabbs_world(get_world_block, wx, wy, wz, variant);
        build_wireframe_from_aabbs(&aabbs)
    }
}

pub struct LanternHitbox;

static LANTERN_HITBOX: LanternHitbox = LanternHitbox;

const LANTERN_AABB: AABB =
    AABB::new(Vec3::new(0.25, 0.0, 0.25), Vec3::new(0.75, 0.5, 0.75));

impl LanternHitbox {
    pub fn instance() -> &'static Self {
        &LANTERN_HITBOX
    }
}

impl BlockHitbox for LanternHitbox {
    fn get_local_aabbs(&self, _: u16) -> Vec<AABB> {
        vec![LANTERN_AABB]
    }

    fn get_wireframe_vertices(&self, _: u16) -> Vec<Vec3> {
        QUAD_WIREFRAME.to_vec()
    }
}

pub struct CrystalHitbox;

static CRYSTAL_HITBOX: CrystalHitbox = CrystalHitbox;

const CRYSTAL_AABB: AABB =
    AABB::new(Vec3::new(0.3, 0.3, 0.3), Vec3::new(0.7, 0.7, 0.7));

const CRYSTAL_WIREFRAME: [Vec3; 24] = [
    Vec3::new(0.3, 0.3, 0.3),
    Vec3::new(0.7, 0.3, 0.3),
    Vec3::new(0.7, 0.3, 0.3),
    Vec3::new(0.7, 0.7, 0.3),
    Vec3::new(0.7, 0.7, 0.3),
    Vec3::new(0.3, 0.7, 0.3),
    Vec3::new(0.3, 0.7, 0.3),
    Vec3::new(0.3, 0.3, 0.3),
    Vec3::new(0.3, 0.3, 0.7),
    Vec3::new(0.7, 0.3, 0.7),
    Vec3::new(0.7, 0.3, 0.7),
    Vec3::new(0.7, 0.7, 0.7),
    Vec3::new(0.7, 0.7, 0.7),
    Vec3::new(0.3, 0.7, 0.7),
    Vec3::new(0.3, 0.7, 0.7),
    Vec3::new(0.3, 0.3, 0.7),
    Vec3::new(0.3, 0.3, 0.3),
    Vec3::new(0.3, 0.3, 0.7),
    Vec3::new(0.7, 0.3, 0.3),
    Vec3::new(0.7, 0.3, 0.7),
    Vec3::new(0.7, 0.7, 0.3),
    Vec3::new(0.7, 0.7, 0.7),
    Vec3::new(0.3, 0.7, 0.3),
    Vec3::new(0.3, 0.7, 0.7),
];

impl CrystalHitbox {
    pub fn instance() -> &'static Self {
        &CRYSTAL_HITBOX
    }
}

impl BlockHitbox for CrystalHitbox {
    fn get_local_aabbs(&self, _: u16) -> Vec<AABB> {
        vec![CRYSTAL_AABB]
    }

    fn get_wireframe_vertices(&self, _: u16) -> Vec<Vec3> {
        CRYSTAL_WIREFRAME.to_vec()
    }
}
