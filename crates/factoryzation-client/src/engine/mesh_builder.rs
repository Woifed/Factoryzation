use glam::Mat4;

/// World pipeline: position, normal, color, AO, UV, UV2.
pub const BOX_VERTEX_FLOATS: usize = 14;
const _: () = assert!(BOX_VERTEX_FLOATS * 4 == factoryzation_common::world::vertex::STRIDE as usize);

#[inline]
fn push(verts: &mut Vec<f32>, p: [f32; 3], n: [f32; 3], uv: [f32; 2]) {
    verts.extend_from_slice(&[
        p[0], p[1], p[2], n[0], n[1], n[2], 1.0, 1.0, 1.0, 1.0, uv[0], uv[1], 0.0, 0.0,
    ]);
}

/// Добавляет 36 вершин (6 граней) бокса с раздельными UV для верх/бок/низ.
#[allow(clippy::too_many_arguments)]
pub fn append_box_verts(
    verts: &mut Vec<f32>,
    x0: f32,
    y0: f32,
    z0: f32,
    sx: f32,
    sy: f32,
    sz: f32,
    top_u_min: f32,
    top_v_min: f32,
    top_u_max: f32,
    top_v_max: f32,
    side_u_min: f32,
    side_v_min: f32,
    side_u_max: f32,
    side_v_max: f32,
    bot_u_min: f32,
    bot_v_min: f32,
    bot_u_max: f32,
    bot_v_max: f32,
) {
    let (x1, y1, z1) = (x0 + sx, y0 + sy, z0 + sz);

    // Верх (+Y)
    push(verts, [x0, y1, z0], [0.0, 1.0, 0.0], [top_u_min, top_v_min]);
    push(verts, [x1, y1, z1], [0.0, 1.0, 0.0], [top_u_max, top_v_max]);
    push(verts, [x1, y1, z0], [0.0, 1.0, 0.0], [top_u_max, top_v_min]);
    push(verts, [x0, y1, z0], [0.0, 1.0, 0.0], [top_u_min, top_v_min]);
    push(verts, [x0, y1, z1], [0.0, 1.0, 0.0], [top_u_min, top_v_max]);
    push(verts, [x1, y1, z1], [0.0, 1.0, 0.0], [top_u_max, top_v_max]);

    // Низ (-Y)
    push(verts, [x0, y0, z0], [0.0, -1.0, 0.0], [bot_u_min, bot_v_min]);
    push(verts, [x1, y0, z0], [0.0, -1.0, 0.0], [bot_u_max, bot_v_min]);
    push(verts, [x1, y0, z1], [0.0, -1.0, 0.0], [bot_u_max, bot_v_max]);
    push(verts, [x0, y0, z0], [0.0, -1.0, 0.0], [bot_u_min, bot_v_min]);
    push(verts, [x1, y0, z1], [0.0, -1.0, 0.0], [bot_u_max, bot_v_max]);
    push(verts, [x0, y0, z1], [0.0, -1.0, 0.0], [bot_u_min, bot_v_max]);

    // +Z
    push(verts, [x0, y0, z1], [0.0, 0.0, 1.0], [side_u_min, side_v_max]);
    push(verts, [x1, y0, z1], [0.0, 0.0, 1.0], [side_u_max, side_v_max]);
    push(verts, [x1, y1, z1], [0.0, 0.0, 1.0], [side_u_max, side_v_min]);
    push(verts, [x0, y0, z1], [0.0, 0.0, 1.0], [side_u_min, side_v_max]);
    push(verts, [x1, y1, z1], [0.0, 0.0, 1.0], [side_u_max, side_v_min]);
    push(verts, [x0, y1, z1], [0.0, 0.0, 1.0], [side_u_min, side_v_min]);

    // -Z
    push(verts, [x0, y0, z0], [0.0, 0.0, -1.0], [side_u_min, side_v_max]);
    push(verts, [x1, y1, z0], [0.0, 0.0, -1.0], [side_u_max, side_v_min]);
    push(verts, [x1, y0, z0], [0.0, 0.0, -1.0], [side_u_max, side_v_max]);
    push(verts, [x0, y0, z0], [0.0, 0.0, -1.0], [side_u_min, side_v_max]);
    push(verts, [x0, y1, z0], [0.0, 0.0, -1.0], [side_u_min, side_v_min]);
    push(verts, [x1, y1, z0], [0.0, 0.0, -1.0], [side_u_max, side_v_min]);

    // +X
    push(verts, [x1, y0, z0], [1.0, 0.0, 0.0], [side_u_min, side_v_max]);
    push(verts, [x1, y1, z1], [1.0, 0.0, 0.0], [side_u_max, side_v_min]);
    push(verts, [x1, y0, z1], [1.0, 0.0, 0.0], [side_u_max, side_v_max]);
    push(verts, [x1, y0, z0], [1.0, 0.0, 0.0], [side_u_min, side_v_max]);
    push(verts, [x1, y1, z0], [1.0, 0.0, 0.0], [side_u_min, side_v_min]);
    push(verts, [x1, y1, z1], [1.0, 0.0, 0.0], [side_u_max, side_v_min]);

    // -X
    push(verts, [x0, y0, z0], [-1.0, 0.0, 0.0], [side_u_min, side_v_max]);
    push(verts, [x0, y0, z1], [-1.0, 0.0, 0.0], [side_u_max, side_v_max]);
    push(verts, [x0, y1, z1], [-1.0, 0.0, 0.0], [side_u_max, side_v_min]);
    push(verts, [x0, y0, z0], [-1.0, 0.0, 0.0], [side_u_min, side_v_max]);
    push(verts, [x0, y1, z1], [-1.0, 0.0, 0.0], [side_u_max, side_v_min]);
    push(verts, [x0, y1, z0], [-1.0, 0.0, 0.0], [side_u_min, side_v_min]);
}

/// Бокс с тайлингом UV по мировым координатам (UV повторяются каждый блок).
#[allow(clippy::too_many_arguments)]
pub fn append_box_verts_tiled(
    verts: &mut Vec<f32>,
    x0: f32,
    y0: f32,
    z0: f32,
    sx: f32,
    sy: f32,
    sz: f32,
    u_min: f32,
    v_min: f32,
    u_max: f32,
    v_max: f32,
) {
    let (x1, y1, z1) = (x0 + sx, y0 + sy, z0 + sz);
    let (u_range, v_range) = (u_max - u_min, v_max - v_min);

    let ux = |x: f32| u_min + x * u_range;
    let vz = |z: f32| v_min + z * v_range;
    let vy = |y: f32| v_min + y * v_range;

    // Верх (+Y) / низ (-Y): UV по XZ.
    push(verts, [x0, y1, z0], [0.0, 1.0, 0.0], [ux(x0), vz(z0)]);
    push(verts, [x1, y1, z1], [0.0, 1.0, 0.0], [ux(x1), vz(z1)]);
    push(verts, [x1, y1, z0], [0.0, 1.0, 0.0], [ux(x1), vz(z0)]);
    push(verts, [x0, y1, z0], [0.0, 1.0, 0.0], [ux(x0), vz(z0)]);
    push(verts, [x0, y1, z1], [0.0, 1.0, 0.0], [ux(x0), vz(z1)]);
    push(verts, [x1, y1, z1], [0.0, 1.0, 0.0], [ux(x1), vz(z1)]);

    push(verts, [x0, y0, z0], [0.0, -1.0, 0.0], [ux(x0), vz(z0)]);
    push(verts, [x1, y0, z0], [0.0, -1.0, 0.0], [ux(x1), vz(z0)]);
    push(verts, [x1, y0, z1], [0.0, -1.0, 0.0], [ux(x1), vz(z1)]);
    push(verts, [x0, y0, z0], [0.0, -1.0, 0.0], [ux(x0), vz(z0)]);
    push(verts, [x1, y0, z1], [0.0, -1.0, 0.0], [ux(x1), vz(z1)]);
    push(verts, [x0, y0, z1], [0.0, -1.0, 0.0], [ux(x0), vz(z1)]);

    // ±Z: UV по XY.
    push(verts, [x0, y0, z1], [0.0, 0.0, 1.0], [ux(x0), vy(y0)]);
    push(verts, [x1, y0, z1], [0.0, 0.0, 1.0], [ux(x1), vy(y0)]);
    push(verts, [x1, y1, z1], [0.0, 0.0, 1.0], [ux(x1), vy(y1)]);
    push(verts, [x0, y0, z1], [0.0, 0.0, 1.0], [ux(x0), vy(y0)]);
    push(verts, [x1, y1, z1], [0.0, 0.0, 1.0], [ux(x1), vy(y1)]);
    push(verts, [x0, y1, z1], [0.0, 0.0, 1.0], [ux(x0), vy(y1)]);

    push(verts, [x0, y0, z0], [0.0, 0.0, -1.0], [ux(x0), vy(y0)]);
    push(verts, [x1, y1, z0], [0.0, 0.0, -1.0], [ux(x1), vy(y1)]);
    push(verts, [x1, y0, z0], [0.0, 0.0, -1.0], [ux(x1), vy(y0)]);
    push(verts, [x0, y0, z0], [0.0, 0.0, -1.0], [ux(x0), vy(y0)]);
    push(verts, [x0, y1, z0], [0.0, 0.0, -1.0], [ux(x0), vy(y1)]);
    push(verts, [x1, y1, z0], [0.0, 0.0, -1.0], [ux(x1), vy(y1)]);

    // ±X: UV по ZY.
    push(verts, [x1, y0, z0], [1.0, 0.0, 0.0], [ux(z0), vy(y0)]);
    push(verts, [x1, y1, z1], [1.0, 0.0, 0.0], [ux(z1), vy(y1)]);
    push(verts, [x1, y0, z1], [1.0, 0.0, 0.0], [ux(z1), vy(y0)]);
    push(verts, [x1, y0, z0], [1.0, 0.0, 0.0], [ux(z0), vy(y0)]);
    push(verts, [x1, y1, z0], [1.0, 0.0, 0.0], [ux(z0), vy(y1)]);
    push(verts, [x1, y1, z1], [1.0, 0.0, 0.0], [ux(z1), vy(y1)]);

    push(verts, [x0, y0, z0], [-1.0, 0.0, 0.0], [ux(z0), vy(y0)]);
    push(verts, [x0, y0, z1], [-1.0, 0.0, 0.0], [ux(z1), vy(y0)]);
    push(verts, [x0, y1, z1], [-1.0, 0.0, 0.0], [ux(z1), vy(y1)]);
    push(verts, [x0, y0, z0], [-1.0, 0.0, 0.0], [ux(z0), vy(y0)]);
    push(verts, [x0, y1, z1], [-1.0, 0.0, 0.0], [ux(z1), vy(y1)]);
    push(verts, [x0, y1, z0], [-1.0, 0.0, 0.0], [ux(z0), vy(y1)]);
}

/// Запекает `model` в вершины, добавленные начиная с индекса- float
/// `start_count` (позиция трансформируется, нормаль — поворотом с
/// нормализацией; цвет/UV не трогаются).
pub fn bake_model_matrix(verts: &mut [f32], start_count: usize, model: Mat4) {
    let count = (verts.len().saturating_sub(start_count)) / BOX_VERTEX_FLOATS;
    for v in 0..count {
        let i = start_count + v * BOX_VERTEX_FLOATS;
        let p = [verts[i], verts[i + 1], verts[i + 2]];
        let n = [verts[i + 3], verts[i + 4], verts[i + 5]];

        let tp = model.transform_point3(glam::Vec3::from_array(p));
        verts[i] = tp.x;
        verts[i + 1] = tp.y;
        verts[i + 2] = tp.z;

        let tn = model.transform_vector3(glam::Vec3::from_array(n));
        let len = tn.length();
        let tn = if len > 1e-6 { tn / len } else { tn };
        verts[i + 3] = tn.x;
        verts[i + 4] = tn.y;
        verts[i + 5] = tn.z;
    }
}
