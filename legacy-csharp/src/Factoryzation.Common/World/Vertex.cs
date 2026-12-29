using System.Numerics;

namespace Factoryzation.Common.World;

public struct Vertex
{
    public Vector3 Position;
    public Vector3 Normal;
    public Vector3 Color;
    public float AO;
    public Vector2 UV;
    public Vector2 UV2;

    public const uint Stride = 56;

    public Vertex(Vector3 pos, Vector3 normal, Vector3 color, float ao, Vector2 uv, Vector2 uv2 = default)
    {
        Position = pos;
        Normal = normal;
        Color = color;
        AO = ao;
        UV = uv;
        UV2 = uv2;
    }

    public override int GetHashCode()
    {
        unchecked
        {
            int hash = 17;
            hash = hash * 31 + Position.GetHashCode();
            hash = hash * 31 + Normal.GetHashCode();
            hash = hash * 31 + Color.GetHashCode();
            hash = hash * 31 + AO.GetHashCode();
            hash = hash * 31 + UV.GetHashCode();
            hash = hash * 31 + UV2.GetHashCode();
            return hash;
        }
    }

    public override bool Equals(object? obj)
        => obj is Vertex other &&
           Position == other.Position &&
           Normal == other.Normal &&
           Color == other.Color &&
           System.MathF.Abs(AO - other.AO) < 0.0001f &&
           UV == other.UV &&
           UV2 == other.UV2;
}

public struct ChunkMeshData
{
    public Vertex[] Vertices;
    public uint[] Indices;
    public int VertexCount;
    public int IndexCount;
    public int LodLevel;

    public bool IsValid => VertexCount > 0;
}
