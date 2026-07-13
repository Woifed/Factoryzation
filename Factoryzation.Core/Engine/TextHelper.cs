namespace Factoryzation.Core.Engine;

public static class TextHelper
{
    private const float SpaceWidthMultiplier = 2f;
    private const float CharWidthMultiplier = 4f;

    public static float MeasureWidth(string text, float scale)
    {
        var font = Font.Current;
        if (font != null)
            return font.Measure(text, scale);

        float width = 0f;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            width += ch == ' ' ? scale * SpaceWidthMultiplier : scale * CharWidthMultiplier;
        }
        return width;
    }
}
