use glam::Vec2;
use glam::Vec3;

use crate::world::block_model_geometry::BlockModelGeometry;
use crate::world::mesh_strategy::MeshContext;
use crate::world::mesh_strategy::MeshStrategy;
use crate::world::vertex::Vertex;

/// Стратегия для блоков, чья геометрия запечена из .bbmodel (см. BlockModelGeometry).
/// Вариант (0..5) выбирает ориентацию: модель повёрнута так, чтобы её основание
/// прилегало к грани, на которую игрок поставил блок (+Y, -Y, ±X, ±Z).
/// Если клиент не зарегистрировал геометрию (сервер) — блок просто не мешится.
pub struct CrystalMeshStrategy;

static CRYSTAL_MESH_STRATEGY: CrystalMeshStrategy = CrystalMeshStrategy;

impl CrystalMeshStrategy {
    pub fn instance() -> &'static Self {
        &CRYSTAL_MESH_STRATEGY
    }
}

impl MeshStrategy for CrystalMeshStrategy {
    fn generate_mesh(&self, ctx: MeshContext) {
        let baked = match BlockModelGeometry::try_get(ctx.block_id, ctx.variant) {
            Some(b) => b,
            None => return,
        };

        // Кристалл текстурируется СОБСТВЕННОЙ GL-текстурой (не тайлом атласа):
        // UV запечённой модели адресуют её напрямую (0..1), а маркер
        // (-1,-1) в UV2 переключает фрагментный шейдер на сэмплер uModelTex.
        let model_tex_marker = Vec2::new(-1.0, -1.0);

        let center = ctx.world_pos + Vec3::new(0.5, 0.5, 0.5);
        let basis = ctx.verts.len() as u32;

        for v in &baked.vertices {
            ctx.verts.push(Vertex::new_with_uv2(
                center + v.position,
                v.normal,
                ctx.color,
                ctx.ao,
                v.uv,
                model_tex_marker,
            ));
        }

        for i in &baked.indices {
            ctx.inds.push(basis + *i);
        }
    }
}