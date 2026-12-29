//! Аналог `SprayMath` из C# — обёртки над базовым сравнением.
//! В Rust это в основном `f32::clamp`/`Ord::max`/`Ord::min`, но методы
//! сохранены, чтобы переносимый код sprаy-паттернов оставался похожим.

#[inline]
pub fn clamp(v: f32, min: f32, max: f32) -> f32 {
    if v < min {
        min
    } else if v > max {
        max
    } else {
        v
    }
}

#[inline]
pub fn max_f32(a: f32, b: f32) -> f32 {
    if a > b {
        a
    } else {
        b
    }
}

#[inline]
pub fn min_f32(a: f32, b: f32) -> f32 {
    if a < b {
        a
    } else {
        b
    }
}

#[inline]
pub fn max_i32(a: i32, b: i32) -> i32 {
    if a > b {
        a
    } else {
        b
    }
}

#[inline]
pub fn min_i32(a: i32, b: i32) -> i32 {
    if a < b {
        a
    } else {
        b
    }
}

/// C#: статический класс `SprayMath` — обёртка над свободными функциями
/// выше. `max`/`min` обобщены, потому что в переносе ими пользуются и
/// `i32` (shot_count), и `f32` (spread).
pub struct SprayMath;

impl SprayMath {
    pub fn clamp(v: f32, min: f32, max: f32) -> f32 {
        clamp(v, min, max)
    }

    pub fn max<T: PartialOrd>(a: T, b: T) -> T {
        if a > b {
            a
        } else {
            b
        }
    }

    pub fn min<T: PartialOrd>(a: T, b: T) -> T {
        if a < b {
            a
        } else {
            b
        }
    }

    pub fn max_f32(a: f32, b: f32) -> f32 {
        max_f32(a, b)
    }

    pub fn min_f32(a: f32, b: f32) -> f32 {
        min_f32(a, b)
    }

    pub fn max_i32(a: i32, b: i32) -> i32 {
        max_i32(a, b)
    }

    pub fn min_i32(a: i32, b: i32) -> i32 {
        min_i32(a, b)
    }
}
