use std::sync::{LazyLock, Mutex};

use glam::Vec3;

/// Максимум хранимых отпечатков пуль (аналог `BulletHoles.Max` из C#).
pub const MAX: usize = 64;

struct Hole {
    position: Vec3,
    normal: Vec3,
    age: f32,
}

static HOLES: LazyLock<Mutex<Vec<Hole>>> = LazyLock::new(|| Mutex::new(Vec::with_capacity(MAX)));

/// Трекинг недавних точек попадания пуль: мир-шейдер рисует их как мелкие
/// тёмные вмятины без реальной геометрии (аналог статического класса
/// `BulletHoles` из C#).
pub struct BulletHoles;

impl BulletHoles {
    pub const MAX: usize = MAX;

    pub fn new() -> Self {
        Self
    }

    pub fn count() -> usize {
        HOLES.lock().unwrap().len()
    }

    pub fn clear() {
        HOLES.lock().unwrap().clear();
    }

    pub fn add(position: Vec3, normal: Vec3) {
        let mut holes = HOLES.lock().unwrap();
        holes.push(Hole {
            position,
            normal,
            age: 0.0,
        });
        // Как в C#: рост за предел Max удаляет самый старый отпечаток.
        if holes.len() > MAX {
            holes.remove(0);
        }
    }

    pub fn update(delta_time: f32) {
        for hole in HOLES.lock().unwrap().iter_mut() {
            hole.age += delta_time;
        }
    }

    /// Копирует позиции/нормали/возраст в выходные срезы (аналог
    /// `CopyTo` в C#). Возвращает сколько фактически скопировано.
    pub fn copy_to(pos_array: &mut [f32], norm_array: &mut [f32], age_array: &mut [f32]) -> usize {
        let holes = HOLES.lock().unwrap();
        let n = holes
            .len()
            .min(pos_array.len() / 3)
            .min(norm_array.len() / 3)
            .min(age_array.len());
        for (i, hole) in holes[..n].iter().enumerate() {
            pos_array[i * 3 + 0] = hole.position.x;
            pos_array[i * 3 + 1] = hole.position.y;
            pos_array[i * 3 + 2] = hole.position.z;

            norm_array[i * 3 + 0] = hole.normal.x;
            norm_array[i * 3 + 1] = hole.normal.y;
            norm_array[i * 3 + 2] = hole.normal.z;

            age_array[i] = hole.age;
        }
        n
    }
}
