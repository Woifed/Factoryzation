use std::collections::HashMap;

use glam::Vec3;

/// Загруженные данные bbmodel (аналог `BbModelData` из C#).
#[derive(Clone, Debug, Default)]
pub struct BbModelData {
    pub name: String,
    pub texture_width: i32,
    pub texture_height: i32,
    /// Сырые пиксели текстуры (RGBA), либо `None` — внешний файл.
    pub texture_data: Option<Vec<u8>>,
    pub texture_file_path: Option<String>,
    pub has_external_texture: bool,
    pub elements: Vec<BbElement>,
    pub bones: Vec<BbBone>,
    pub root_group_uuids: Vec<String>,
    pub animations: HashMap<String, BbAnimationData>,
    /// Имена анимаций в порядке из JSON (как `Dictionary` в C# сохраняет
    /// порядок вставки). Нужен для детерминированного `FindAnimation`.
    pub animation_order: Vec<String>,
}

impl BbModelData {
    /// Имена анимаций в порядке вставки; для вручную собранных моделей без
    /// `animation_order` — отсортированный список ключей.
    pub fn ordered_animation_names(&self) -> Vec<&str> {
        let mut names: Vec<&str> = Vec::with_capacity(self.animations.len());
        let mut seen: std::collections::HashSet<&str> = std::collections::HashSet::new();
        for name in &self.animation_order {
            if self.animations.contains_key(name) && seen.insert(name.as_str()) {
                names.push(name.as_str());
            }
        }
        if names.len() < self.animations.len() {
            let mut rest: Vec<&str> = self
                .animations
                .keys()
                .map(|s| s.as_str())
                .filter(|name| !seen.contains(name))
                .collect();
            rest.sort_unstable();
            names.extend(rest);
        }
        names
    }
}

/// Кубический элемент модели.
#[derive(Clone, Debug, Default)]
pub struct BbElement {
    pub uuid: String,
    pub name: String,
    pub from: Vec3,
    pub to: Vec3,
    pub origin: Vec3,
    pub rotation: Vec3,
    pub inflate: f32,
    pub parent_bone_uuid: Option<String>,
    pub root_group_uuid: Option<String>,
    pub faces: BbFaceData,
    /// Mesh-элемент (`type: "mesh"`): вершины в локальных координатах
    /// относительно `origin` (в пикселях bbmodel), грани с per-vertex UV.
    pub mesh: Option<BbMeshData>,
    /// Скрыт в Blockbench (`visibility: false` или скрытая группа-родитель).
    /// Такие элементы не рисуются (служебные/отключённые части модели).
    pub hidden: bool,
}

/// Геометрия mesh-элемента bbmodel.
#[derive(Clone, Debug, Default)]
pub struct BbMeshData {
    pub vertices: Vec<Vec3>,
    pub faces: Vec<BbMeshFace>,
}

/// Грань mesh-элемента (треугольник/четырёхугольник/n-угольник).
#[derive(Clone, Debug, Default)]
pub struct BbMeshFace {
    /// Индексы в `BbMeshData::vertices` в порядке обхода.
    pub vertices: Vec<u32>,
    /// UV-координаты в пикселях текстуры, параллельны `vertices`.
    pub uvs: Vec<[f32; 2]>,
    pub texture: i32,
}

/// Граневые данные куба: north/south/east/west/up/down.
#[derive(Clone, Debug, Default)]
pub struct BbFaceData {
    pub north: BbFace,
    pub south: BbFace,
    pub east: BbFace,
    pub west: BbFace,
    pub up: BbFace,
    pub down: BbFace,
}

impl BbFaceData {
    pub fn face(&self, index: usize) -> &BbFace {
        match index {
            0 => &self.north,
            1 => &self.south,
            2 => &self.east,
            3 => &self.west,
            4 => &self.up,
            _ => &self.down,
        }
    }

    pub fn face_mut(&mut self, index: usize) -> &mut BbFace {
        match index {
            0 => &mut self.north,
            1 => &mut self.south,
            2 => &mut self.east,
            3 => &mut self.west,
            4 => &mut self.up,
            _ => &mut self.down,
        }
    }
}

/// UV-прямоугольник грани + индекс текстуры.
#[derive(Clone, Debug)]
pub struct BbFace {
    /// `[u0, v0, u1, v1]` в ПИКСЕЛЯХ текстуры — `BbMeshBuilder`
    /// нормализует делением на texture_width/height.
    pub uv: [f32; 4],
    pub texture: i32,
}

impl Default for BbFace {
    fn default() -> Self {
        Self {
            uv: [0.0, 0.0, 1.0, 1.0],
            texture: 0,
        }
    }
}

/// Кость скелета.
#[derive(Clone, Debug, Default)]
pub struct BbBone {
    pub uuid: String,
    pub name: String,
    pub origin: Vec3,
    pub rotation: Vec3,
    pub parent_uuid: Option<String>,
    pub children_uuids: Vec<String>,
    pub element_uuids: Vec<String>,
    /// Скрыта в Blockbench (`visibility: false`) вместе со всем поддеревом.
    pub hidden: bool,
}

/// Анимация целиком.
#[derive(Clone, Debug)]
pub struct BbAnimationData {
    pub name: String,
    pub length: f32,
    /// "loop" / "hold_once" / "hold_last_frame" (как в Blockbench).
    pub loop_mode: String,
    pub snapping: i32,
    /// Ключ — имя аниматора (кости или object).
    pub animators: HashMap<String, BbAnimatorData>,
}

impl Default for BbAnimationData {
    fn default() -> Self {
        Self {
            name: String::new(),
            length: 0.0,
            loop_mode: "loop".to_string(),
            snapping: 24,
            animators: HashMap::new(),
        }
    }
}

/// Аниматор одной кости/объекта: список кейфреймов по каналам.
#[derive(Clone, Debug, Default)]
pub struct BbAnimatorData {
    pub name: String,
    /// "bone" либо "object".
    pub type_: String,
    pub keyframes: Vec<BbKeyframe>,
}

impl BbAnimatorData {
    pub fn new_bone(name: &str) -> Self {
        Self {
            name: name.to_string(),
            type_: "bone".to_string(),
            keyframes: Vec::new(),
        }
    }
}

/// Кейфрейм канала (rotation / position / scale).
#[derive(Clone, Debug)]
pub struct BbKeyframe {
    /// "rotation" / "position" / "scale".
    pub channel: String,
    pub time: f32,
    /// "linear" / "bezier" / "catmullrom" / "step".
    pub interpolation: String,
    /// data_points[0] (targetA / "pre") — значение НА ВХОДЕ в кейфрейм.
    pub value: Option<Vec3>,
    /// data_points[1] (targetB / "end") — значение НА ВЫХОДЕ; `None` => = value.
    pub value_out: Option<Vec3>,
    pub uniform: bool,

    // BB5 bezier-ручки (СМЕЩЕНИЯ; значение — в градусах/блоках, время —
    // нормировано в [0..1] сегмента).
    /// bezier_left_value — value offset левой ручки NEXT (влияет на p2).
    pub bezier_left: Vec3,
    /// bezier_right_value — value offset правой ручки PREV (влияет на p1).
    pub bezier_right: Vec3,
    /// clamp(bezier_left_time + 1, 0, 1).
    pub bezier_left_time: Vec3,
    /// clamp(bezier_right_time, 0, 1).
    pub bezier_right_time: Vec3,
    pub bezier_linked: bool,
}

impl Default for BbKeyframe {
    fn default() -> Self {
        Self {
            channel: String::new(),
            time: 0.0,
            interpolation: "linear".to_string(),
            value: None,
            value_out: None,
            uniform: false,
            bezier_left: Vec3::ZERO,
            bezier_right: Vec3::ZERO,
            bezier_left_time: Vec3::ZERO,
            bezier_right_time: Vec3::ZERO,
            bezier_linked: false,
        }
    }
}
