/// Генератор сплошной RGBA-текстуры (аналог `SolidTexture` в C#).
pub struct SolidTexture;

impl SolidTexture {
    /// `size x size` пикселей, цвет `(r,g,b)`, альфа = 255.
    pub fn generate(size: usize, r: u8, g: u8, b: u8) -> Vec<u8> {
        let mut data = vec![0u8; size * size * 4];
        for px in data.chunks_exact_mut(4) {
            px[0] = r;
            px[1] = g;
            px[2] = b;
            px[3] = 255;
        }
        data
    }
}
