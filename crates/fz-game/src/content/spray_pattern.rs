use std::collections::HashMap;
use std::path::{Path, PathBuf};

use glam::Vec2;
use serde::{Deserialize, Serialize};

use super::spray_math::clamp;

/// Сериализация `Vec2` как компактного массива `[x, y]` (аналог
/// `Vector2Converter` из System.Text.Json).
mod vec2_array {
    use glam::Vec2;
    use serde::{Deserialize, Deserializer, Serializer};

    pub fn serialize<S: Serializer>(v: &Vec2, s: S) -> Result<S::Ok, S::Error> {
        use serde::ser::SerializeTuple;
        let mut t = s.serialize_tuple(2)?;
        t.serialize_element(&v.x)?;
        t.serialize_element(&v.y)?;
        t.end()
    }

    pub fn deserialize<'de, D: Deserializer<'de>>(d: D) -> Result<Vec2, D::Error> {
        let arr = <[f32; 2]>::deserialize(d)?;
        Ok(Vec2::new(arr[0], arr[1]))
    }
}

/// Spray pattern для оружия. Траектория последовательных выстрелов описана
/// двумя способами:
///   1. Полилиния (`points`) — рисуется руками в редакторе; путь сэмплируется
///      равномерно по её вершинам.
///   2. Кубическая кривая Безье (P0..P3) — fallback, когда точек нет, чтобы
///      старые/дефолтные паттерны продолжали работать.
/// Координаты в 2D spray-space: X = горизонтальный сдвиг (yaw, градусы),
/// Y = вертикальный (pitch, градусы, плюс = вверх).
/// Путь сэмплируется на t = shot_index / (shot_count - 1). Малый случайный
/// разброс (`spread`) не даёт паттерну быть абсолютно детерминированным.
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(default)]
pub struct SprayPattern {
    #[serde(with = "vec2_array")]
    pub p0: Vec2,
    #[serde(with = "vec2_array")]
    pub p1: Vec2,
    #[serde(with = "vec2_array")]
    pub p2: Vec2,
    #[serde(with = "vec2_array")]
    pub p3: Vec2,

    /// Нарисованная руками траектория: при 2+ точках перекрывает Безье.
    pub points: Vec<Vec2>,

    pub shot_count: i32,

    /// Случайный конус на каждый выстрел, независимый от детерминированной
    /// траектории — естественная неточность оружия.
    pub spread: f32,

    /// Множитель силы отдачи поверх паттерна. У мелких стволов (SMG)
    /// значение выше — всплеск «залпом» вынуждает драться вблизи; у винтовок
    /// ниже — точность на средней дистанции. 1.0 = координаты как есть.
    pub recoil_scale: f32,
}

impl Default for SprayPattern {
    fn default() -> Self {
        Self {
            p0: Vec2::new(0.0, 0.0),
            p1: Vec2::new(1.5, 5.0),
            p2: Vec2::new(-1.5, 12.0),
            p3: Vec2::new(0.5, 20.0),
            points: Vec::new(),
            shot_count: 30,
            spread: 0.6,
            recoil_scale: 1.0,
        }
    }
}

impl SprayPattern {
    pub fn default_pattern() -> Self {
        Self::default()
    }

    pub fn has_custom_shape(&self) -> bool {
        self.points.len() >= 2
    }

    pub fn sample_at(&self, t: f32) -> Vec2 {
        if self.has_custom_shape() {
            let t = clamp(t, 0.0, 1.0);
            let f = t * (self.points.len() - 1) as f32;
            let i = f.floor() as usize;
            if i >= self.points.len() - 1 {
                return self.points[self.points.len() - 1];
            }
            let frac = f - i as f32;
            return self.points[i].lerp(self.points[i + 1], frac);
        }

        let t = clamp(t, 0.0, 1.0);
        let u = 1.0 - t;
        let w0 = u * u * u;
        let w1 = 3.0 * u * u * t;
        let w2 = 3.0 * u * t * t;
        let w3 = t * t * t;
        self.p0 * w0 + self.p1 * w1 + self.p2 * w2 + self.p3 * w3
    }

    /// Абсолютный сдвиг прицела для выстрела `shot_index`. `rng == None` —
    /// без случайного разброса.
    pub fn get_shot_offset(&self, shot_index: i32, rng: Option<&mut dyn RngF32>) -> Vec2 {
        let n = std::cmp::max(self.shot_count, 2);
        let t = shot_index as f32 / (n - 1) as f32;
        let mut p = self.sample_at(t);
        if let Some(rng) = rng {
            if self.spread > 0.0 {
                let angle = rng.next_f32() * std::f32::consts::TAU;
                let radius = rng.next_f32().sqrt() * self.spread;
                p.x += angle.cos() * radius;
                p.y += angle.sin() * radius;
            }
        }
        p
    }
}

/// Минимальный источник случайных f32 для разброса (обёртка над любым RNG).
pub trait RngF32 {
    fn next_f32(&mut self) -> f32;
}

impl<R: rand::Rng> RngF32 for R {
    fn next_f32(&mut self) -> f32 {
        rand::Rng::r#gen(self)
    }
}

/// Коллекция spray-паттернов по оружиям, сериализуемая в JSON. Ключ — имя
/// `ItemId` (например "MP5", "Spear"); без записи — `SprayPattern::default`.
#[derive(Clone, Debug, Default, Serialize, Deserialize)]
#[serde(default)]
pub struct SprayPatternSet {
    pub weapons: HashMap<String, SprayPattern>,
}

fn folder(base_dir: &Path) -> PathBuf {
    base_dir.join("spray_patterns")
}

fn legacy_file(base_dir: &Path) -> PathBuf {
    base_dir.join("spray_patterns.json")
}

fn runtime_dir() -> PathBuf {
    std::env::current_exe()
        .ok()
        .and_then(|p| p.parent().map(|d| d.to_path_buf()))
        .unwrap_or_else(|| PathBuf::from("."))
}

/// Каталог исходников проекта при запуске из dev-сборки, иначе `None`:
/// сохранение туда переживает пересборку и попадает в publish.
fn source_dir() -> Option<PathBuf> {
    let base = runtime_dir();
    let candidate = base.join("..").join("..").join("..").join("..");
    let candidate = candidate.canonicalize().ok()?;
    if candidate == base.canonicalize().ok()? {
        return None;
    }
    let has_project = std::fs::read_dir(&candidate).ok()?.any(|e| {
        e.ok().map_or(false, |e| {
            let name = e.file_name();
            let name = name.to_string_lossy();
            name.ends_with(".csproj") || name == "Cargo.toml"
        })
    });
    if has_project {
        Some(candidate)
    } else {
        None
    }
}

/// Каталоги, из которых игра читает паттерны: runtime первым, затем
/// исходники как dev-fallback.
fn read_dirs() -> Vec<PathBuf> {
    let mut dirs = vec![runtime_dir()];
    if let Some(src) = source_dir() {
        dirs.push(src);
    }
    dirs
}

impl SprayPatternSet {
    /// Папка, куда пишет редактор и откуда читает игра.
    pub fn resolved_path() -> PathBuf {
        folder(&runtime_dir())
    }

    pub fn load() -> Self {
        let mut set = SprayPatternSet::default();

        for base_dir in read_dirs() {
            let folder_path = folder(&base_dir);
            if !folder_path.is_dir() {
                continue;
            }

            if let Ok(entries) = std::fs::read_dir(&folder_path) {
                for entry in entries.flatten() {
                    let path = entry.path();
                    if path.extension().and_then(|e| e.to_str()) != Some("json") {
                        continue;
                    }
                    match std::fs::read_to_string(&path) {
                        Ok(json) => match serde_json::from_str::<SprayPattern>(
                            json.trim_start_matches('\u{feff}'),
                        ) {
                            Ok(p) => {
                                if let Some(stem) = path.file_stem().and_then(|s| s.to_str()) {
                                    set.weapons.insert(stem.to_string(), p);
                                }
                            }
                            Err(ex) => {
                                eprintln!("[SprayPattern] failed to load {path:?}: {ex}");
                            }
                        },
                        Err(ex) => {
                            eprintln!("[SprayPattern] failed to load {path:?}: {ex}");
                        }
                    }
                }
            }
            return set;
        }

        // Backwards-compat: миграция старого одиночного spray_patterns.json.
        for base_dir in read_dirs() {
            let legacy = legacy_file(&base_dir);
            if !legacy.exists() {
                continue;
            }

            if let Ok(json) = std::fs::read_to_string(&legacy) {
                match serde_json::from_str::<SprayPatternSet>(
                    json.trim_start_matches('\u{feff}'),
                ) {
                    Ok(loaded) => {
                        set.weapons = loaded.weapons;
                        Self::migrate_from_legacy(&set, &base_dir);
                    }
                    Err(ex) => {
                        eprintln!("[SprayPattern] failed to load {legacy:?}: {ex}");
                    }
                }
            }
            break;
        }

        set
    }

    fn migrate_from_legacy(set: &SprayPatternSet, base_dir: &Path) {
        let folder_path = folder(base_dir);
        if std::fs::create_dir_all(&folder_path).is_err() {
            return;
        }
        for (key, pattern) in &set.weapons {
            let path = folder_path.join(format!("{key}.json"));
            if let Ok(json) = serde_json::to_string_pretty(pattern) {
                let _ = std::fs::write(path, json);
            }
        }
        let _ = std::fs::remove_file(legacy_file(base_dir));
        println!(
            "[SprayPattern] migrated {} pattern(s) to {}",
            set.weapons.len(),
            folder_path.display()
        );
    }

    pub fn save(&self) {
        // Всегда пишем в runtime-каталог (игра подхватит сразу) и в исходники
        // (dev-сборка) — чтобы переживало пересборки и попадало в publish.
        let mut targets = vec![runtime_dir()];
        if let Some(src) = source_dir() {
            targets.push(src);
        }

        for base_dir in targets {
            let folder_path = folder(&base_dir);
            if let Err(ex) = std::fs::create_dir_all(&folder_path) {
                eprintln!("[SprayPattern] failed to save {folder_path:?}: {ex}");
                continue;
            }
            for (key, pattern) in &self.weapons {
                let path = folder_path.join(format!("{key}.json"));
                match serde_json::to_string_pretty(pattern) {
                    Ok(json) => {
                        if let Err(ex) = std::fs::write(path, json) {
                            eprintln!("[SprayPattern] failed to save {folder_path:?}: {ex}");
                        }
                    }
                    Err(ex) => {
                        eprintln!("[SprayPattern] failed to serialize {key}: {ex}");
                    }
                }
            }
            println!(
                "[SprayPattern] saved {} pattern(s) to {}",
                self.weapons.len(),
                folder_path.display()
            );
        }
    }

    pub fn get_or_add(&mut self, weapon: &str) -> &mut SprayPattern {
        self.weapons
            .entry(weapon.to_string())
            .or_insert_with(SprayPattern::default)
    }
}
