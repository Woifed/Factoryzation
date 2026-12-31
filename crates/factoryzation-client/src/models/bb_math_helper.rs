use glam::{Mat4, Vec3};

/// Математика bbmodel-анимаций (аналог `BbMathHelper` из C#).
pub struct BbMathHelper;

impl BbMathHelper {
    pub fn degrees_to_radians(degrees: f32) -> f32 {
        degrees * std::f32::consts::PI / 180.0
    }

    /// Матрица вращения по Эйлеру (градусы).
    ///
    /// В C# (row-vector) это `CreateRotationX * CreateRotationY * CreateRotationZ`;
    /// glam использует column-vector, поэтому порядок умножения обратный:
    /// `Z * Y * X`.
    pub fn create_from_euler_degrees(euler: Vec3) -> Mat4 {
        let rx = Self::degrees_to_radians(euler.x);
        let ry = Self::degrees_to_radians(euler.y);
        let rz = Self::degrees_to_radians(euler.z);
        Mat4::from_rotation_z(rz) * Mat4::from_rotation_y(ry) * Mat4::from_rotation_x(rx)
    }
}
