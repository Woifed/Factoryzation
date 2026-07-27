using System.Numerics;
using Factoryzation.Core.Engine;

namespace Factoryzation.Core.World.Blocks;

public sealed class Grass : BlockDefinition
{
    private const float GrassSaturation = 1.0f;
    private static readonly Vector3 BaseColor = new(1.0f, 0.776f, 0.451f);
    private static readonly Vector3 SaturatedColor = Saturate(BaseColor, GrassSaturation);

    private static Vector3 Saturate(Vector3 color, float factor)
    {
        float gray = (color.X + color.Y + color.Z) / 3f;
        return new Vector3(
            gray + (color.X - gray) * factor,
            gray + (color.Y - gray) * factor,
            gray + (color.Z - gray) * factor);
    }

    public override BlockData Data => new(BlockId.Grass, "Grass", true, false, 0.9f, SaturatedColor, AtlasConfig.GrassTopTex, AtlasConfig.GrassSideTex, AtlasConfig.DirtTex);
    public override BlockMeshStrategy? MeshStrategy => GrassMeshStrategy.Instance;
}
