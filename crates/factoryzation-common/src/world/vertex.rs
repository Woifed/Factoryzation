use glam::Vec2;
use glam::Vec3;

#[repr(C)]
#[derive(Clone, Copy, Debug, bytemuck::Pod, bytemuck::Zeroable)]
pub struct Vertex {
    pub position: Vec3,
    pub normal: Vec3,
    pub color: Vec3,
    pub ao: f32,
    pub uv: Vec2,
    pub uv2: Vec2,
}

pub const STRIDE: u32 = 56;

impl Vertex {
    pub const fn new(
        position: Vec3,
        normal: Vec3,
        color: Vec3,
        ao: f32,
        uv: Vec2,
    ) -> Self {
        Self { position, normal, color, ao, uv, uv2: Vec2::ZERO }
    }

    pub const fn new_with_uv2(
        position: Vec3,
        normal: Vec3,
        color: Vec3,
        ao: f32,
        uv: Vec2,
        uv2: Vec2,
    ) -> Self {
        Self { position, normal, color, ao, uv, uv2 }
    }
}

impl PartialEq for Vertex {
    fn eq(&self, other: &Self) -> bool {
        self.position == other.position
            && self.normal == other.normal
            && self.color == other.color
            && (self.ao - other.ao).abs() < 0.0001
            && self.uv == other.uv
            && self.uv2 == other.uv2
    }
}

#[derive(Clone, Debug)]
pub struct ChunkMeshData {
    pub vertices: Vec<Vertex>,
    pub indices: Vec<u32>,
    pub vertex_count: i32,
    pub index_count: i32,
    pub lod_level: i32,
}

impl ChunkMeshData {
    pub fn is_valid(&self) -> bool {
        self.vertex_count > 0
    }
}