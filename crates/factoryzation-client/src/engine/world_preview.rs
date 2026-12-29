use factoryzation_game::world::noise;

/// РџСЂРµРІСЊСЋ РјРёСЂР° РґР»СЏ РјРµРЅСЋ (Р°РЅР°Р»РѕРі `WorldPreview` РёР· C#): CPU-РєР°СЂС‚РёРЅРєР°
/// 64Г—64 РёР· С€СѓРјР° РІС‹СЃРѕС‚ РїРѕРІРµСЂС…РЅРѕСЃС‚Рё СЃ РЅР°СЃС‚СЂРѕР№РєР°РјРё РіРµРЅРµСЂР°С‚РѕСЂР°
/// (С‡Р°СЃС‚РѕС‚Р°, РІС‹СЃРѕС‚Р°, РїРµС‰РµСЂС‹, СЃРёРґ, СѓСЂРѕРІРµРЅСЊ РјРѕСЂСЏ).
pub struct WorldPreview {
    pub(crate) pixels: Vec<u8>,
    pub(crate) dirty: bool,

    pub(crate) frequency: f64,
    pub(crate) height: f64,
    pub(crate) cave_threshold: f64,
    pub(crate) octaves: i32,
    pub(crate) persistence: f64,
    pub(crate) lacunarity: f64,
    pub(crate) seed: i32,
    pub(crate) sea_level: i32,
    pub caves_enabled: bool,
}

impl Default for WorldPreview {
    fn default() -> Self {
        Self::new()
    }
}

impl WorldPreview {
    pub const PREVIEW_SIZE: usize = 64;

    pub fn new() -> Self {
        Self {
            pixels: vec![0; Self::PREVIEW_SIZE * Self::PREVIEW_SIZE * 4],
            dirty: true,
            frequency: 0.005,
            height: 64.0,
            cave_threshold: 0.62,
            octaves: 6,
            persistence: 0.5,
            lacunarity: 2.0,
            seed: 42,
            sea_level: 32,
            caves_enabled: true,
        }
    }

    pub fn frequency(&self) -> f32 {
        self.frequency as f32
    }
    pub fn set_frequency(&mut self, v: f32) {
        self.frequency = v as f64;
        self.dirty = true;
    }

    pub fn height(&self) -> f32 {
        self.height as f32
    }
    pub fn set_height(&mut self, v: f32) {
        self.height = v as f64;
        self.dirty = true;
    }

    pub fn cave_threshold(&self) -> f32 {
        self.cave_threshold as f32
    }
    pub fn set_cave_threshold(&mut self, v: f32) {
        self.cave_threshold = v as f64;
        self.dirty = true;
    }

    pub fn octaves(&self) -> i32 {
        self.octaves
    }
    pub fn set_octaves(&mut self, v: i32) {
        self.octaves = v;
        self.dirty = true;
    }

    pub fn persistence(&self) -> f32 {
        self.persistence as f32
    }
    pub fn set_persistence(&mut self, v: f32) {
        self.persistence = v as f64;
        self.dirty = true;
    }

    pub fn lacunarity(&self) -> f32 {
        self.lacunarity as f32
    }
    pub fn set_lacunarity(&mut self, v: f32) {
        self.lacunarity = v as f64;
        self.dirty = true;
    }

    pub fn seed(&self) -> i32 {
        self.seed
    }
    pub fn set_seed(&mut self, v: i32) {
        self.seed = v;
        self.dirty = true;
    }

    pub fn sea_level(&self) -> i32 {
        self.sea_level
    }
    pub fn set_sea_level(&mut self, v: i32) {
        self.sea_level = v;
        self.dirty = true;
    }

    pub fn pixels(&self) -> &[u8] {
        &self.pixels
    }

    pub fn is_dirty(&self) -> bool {
        self.dirty
    }

    pub fn regenerate_if_needed(&mut self) {
        if self.dirty {
            self.regenerate();
        }
    }

    pub fn mark_clean(&mut self) {
        self.dirty = false;
    }

    pub fn regenerate(&mut self) {
        let preview_height = self.height as i32 + 8;

        for z in 0..Self::PREVIEW_SIZE {
            for x in 0..Self::PREVIEW_SIZE {
                let world_x = (x * 2) as f64;
                let world_z = (z * 2) as f64;

                let nx = (world_x + self.seed as f64) * self.frequency;
                let nz = (world_z + self.seed as f64) * self.frequency;

                let mut h = noise::octave_noise(
                    nx,
                    0.0,
                    nz,
                    self.octaves,
                    self.persistence,
                    self.lacunarity,
                );
                h = (h + 1.0) * 0.5;
                let surface_height = (h * self.height) as i32 + 8;

                let (r, g, b): (f32, f32, f32);

                if surface_height <= self.sea_level + 1 {
                    (r, g, b) = (0.15, 0.35, 0.60);
                } else if surface_height <= self.sea_level + 3 {
                    (r, g, b) = (0.76, 0.70, 0.50);
                } else if (surface_height as f64) < self.height * 0.4 + 8.0 {
                    (r, g, b) = (0.30, 0.65, 0.20);
                } else if (surface_height as f64) < self.height * 0.7 + 8.0 {
                    (r, g, b) = (0.45, 0.35, 0.25);
                } else {
                    (r, g, b) = (0.50, 0.50, 0.50);
                }

                let idx = (z * Self::PREVIEW_SIZE + x) * 4;
                self.pixels[idx] = (r * 255.0) as u8;
                self.pixels[idx + 1] = (g * 255.0) as u8;
                self.pixels[idx + 2] = (b * 255.0) as u8;
                self.pixels[idx + 3] = 255;
            }
        }

        // cave_threshold Рё caves_enabled СѓС‡Р°СЃС‚РІСѓСЋС‚ РІ C# С‚РѕР»СЊРєРѕ РїСЂРё
        // РїРѕР»РЅРѕС†РµРЅРЅРѕР№ РіРµРЅРµСЂР°С†РёРё (Р·РґРµСЃСЊ вЂ” Р·Р°РіРѕС‚РѕРІРєР° РїРѕРґ РЅРµС‘).
        let _ = (self.cave_threshold, self.caves_enabled, preview_height);

        self.dirty = false;
    }
}
