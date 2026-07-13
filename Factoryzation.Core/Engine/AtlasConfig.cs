namespace Factoryzation.Core.Engine;

public static class AtlasConfig
{
    public static int Columns { get; private set; } = 3;
    public static int Rows { get; private set; } = 4;

    public static void Init(TextureAtlas atlas)
    {
        Columns = atlas.Columns;
        Rows = atlas.Rows;
    }
}
