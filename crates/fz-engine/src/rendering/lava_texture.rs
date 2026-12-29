/// Процедурная текстура лавы (аналог `LavaTexture` в C#):
/// две синусоиды разной частоты, смешанные в оранжево-жёлтый градиент.
pub struct LavaTexture;

impl LavaTexture {
    pub fn generate(size: usize) -> Vec<u8> {
        let mut data = vec![0u8; size * size * 4];
        let size_f = size as f32;
        const TAU: f32 = 6.283_185;

        for y in 0..size {
            for x in 0..size {
                let idx = (y * size + x) * 4;

                let nx = x as f32 / size_f;
                let ny = y as f32 / size_f;

                let wave1 = (nx * TAU + ny * TAU * 0.5).sin() * 0.5 + 0.5;
                let wave2 = (nx * TAU * 2.0 - ny * TAU * 1.5).sin() * 0.5 + 0.5;
                let noise = (wave1 + wave2) * 0.5;

                let r = lerp(200.0, 255.0, noise);
                let g = lerp(60.0, 130.0, noise);
                let b = lerp(10.0, 30.0, noise);

                data[idx] = (r.clamp(0.0, 255.0)) as u8;
                data[idx + 1] = (g.clamp(0.0, 255.0)) as u8;
                data[idx + 2] = (b.clamp(0.0, 255.0)) as u8;
                data[idx + 3] = 255;
            }
        }

        data
    }
}

#[inline]
fn lerp(a: f32, b: f32, t: f32) -> f32 {
    a + (b - a) * t
}
