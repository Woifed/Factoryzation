use glam::{Vec3, Vec4};

/// Фрустум-тест (Gribb–Hartmann): шесть плоскостей из view-projection матрицы.
///
/// В C# матрица System.Numerics.Matrix4x4 — row-major (M<строка><колонка>),
/// glam::Mat4 — column-major (`x_axis` = 0-я колонка). Поэтому
/// `M14 + M11` = `w_axis.x + x_axis.x`, и в целом плоскости получаются как
/// сумма/разность колонок матрицы:
/// left = w + x, right = w - x, bottom = w + y, top = w - y,
/// near = w + z, far = w - z.
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct Frustum {
    left: Vec4,
    right: Vec4,
    bottom: Vec4,
    top: Vec4,
    near: Vec4,
    far: Vec4,
}

impl Default for Frustum {
    fn default() -> Self {
        Self {
            left: Vec4::ZERO,
            right: Vec4::ZERO,
            bottom: Vec4::ZERO,
            top: Vec4::ZERO,
            near: Vec4::ZERO,
            far: Vec4::ZERO,
        }
    }
}

impl Frustum {
    pub fn new() -> Self {
        Self::default()
    }

    pub fn update(&mut self, view_proj: glam::Mat4) {
        // Плоскости — комбинации СТРОК матрицы (clip = M * p):
        // row0 = clip.x, row3 = clip.w. В glam строки матрицы лежат по
        // столбцам транспонированной матрицы.
        let t = view_proj.transpose();
        let r0 = t.x_axis;
        let r1 = t.y_axis;
        let r2 = t.z_axis;
        let r3 = t.w_axis;

        self.left = r3 + r0;
        self.right = r3 - r0;
        self.bottom = r3 + r1;
        self.top = r3 - r1;
        // wgpu-глубина 0..1: near = clip.z >= 0, far = clip.z <= clip.w.
        self.near = r2;
        self.far = r3 - r2;

        normalize_plane(&mut self.left);
        normalize_plane(&mut self.right);
        normalize_plane(&mut self.bottom);
        normalize_plane(&mut self.top);
        normalize_plane(&mut self.near);
        normalize_plane(&mut self.far);
    }

    pub fn intersects_aabb(&self, min: Vec3, max: Vec3) -> bool {
        is_on_positive_side(self.left, min, max)
            && is_on_positive_side(self.right, min, max)
            && is_on_positive_side(self.bottom, min, max)
            && is_on_positive_side(self.top, min, max)
            && is_on_positive_side(self.near, min, max)
            && is_on_positive_side(self.far, min, max)
    }

    /// Точечное сравнение всех плоскостей для кэширования фрустума в рендерере
    /// (камера неподвижна -> не пересчитывать видимый набор чанков).
    pub fn exact_eq(&self, other: &Frustum) -> bool {
        self.left == other.left
            && self.right == other.right
            && self.bottom == other.bottom
            && self.top == other.top
            && self.near == other.near
            && self.far == other.far
    }

    pub fn planes(&self) -> [Vec4; 6] {
        [
            self.left,
            self.right,
            self.bottom,
            self.top,
            self.near,
            self.far,
        ]
    }
}

fn is_on_positive_side(plane: Vec4, aabb_min: Vec3, aabb_max: Vec3) -> bool {
    let px = if plane.x > 0.0 { aabb_max.x } else { aabb_min.x };
    let py = if plane.y > 0.0 { aabb_max.y } else { aabb_min.y };
    let pz = if plane.z > 0.0 { aabb_max.z } else { aabb_min.z };
    plane.x * px + plane.y * py + plane.z * pz + plane.w >= 0.0
}

fn normalize_plane(plane: &mut Vec4) {
    let len = (plane.x * plane.x + plane.y * plane.y + plane.z * plane.z).sqrt();
    if len > 0.0 {
        let inv = 1.0 / len;
        plane.x *= inv;
        plane.y *= inv;
        plane.z *= inv;
        plane.w *= inv;
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use glam::Mat4;

    fn camera_frustum() -> Frustum {
        let proj = Mat4::perspective_rh(70.0_f32.to_radians(), 16.0 / 9.0, 0.1, 500.0);
        let view = Mat4::look_at_rh(Vec3::ZERO, Vec3::new(0.0, 0.0, -1.0), Vec3::Y);
        let mut frustum = Frustum::new();
        frustum.update(proj * view);
        frustum
    }

    #[test]
    fn intersects_in_front_and_rejects_behind_and_outside() {
        let frustum = camera_frustum();

        assert!(frustum.intersects_aabb(
            Vec3::new(-1.0, -1.0, -10.0),
            Vec3::new(1.0, 1.0, -8.0)
        ));

        // Позади камеры.
        assert!(!frustum.intersects_aabb(
            Vec3::new(-1.0, -1.0, 5.0),
            Vec3::new(1.0, 1.0, 7.0)
        ));

        // Далеко справа за пределами поля зрения.
        assert!(!frustum.intersects_aabb(
            Vec3::new(100.0, -1.0, -10.0),
            Vec3::new(102.0, 1.0, -8.0)
        ));

        // Ближе near-плоскости.
        assert!(!frustum.intersects_aabb(
            Vec3::new(-1.0, -1.0, -0.05),
            Vec3::new(1.0, 1.0, -0.02)
        ));

        // Дальше far-плоскости.
        assert!(!frustum.intersects_aabb(
            Vec3::new(-1.0, -1.0, -600.0),
            Vec3::new(1.0, 1.0, -550.0)
        ));
    }

    #[test]
    fn chunk_sized_aabb_partially_at_edge_is_visible() {
        let frustum = camera_frustum();
        // Чанк 32x32x32 на расстоянии 3 чанков впереди по -Z.
        let min = Vec3::new(-16.0, -16.0, -112.0);
        let max = Vec3::new(16.0, 16.0, -80.0);
        assert!(frustum.intersects_aabb(min, max));
    }
}
