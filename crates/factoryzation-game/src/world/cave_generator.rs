use super::noise::octave_noise;

/// Абсолютный низ мира — глубже пещеры не генерируются.
const WORLD_BOTTOM: i32 = -64;

// --- Спагетти ---
const SPAGHETTI_FREQUENCY: f64 = 0.012;
/// Базовая (минимальная) толщина туннелей.
const SPAGHETTI_THRESHOLD_MIN: f64 = 0.035;
/// Максимальная толщина туннелей (толстые ходы).
const SPAGHETTI_THRESHOLD_MAX: f64 = 0.14;
/// Частота поля, задающего толщину вдоль туннеля.
const SPAGHETTI_WIDTH_FREQUENCY: f64 = 0.01;
/// Сжатие по Y -> более горизонтальные ходы.
const SPAGHETTI_VERTICAL_SCALE: f64 = 1.4;

// --- Сыр ---
const CHEESE_FREQUENCY: f64 = 0.03;
const CHEESE_THRESHOLD: f64 = 0.72;
/// Низкочастотное поле-«регион»: где оно высоко, там сырные пещеры
/// разрешены, где низко — запрещены. Разбивает объём на карманы.
const CHEESE_REGION_FREQUENCY: f64 = 0.008;

/// Генератор пещер на основе шума. Использует два подтипа шумовых пещер,
/// которые естественным образом соединяются между собой, так как оба
/// построены на непрерывных полях шума:
///
/// * Пещеры-спагетти — длинные узкие извилистые туннели. Реализованы через
///   пересечение двух ridged-полей шума (Perlin worms): камень удаляется там,
///   где оба поля близки к нулю.
/// * Сырные пещеры — обширные полости с каменными столбами. Реализованы через
///   порог 3D-шума плотности, промодулированный низкочастотным регионным
///   полем, разбивающим объём на «карманы».
///
/// Все границы заданы плавными переходами, промодулированными шумом, поэтому
/// не возникает видимых ровных «полов» и «потолков».
pub struct CaveGenerator {
    seed: i32,
    sea_level: i32,
    /// Масштаб ширины пещер (0 = пещеры отключены).
    scale: f32,
}

impl CaveGenerator {
    pub fn new(seed: i32, sea_level: i32, scale: f32) -> Self {
        Self {
            seed,
            sea_level,
            scale,
        }
    }

    /// true, если блок должен быть вырезан для пещеры.
    /// Принимает предвычисленный jitter для колонки (x,z), чтобы не
    /// пересчитывать depth weight для каждого Y заново.
    pub fn is_cave_carved(&self, x: i32, y: i32, z: i32, surface_height: i32, jitter: f64) -> bool {
        if self.scale <= 0.0 {
            return false;
        }
        if y >= surface_height - 1 {
            return false;
        }
        if y < WORLD_BOTTOM {
            return false;
        }

        let depth_weight = Self::depth_weight_from_jitter(y, surface_height, jitter);
        if depth_weight <= 0.0 {
            return false;
        }

        self.is_spaghetti(x, y, z, depth_weight) || self.is_cheese(x, y, z, depth_weight)
    }

    /// Предвычисляет jitter для колонки (x,z).
    pub fn get_depth_jitter(&self, x: i32, z: i32) -> f64 {
        let bx = (x as f64 + self.seed as f64 * 3.0) * 0.03;
        let bz = (z as f64 + self.seed as f64 * 3.0) * 0.03;
        octave_noise(bx, 0.0, bz, 2, 0.5, 2.0)
    }

    /// Спагетти-туннели: пересечение двух независимых ridged-полей шума.
    /// Канал возникает там, где ОБА поля близки к нулю одновременно.
    /// Толщина туннеля варьируется вдоль длины отдельным полем шума.
    fn is_spaghetti(&self, x: i32, y: i32, z: i32, depth_weight: f64) -> bool {
        let nx = (x as f64 + self.seed as f64) * SPAGHETTI_FREQUENCY;
        let ny = y as f64 * SPAGHETTI_FREQUENCY * SPAGHETTI_VERTICAL_SCALE;
        let nz = (z as f64 + self.seed as f64) * SPAGHETTI_FREQUENCY;

        let a = octave_noise(nx, ny, nz, 2, 0.5, 2.0);
        let b = octave_noise(nx + 111.7, ny + 47.3, nz - 89.1, 2, 0.5, 2.0);

        // Поле толщины: 0..1 плавно вдоль туннеля -> тонкий..толстый.
        let wx = (x as f64 - self.seed as f64 * 4.0) * SPAGHETTI_WIDTH_FREQUENCY;
        let wy = y as f64 * SPAGHETTI_WIDTH_FREQUENCY * 0.5;
        let wz = (z as f64 - self.seed as f64 * 4.0) * SPAGHETTI_WIDTH_FREQUENCY;
        let width_noise = (octave_noise(wx, wy, wz, 2, 0.5, 2.0) + 1.0) * 0.5;
        let width = SPAGHETTI_THRESHOLD_MIN
            + (SPAGHETTI_THRESHOLD_MAX - SPAGHETTI_THRESHOLD_MIN) * width_noise;

        let threshold = width * depth_weight * self.scale as f64;
        a.abs() < threshold && b.abs() < threshold
    }

    /// Сырные полости: порог плотности, ограниченный регионным полем, чтобы
    /// полости не сливались в бесконечные коридоры вдоль X/Z.
    fn is_cheese(&self, x: i32, y: i32, z: i32, depth_weight: f64) -> bool {
        if self.scale < 0.5 {
            return false;
        }

        // Регионное поле: сырные пещеры разрешены лишь в его «пиках».
        let rx = (x as f64 + self.seed as f64 * 2.0) * CHEESE_REGION_FREQUENCY;
        let ry = y as f64 * CHEESE_REGION_FREQUENCY * 0.5;
        let rz = (z as f64 + self.seed as f64 * 2.0) * CHEESE_REGION_FREQUENCY;
        let region = (octave_noise(rx, ry, rz, 2, 0.5, 2.0) + 1.0) * 0.5;

        // Плавный оконный вес региона: >0 только в узкой верхней части
        // диапазона — карманы получаются редкими и компактными.
        let region_weight = smoothstep(0.72, 0.88, region);
        if region_weight <= 0.0 {
            return false;
        }

        let nx = (x as f64 - self.seed as f64) * CHEESE_FREQUENCY;
        let ny = y as f64 * CHEESE_FREQUENCY;
        let nz = (z as f64 - self.seed as f64) * CHEESE_FREQUENCY;

        let density = (octave_noise(nx, ny, nz, 3, 0.5, 2.0) + 1.0) * 0.5;

        // Чем сильнее регион и глубина, тем ниже порог (больше пустот),
        // но регион ограничивает горизонтальную протяжённость.
        let threshold = CHEESE_THRESHOLD - 0.08 * region_weight * depth_weight * self.scale as f64;
        density > threshold
    }

    #[allow(dead_code)]
    fn depth_weight(&self, x: i32, y: i32, z: i32, surface_height: i32) -> f64 {
        let jitter = self.get_depth_jitter(x, z);
        Self::depth_weight_from_jitter(y, surface_height, jitter)
    }

    /// Вес глубины 0..1 по уже готовому jitter-значению колонки. Верхняя и
    /// нижняя границы зоны пещер размыты низкочастотным шумом — поэтому нет
    /// ровных срезов на фиксированных Y.
    fn depth_weight_from_jitter(y: i32, surface_height: i32, jitter: f64) -> f64 {
        let top_edge = surface_height as f64 - 6.0 + jitter * 4.0;
        let top = (top_edge - y as f64) / 6.0;

        let bottom_edge = WORLD_BOTTOM as f64 + 5.0 + jitter * 3.0;
        let bottom = (y as f64 - bottom_edge) / 6.0;

        top.min(bottom).clamp(0.0, 1.0)
    }

    pub fn sea_level(&self) -> i32 {
        self.sea_level
    }
}

fn smoothstep(edge0: f64, edge1: f64, x: f64) -> f64 {
    let t = ((x - edge0) / (edge1 - edge0)).clamp(0.0, 1.0);
    t * t * (3.0 - 2.0 * t)
}
