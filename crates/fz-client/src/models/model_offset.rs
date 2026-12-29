use glam::{Mat4, Vec3};

use super::bb_math_helper::BbMathHelper;

/// Сдвиг/поворот/масштаб модели (аналог `ModelOffset` из C#).
#[derive(Clone, Copy, Debug)]
pub struct ModelOffset {
    pub position: Vec3,
    pub rotation: Vec3,
    pub scale: Vec3,
}

impl Default for ModelOffset {
    fn default() -> Self {
        Self::identity()
    }
}

impl ModelOffset {
    pub const fn identity() -> Self {
        Self {
            position: Vec3::ZERO,
            rotation: Vec3::ZERO,
            scale: Vec3::ONE,
        }
    }

    /// C#: `scale * rotationX * rotationY * rotationZ * translation`
    /// (row-vector) → glam-порядок обратный.
    pub fn to_matrix(&self) -> Mat4 {
        let translation = Mat4::from_translation(self.position);
        let rotation_x = Mat4::from_rotation_x(BbMathHelper::degrees_to_radians(self.rotation.x));
        let rotation_y = Mat4::from_rotation_y(BbMathHelper::degrees_to_radians(self.rotation.y));
        let rotation_z = Mat4::from_rotation_z(BbMathHelper::degrees_to_radians(self.rotation.z));
        let scale = Mat4::from_scale(self.scale);

        translation * rotation_z * rotation_y * rotation_x * scale
    }

    pub fn lerp(a: ModelOffset, b: ModelOffset, t: f32) -> ModelOffset {
        let t = t.clamp(0.0, 1.0);
        ModelOffset {
            position: a.position.lerp(b.position, t),
            rotation: a.rotation.lerp(b.rotation, t),
            scale: a.scale.lerp(b.scale, t),
        }
    }
}
