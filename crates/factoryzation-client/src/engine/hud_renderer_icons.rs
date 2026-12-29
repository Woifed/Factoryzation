#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Перенос `Engine/HudRenderer.Icons.cs` — изометрические иконки блоков в
// HUD: граней бокса (top/side UV из атласа), special-формы (ступени,
// плиты, проволока, саженцы) и кристалл с автономной текстурой.
//
// В wgpu нет мгновенного DrawArrays — вершины складываются в
// block_vertex_buf и отдаются одним draw (структура pass'а уточняется на
// этапе ошибок).

use factoryzation_common::items::BlockId;
use factoryzation_common::world::{BlockClassifier, BlockRegistry};

use super::hud_renderer::BlockDraw;
use super::HudRenderer;

/// Атрибуты вершины HUD-блока: pos2 + uv2 + shade(1) + alpha(1).
const FLOATS_PER_VERT: usize = 6;

impl HudRenderer {
    /// C#: `DrawBoxFaces` — 6 вершин на грань × 3 грани = 18 вершин.
    #[allow(clippy::too_many_arguments)]
    fn draw_box_faces(
        &self,
        verts: &mut Vec<f32>,
        center_x: f32,
        center_y: f32,
        s: f32,
        ox: f32,
        oy: f32,
        oz: f32,
        sx: f32,
        sy: f32,
        sz: f32,
        top_u_min: f32,
        top_u_max: f32,
        top_v_min: f32,
        top_v_max: f32,
        side_u_min: f32,
        side_u_max: f32,
        side_v_min: f32,
        side_v_max: f32,
        alpha: f32,
    ) {
        let (tx0, ty0) = Self::iso_project(ox, oy + sy, oz);
        let (tx1, ty1) = Self::iso_project(ox + sx, oy + sy, oz);
        let (tx2, ty2) = Self::iso_project(ox + sx, oy + sy, oz + sz);
        let (tx3, ty3) = Self::iso_project(ox, oy + sy, oz + sz);

        let (rx0, ry0) = Self::iso_project(ox + sx, oy, oz);
        let (rx1, ry1) = Self::iso_project(ox + sx, oy + sy, oz);
        let (rx2, ry2) = Self::iso_project(ox + sx, oy + sy, oz + sz);
        let (rx3, ry3) = Self::iso_project(ox + sx, oy, oz + sz);

        let (lx0, ly0) = Self::iso_project(ox, oy, oz + sz);
        let (lx1, ly1) = Self::iso_project(ox, oy + sy, oz + sz);
        let (lx2, ly2) = Self::iso_project(ox + sx, oy + sy, oz + sz);
        let (lx3, ly3) = Self::iso_project(ox + sx, oy, oz + sz);

        // Верхняя грань (shade = 2 — ярче).
        let top = [
            (tx0, ty0, top_u_min, top_v_min, 2.0f32),
            (tx1, ty1, top_u_max, top_v_min, 2.0),
            (tx2, ty2, top_u_max, top_v_max, 2.0),
            (tx0, ty0, top_u_min, top_v_min, 2.0),
            (tx2, ty2, top_u_max, top_v_max, 2.0),
            (tx3, ty3, top_u_min, top_v_max, 2.0),
        ];
        // Правая грань (shade = 1).
        let right = [
            (rx0, ry0, side_u_min, side_v_max, 1.0f32),
            (rx1, ry1, side_u_min, side_v_min, 1.0),
            (rx2, ry2, side_u_max, side_v_min, 1.0),
            (rx0, ry0, side_u_min, side_v_max, 1.0),
            (rx2, ry2, side_u_max, side_v_min, 1.0),
            (rx3, ry3, side_u_max, side_v_max, 1.0),
        ];
        // Левая грань (shade = 0 — темнее).
        let left = [
            (lx0, ly0, side_u_min, side_v_max, 0.0f32),
            (lx1, ly1, side_u_min, side_v_min, 0.0),
            (lx2, ly2, side_u_max, side_v_min, 0.0),
            (lx0, ly0, side_u_min, side_v_max, 0.0),
            (lx2, ly2, side_u_max, side_v_min, 0.0),
            (lx3, ly3, side_u_max, side_v_max, 0.0),
        ];
        for group in [top.as_slice(), right.as_slice(), left.as_slice()] {
            for &(px, py, u, v, shade) in group {
                verts.extend_from_slice(&[
                    px * s + center_x,
                    py * s + center_y,
                    u,
                    v,
                    shade,
                    alpha,
                ]);
            }
        }
    }

    /// C#: `RenderIsometricBlock` — иконка блока в слоте хотбара.
    pub(crate) fn render_isometric_block(
        &self,
        center_x: f32,
        center_y: f32,
        slot_size: f32,
        block_id: BlockId,
    ) {
        let mut verts: Vec<f32> = Vec::with_capacity(18 * FLOATS_PER_VERT);
        let model_tex =
            self.push_isometric_block(&mut verts, center_x, center_y, slot_size, block_id, 1.0);
        self.draw_block_verts(&verts, model_tex);
    }

    /// C#: `RenderInventoryBlock` — иконка блока в слоте инвентаря.
    pub(crate) fn render_inventory_block(
        &self,
        center_x: f32,
        center_y: f32,
        slot_size: f32,
        block_id: BlockId,
        alpha: f32,
    ) {
        let mut verts: Vec<f32> = Vec::with_capacity(18 * FLOATS_PER_VERT);
        let model_tex =
            self.push_isometric_block(&mut verts, center_x, center_y, slot_size, block_id, alpha);
        self.draw_block_verts(&verts, model_tex);
    }

    /// Общая тело-функция иконки: вычисляет UV тайла (или полный 0..1 для
    /// кристалла) и раскладывает боксы по типу блока.
    #[allow(clippy::too_many_arguments)]
    fn push_isometric_block(
        &self,
        verts: &mut Vec<f32>,
        center_x: f32,
        center_y: f32,
        slot_size: f32,
        block_id: BlockId,
        alpha: f32,
    ) -> bool {
        let data = BlockRegistry::get(block_id);

        // Кристалл текстурируется автономной текстурой (не тайлом атласа):
        // полный UV-прямоугольник 0..1 поверх её биндинга.
        let model_tex = block_id == BlockId::Crystal && self.has_crystal_texture.get();

        let atlas_cols = self.atlas_cols.get() as i32;
        let atlas_rows = self.atlas_rows.get() as i32;

        let top_tex = data.top_tex;
        let side_tex = data.side_tex;

        let (mut top_u_min, mut top_u_max, mut top_v_min, mut top_v_max) = (0.0f32, 1.0, 0.0, 1.0);
        let (mut side_u_min, mut side_u_max, mut side_v_min, mut side_v_max) =
            (0.0f32, 1.0, 0.0, 1.0);
        if !model_tex {
            top_u_min = (top_tex % atlas_cols) as f32 / atlas_cols as f32;
            top_u_max = (top_tex % atlas_cols + 1) as f32 / atlas_cols as f32;
            top_v_min = (top_tex / atlas_cols) as f32 / atlas_rows as f32;
            top_v_max = (top_tex / atlas_cols + 1) as f32 / atlas_rows as f32;

            side_u_min = (side_tex % atlas_cols) as f32 / atlas_cols as f32;
            side_u_max = (side_tex % atlas_cols + 1) as f32 / atlas_cols as f32;
            side_v_min = (side_tex / atlas_cols) as f32 / atlas_rows as f32;
            side_v_max = (side_tex / atlas_cols + 1) as f32 / atlas_rows as f32;
        }

        let s = slot_size * 0.45;
        #[allow(clippy::too_many_arguments)]
        macro_rules! box_at {
            ($ox:expr, $oy:expr, $oz:expr, $sx:expr, $sy:expr, $sz:expr) => {
                self.draw_box_faces(
                    verts,
                    center_x,
                    center_y,
                    s,
                    $ox,
                    $oy,
                    $oz,
                    $sx,
                    $sy,
                    $sz,
                    top_u_min,
                    top_u_max,
                    top_v_min,
                    top_v_max,
                    side_u_min,
                    side_u_max,
                    side_v_min,
                    side_v_max,
                    alpha,
                )
            };
        }

        match block_id {
            BlockId::Stair => {
                box_at!(0.0, 0.0, 0.0, 1.0, 0.5, 1.0);
                box_at!(0.0, 0.5, 0.5, 1.0, 0.5, 0.5);
            }
            BlockId::HorizontalPlate => {
                box_at!(0.0, 0.0, 0.0, 1.0, 0.5, 1.0);
            }
            BlockId::VerticalPlate => {
                box_at!(0.0, 0.0, 0.0, 0.5, 1.0, 1.0);
            }
            BlockId::Wire => {
                box_at!(0.375, 0.0, 0.375, 0.25, 0.125, 0.25);
            }
            BlockId::Sapling => {
                box_at!(0.4, 0.0, 0.4, 0.2, 0.6, 0.2);
            }
            _ => {
                if data.scale_width_only && data.size < 1.0 {
                    let half_w = data.size * 0.5;
                    let ox = 0.5 - half_w;
                    let oz = 0.5 - half_w;
                    let height = if BlockClassifier::is_trunk(block_id) {
                        1.0
                    } else {
                        data.size
                    };
                    box_at!(ox, 0.0, oz, data.size, height, data.size);
                } else if data.size < 1.0 {
                    box_at!(0.0, 0.0, 0.0, data.size, data.size, data.size);
                } else {
                    box_at!(0.0, 0.0, 0.0, 1.0, 1.0, 1.0);
                }
            }
        }

        model_tex
    }

    /// Накопление вершин изометрического блока; отрисовка — в `flush`.
    fn draw_block_verts(&self, verts: &[f32], crystal: bool) {
        if verts.is_empty() {
            return;
        }
        let mut buf = self.block_verts.borrow_mut();
        let start = (buf.len() / FLOATS_PER_VERT) as u32;
        buf.extend_from_slice(verts);
        let count = (verts.len() / FLOATS_PER_VERT) as u32;
        self.block_draws.borrow_mut().push(BlockDraw {
            start,
            count,
            crystal,
        });
    }

    /// C#: `RenderHotbar`/прочие HUD-вызовы: цветные треугольники
    /// (pos2 + rgba4), 6 вершин на прямоугольник.
    pub(crate) fn draw_colored_triangles(&self, verts: &[f32], _vertex_count: usize) {
        if !verts.is_empty() {
            self.colored_verts.borrow_mut().extend_from_slice(verts);
        }
    }
}
