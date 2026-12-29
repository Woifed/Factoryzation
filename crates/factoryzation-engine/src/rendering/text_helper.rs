/// Ширина символа-заглушки, когда шрифт недоступен (как в C#).
const SPACE_WIDTH_MULTIPLIER: f32 = 2.0;
const CHAR_WIDTH_MULTIPLIER: f32 = 4.0;

/// Измеритель текста (аналог `Font.Measure`): реализуется перенесённым `Font`.
pub trait TextMeasurer {
    fn measure(&self, text: &str, scale: f32) -> f32;
}

/// Аналог `TextHelper.MeasureWidth`: грубая оценка `4 * scale` на символ
/// (`2 * scale` для пробела).
pub fn measure_width(text: &str, scale: f32) -> f32 {
    let mut width = 0.0f32;
    for ch in text.chars() {
        width += if ch == ' ' {
            scale * SPACE_WIDTH_MULTIPLIER
        } else {
            scale * CHAR_WIDTH_MULTIPLIER
        };
    }
    width
}

/// То же с явным шрифтом-измерителем (если есть Glyph-метрики).
pub fn measure_width_with(text: &str, scale: f32, font: &dyn TextMeasurer) -> f32 {
    font.measure(text, scale)
}
