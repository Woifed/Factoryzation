namespace Factoryzation.Core.Engine;

public static class AtlasConfig
{
    public static int Columns { get; private set; } = 3;
    public static int Rows { get; private set; } = 4;

    /// <summary>
    /// Ordered list of texture file paths that make up the atlas. The index of
    /// each entry is its tile index in the atlas, so block definitions can refer
    /// to textures by name instead of hard-coded numbers.
    /// </summary>
    public static readonly string[] TexturePaths =
    [
        "Textures/dustone.png",
        "Textures/dirt.png",
        "Textures/wood.png",
        "Textures/grassblocktop.png",
        "Textures/grassblockside.png",
        "Textures/leaves.png",
        "Textures/logtop.png",
        "Textures/sand.png",
        "Textures/doordown.png",
        "Textures/doorup.png",
        "Textures/planks.png",
        "Textures/frame.png",
        "Textures/coalore.png",
        "Textures/copperore.png",
        "Textures/ironore.png",
        "Textures/glass.png",
        "Textures/grassblocksidelayer.png"
    ];

    /// <summary>
    /// Names of procedurally generated textures appended after the file-based
    /// ones. Their tile index is <see cref="TexturePaths"/>.Length + offset.
    /// </summary>
    public static readonly string[] GeneratedTextureNames = ["water", "lava"];

    public static int DustoneTex => 0;
    public static int DirtTex => 1;
    public static int WoodTex => 2;
    public static int GrassTopTex => 3;
    public static int GrassSideTex => 4;
    public static int LeavesTex => 5;
    public static int LogTopTex => 6;
    public static int SandTex => 7;
    public static int DoorDownTex => 8;
    public static int DoorUpTex => 9;
    public static int PlanksTex => 10;
    public static int FrameTex => 11;
    public static int CoalOreTex => 12;
    public static int CopperOreTex => 13;
    public static int IronOreTex => 14;
    public static int GlassTex => 15;
    public static int GrassSideLayerTex => 16;

    public static int WaterTex => TexturePaths.Length + 0;
    public static int LavaTex => TexturePaths.Length + 1;

    public static void Init(TextureAtlas atlas)
    {
        Columns = atlas.Columns;
        Rows = atlas.Rows;
    }
}
