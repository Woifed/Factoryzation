use glam::Vec3;

/// Математика неба/освещения (аналог `SkyMath` из C#).
pub struct SkyMath;

impl SkyMath {
    pub fn compute_sun_direction(time_hours: f32) -> Vec3 {
        let x = time_hours / 24.0 * 2.0 * std::f32::consts::PI - std::f32::consts::PI / 2.0;
        let y = x.sin();
        let sun_horizontal = x.cos();
        Vec3::new(sun_horizontal, y, 0.3).normalize()
    }

    pub fn compute_day_factor(sun_y: f32) -> f32 {
        (sun_y * 2.0 + 0.5).clamp(0.0, 1.0)
    }

    pub fn compute_sky_color(day_factor: f32) -> Vec3 {
        tricolor(
            Vec3::new(0.74, 0.86, 0.96),
            Vec3::new(0.85, 0.55, 0.35),
            Vec3::new(0.02, 0.02, 0.08),
            day_factor,
        )
    }

    pub fn compute_zenith_color(day_factor: f32) -> Vec3 {
        tricolor(
            Vec3::new(0.35, 0.55, 0.92),
            Vec3::new(0.15, 0.1, 0.25),
            Vec3::new(0.005, 0.005, 0.03),
            day_factor,
        )
    }

    pub fn compute_sunset_color(day_factor: f32) -> Vec3 {
        tricolor(
            Vec3::new(0.55, 0.72, 0.92),
            Vec3::new(0.45, 0.25, 0.55),
            Vec3::new(0.01, 0.01, 0.05),
            day_factor,
        )
    }

    /// Линейный (до гамма-коррекции) вариант цвета для шейдера мира.
    /// Мир выводит цвета через `pow(c, 1/2.2)`, поэтому туман/дымка,
    /// закодированные в линейном пространстве, после гаммы дают ровно
    /// переданный display-цвет.
    pub fn to_linear(color: Vec3) -> Vec3 {
        Vec3::new(
            color.x.powf(2.2),
            color.y.powf(2.2),
            color.z.powf(2.2),
        )
    }

    pub fn compute_atmosphere_color(day_factor: f32) -> Vec3 {
        // Атмосфера должна после гаммы в шейдере мира совпадать с
        // горизонтом неба (`uSkyColor`), который шейдер неба выводит без
        // гаммы. Иначе ночью линейные (0.01, 0.01, 0.05) после pow(1/2.2)
        // превращались в (0.12, 0.12, 0.26) — заметную синюю дымку на фоне
        // почти чёрного неба (0.02, 0.02, 0.08).
        Self::to_linear(Self::compute_sky_color(day_factor))
    }

    pub fn compute_ambient(day_factor: f32) -> f32 {
        lerp(0.01, 0.4, day_factor)
    }

    pub fn compute_diffuse(day_factor: f32) -> f32 {
        lerp(0.008, 0.6, day_factor)
    }

    /// Стабильный цвет игрока по id (HSV-подобный спектр).
    pub fn player_color(player_id: i32) -> Vec3 {
        let h = (player_id as f32 * 0.37).rem_euclid(1.0);
        let r = (h * 3.0 - 1.5).abs() - 0.5;
        let g = 1.0 - (h * 3.0 - 1.0).abs();
        let b = 1.0 - (h * 3.0 - 2.0).abs();
        Vec3::new(r.clamp(0.2, 1.0), g.clamp(0.2, 1.0), b.clamp(0.2, 1.0))
    }
}

/// Трёхцветный градиент дня: night → twilight → day
/// (в C# — повторяющийся блок `if (dayFactor > 0.6) ... if (> 0.2) ...`).
fn tricolor(day: Vec3, twilight: Vec3, night: Vec3, day_factor: f32) -> Vec3 {
    if day_factor > 0.6 {
        return twilight.lerp(day, (day_factor - 0.6) / 0.4);
    }
    if day_factor > 0.2 {
        return night.lerp(twilight, (day_factor - 0.2) / 0.4);
    }
    night
}

fn lerp(a: f32, b: f32, t: f32) -> f32 {
    a + (b - a) * t
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn atmosphere_after_shader_gamma_matches_sky() {
        // Шейдер мира выводит pow(atmosphere, 1/2.2); после этого дымка
        // должна совпадать с горизонтом неба в любое время суток.
        for day_factor in [0.0, 0.2, 0.4, 0.6, 0.8, 1.0] {
            let sky = SkyMath::compute_sky_color(day_factor);
            let atmo = SkyMath::compute_atmosphere_color(day_factor);
            let gamma = Vec3::new(
                atmo.x.powf(1.0 / 2.2),
                atmo.y.powf(1.0 / 2.2),
                atmo.z.powf(1.0 / 2.2),
            );
            assert!((gamma - sky).length() < 1e-4, "day_factor={day_factor}: {gamma:?} != {sky:?}");
        }
    }
}
