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

    /// Legacy world-shader tint, used for C# weather matching.
    /// Возвращается в линейном пространстве: шейдер мира применяет
    /// `pow(c, 1/2.2)`, и после гаммы цвет должен совпадать с дневной/
    /// ночной палитрой (иначе ночью туман становился ярко-синим).
    pub fn legacy_atmosphere_color(day_factor: f32) -> Vec3 {
        Self::to_linear(tricolor(
            Vec3::new(0.52, 0.73, 0.92),
            Vec3::new(0.75, 0.45, 0.30),
            Vec3::new(0.01, 0.01, 0.05),
            day_factor,
        ))
    }

    /// Множитель «дневного света» для погоды: 0 — ночь, 1 — день.
    /// Совпадает с переходной зоной сумерек в палитре неба (0.2..0.6),
    /// чтобы дождь не осветлял ночное небо и туман.
    pub fn weather_daylight(day_factor: f32) -> f32 {
        let t = ((day_factor - 0.2) / 0.4).clamp(0.0, 1.0);
        t * t * (3.0 - 2.0 * t)
    }

    /// Цвет пасмурного неба (display-space) для дождя/грозы с учётом
    /// времени суток: днём серый, ночью почти чёрный.
    pub fn weather_overcast_color(day_factor: f32) -> Vec3 {
        let day = Vec3::new(0.42, 0.46, 0.50);
        let night = Vec3::new(0.015, 0.018, 0.025);
        night.lerp(day, Self::weather_daylight(day_factor))
    }

    /// Цвет тумана (линейный, как ожидает шейдер мира). `day_display` —
    /// дневной display-цвет; ночью он затемняется до тёмного оттенка,
    /// чтобы туман не делал ночь светлее.
    pub fn weather_fog_color(day_display: Vec3, day_factor: f32) -> Vec3 {
        let brightness = lerp(0.04, 1.0, Self::weather_daylight(day_factor));
        Self::to_linear(day_display * brightness)
    }

    /// Цвет полос дождя (display-space), затемняется ночью.
    pub fn rain_streak_color(day_factor: f32) -> Vec3 {
        let brightness = lerp(0.12, 1.0, Self::weather_daylight(day_factor));
        Vec3::new(0.75, 0.85, 0.95) * brightness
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
    fn rainy_night_is_not_brighter_than_clear_night() {
        let luma = |c: Vec3| 0.2126 * c.x + 0.7152 * c.y + 0.0722 * c.z;
        for day_factor in [0.0, 0.1, 0.2] {
            let clear_sky = SkyMath::compute_sky_color(day_factor);
            let overcast = SkyMath::weather_overcast_color(day_factor);
            let rain_sky = clear_sky.lerp(overcast, 0.7);
            let storm_sky = clear_sky.lerp(overcast, 0.85);
            assert!(
                luma(rain_sky) <= luma(clear_sky) + 1e-6,
                "day_factor={day_factor}: rain sky {rain_sky:?} brighter than clear {clear_sky:?}"
            );
            assert!(
                luma(storm_sky) <= luma(clear_sky) + 1e-6,
                "day_factor={day_factor}: storm sky {storm_sky:?} brighter than clear {clear_sky:?}"
            );
            let fog_linear = SkyMath::weather_fog_color(Vec3::new(0.55, 0.58, 0.62), day_factor);
            let fog_display = Vec3::new(
                fog_linear.x.powf(1.0 / 2.2),
                fog_linear.y.powf(1.0 / 2.2),
                fog_linear.z.powf(1.0 / 2.2),
            );
            assert!(
                luma(fog_display) <= luma(clear_sky) + 1e-3,
                "day_factor={day_factor}: rain fog {fog_display:?} brighter than clear {clear_sky:?}"
            );
        }
    }

    #[test]
    fn rainy_day_keeps_overcast_and_fog_gray() {
        let overcast = SkyMath::weather_overcast_color(1.0);
        assert!((overcast - Vec3::new(0.42, 0.46, 0.50)).length() < 1e-6);
        let fog = SkyMath::weather_fog_color(Vec3::new(0.55, 0.58, 0.62), 1.0);
        let display = Vec3::new(
            fog.x.powf(1.0 / 2.2),
            fog.y.powf(1.0 / 2.2),
            fog.z.powf(1.0 / 2.2),
        );
        assert!((display - Vec3::new(0.55, 0.58, 0.62)).length() < 1e-4);
    }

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

    #[test]
    fn legacy_atmosphere_night_stays_dark_after_gamma() {
        let night = SkyMath::legacy_atmosphere_color(0.0);
        let gamma = Vec3::new(
            night.x.powf(1.0 / 2.2),
            night.y.powf(1.0 / 2.2),
            night.z.powf(1.0 / 2.2),
        );
        assert!((gamma - Vec3::new(0.01, 0.01, 0.05)).length() < 1e-4);
    }
}
