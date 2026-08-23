using System;
using System.Collections.Generic;
using System.Numerics;
using Factoryzation.Common.Math;
namespace Factoryzation.Common.World;

/// <summary>
/// Defines the collision shape of a block as one or more AABBs in local [0,1] space.
/// </summary>
public abstract class BlockHitbox
{
    /// <summary>
    /// Returns AABBs in local [0,1] space relative to the block position.
    /// </summary>
    public abstract IReadOnlyList<AABB> GetLocalAABBs(ushort variant = 0);

    /// <summary>
    /// Returns AABBs considering neighboring blocks (for branches, roots with connections).
    /// </summary>
    public virtual IReadOnlyList<AABB> GetLocalAABBs(
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz, ushort variant = 0)
        => GetLocalAABBs(variant);

    /// <summary>
    /// Returns wireframe edge endpoints in local [0,1] space for highlight rendering.
    /// Each consecutive pair of Vector3 forms a line segment.
    /// </summary>
    public abstract ReadOnlySpan<Vector3> GetWireframeVertices(ushort variant = 0);

    /// <summary>
    /// Returns wireframe considering neighboring blocks.
    /// </summary>
    public virtual Vector3[] GetWireframeVertices(
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz, ushort variant = 0)
        => (Vector3[])GetWireframeVertices(variant).ToArray();

    protected static Vector3[] BuildWireframeFromAABBs(IReadOnlyList<AABB> aabbs)
    {
        var vertices = new List<Vector3>(aabbs.Count * 24);
        foreach (var aabb in aabbs)
        {
            float x0 = aabb.Min.X, y0 = aabb.Min.Y, z0 = aabb.Min.Z;
            float x1 = aabb.Max.X, y1 = aabb.Max.Y, z1 = aabb.Max.Z;

            vertices.Add(new(x0, y0, z0)); vertices.Add(new(x1, y0, z0));
            vertices.Add(new(x1, y0, z0)); vertices.Add(new(x1, y0, z1));
            vertices.Add(new(x1, y0, z1)); vertices.Add(new(x0, y0, z1));
            vertices.Add(new(x0, y0, z1)); vertices.Add(new(x0, y0, z0));

            vertices.Add(new(x0, y1, z0)); vertices.Add(new(x1, y1, z0));
            vertices.Add(new(x1, y1, z0)); vertices.Add(new(x1, y1, z1));
            vertices.Add(new(x1, y1, z1)); vertices.Add(new(x0, y1, z1));
            vertices.Add(new(x0, y1, z1)); vertices.Add(new(x0, y1, z0));

            vertices.Add(new(x0, y0, z0)); vertices.Add(new(x0, y1, z0));
            vertices.Add(new(x1, y0, z0)); vertices.Add(new(x1, y1, z0));
            vertices.Add(new(x1, y0, z1)); vertices.Add(new(x1, y1, z1));
            vertices.Add(new(x0, y0, z1)); vertices.Add(new(x0, y1, z1));
        }
        return vertices.ToArray();
    }
}

// ────────────────────────────────────────────────────────────────

public sealed class FullBlockHitbox : BlockHitbox
{
    public static readonly FullBlockHitbox Instance = new();

    private static readonly AABB Full = new(Vector3.Zero, Vector3.One);

    private static readonly Vector3[] Wireframe =
    [
        new(0, 0, 0), new(1, 0, 0),
        new(1, 0, 0), new(1, 1, 0),
        new(1, 1, 0), new(0, 1, 0),
        new(0, 1, 0), new(0, 0, 0),

        new(0, 0, 1), new(1, 0, 1),
        new(1, 0, 1), new(1, 1, 1),
        new(1, 1, 1), new(0, 1, 1),
        new(0, 1, 1), new(0, 0, 1),

        new(0, 0, 0), new(0, 0, 1),
        new(1, 0, 0), new(1, 0, 1),
        new(1, 1, 0), new(1, 1, 1),
        new(0, 1, 0), new(0, 1, 1),
    ];

    public override IReadOnlyList<AABB> GetLocalAABBs(ushort variant = 0) => [Full];
    public override ReadOnlySpan<Vector3> GetWireframeVertices(ushort variant = 0) => Wireframe;
}

// ────────────────────────────────────────────────────────────────

public sealed class SlabHitbox : BlockHitbox
{
    public static readonly SlabHitbox Bottom = new(
        new AABB(Vector3.Zero, new Vector3(1, 0.5f, 1)));

    public static readonly SlabHitbox Top = new(
        new AABB(new Vector3(0, 0.5f, 0), Vector3.One));

    private readonly AABB _aabb;

    private static readonly Vector3[] WireframeBottom =
    [
        new(0, 0, 0), new(1, 0, 0),
        new(1, 0, 0), new(1, 0.5f, 0),
        new(1, 0.5f, 0), new(0, 0.5f, 0),
        new(0, 0.5f, 0), new(0, 0, 0),

        new(0, 0, 1), new(1, 0, 1),
        new(1, 0, 1), new(1, 0.5f, 1),
        new(1, 0.5f, 1), new(0, 0.5f, 1),
        new(0, 0.5f, 1), new(0, 0, 1),

        new(0, 0, 0), new(0, 0, 1),
        new(1, 0, 0), new(1, 0, 1),
        new(1, 0.5f, 0), new(1, 0.5f, 1),
        new(0, 0.5f, 0), new(0, 0.5f, 1),
    ];

    private static readonly Vector3[] WireframeTop =
    [
        new(0, 0.5f, 0), new(1, 0.5f, 0),
        new(1, 0.5f, 0), new(1, 1, 0),
        new(1, 1, 0), new(0, 1, 0),
        new(0, 1, 0), new(0, 0.5f, 0),

        new(0, 0.5f, 1), new(1, 0.5f, 1),
        new(1, 0.5f, 1), new(1, 1, 1),
        new(1, 1, 1), new(0, 1, 1),
        new(0, 1, 1), new(0, 0.5f, 1),

        new(0, 0.5f, 0), new(0, 0.5f, 1),
        new(1, 0.5f, 0), new(1, 0.5f, 1),
        new(1, 1, 0), new(1, 1, 1),
        new(0, 1, 0), new(0, 1, 1),
    ];

    private SlabHitbox(AABB aabb) => _aabb = aabb;

    public override IReadOnlyList<AABB> GetLocalAABBs(ushort variant = 0) => [_aabb];
    public override ReadOnlySpan<Vector3> GetWireframeVertices(ushort variant = 0)
        => _aabb.Min.Y < 0.25f ? WireframeBottom : WireframeTop;
}

// ────────────────────────────────────────────────────────────────

public sealed class StairHitbox : BlockHitbox
{
    public static readonly StairHitbox Instance = new();

    private static List<(Vector3 min, Vector3 max)> GetRisers(ushort variant)
    {
        var direction = (StairDirection)(variant & 0x0F);
        bool upsideDown = (variant & 0x10) != 0;
        float riserY = upsideDown ? 0f : 0.5f;

        return direction switch
        {
            StairDirection.North         => [(new(0, riserY, 0.5f), new(1, riserY + 0.5f, 1))],
            StairDirection.South         => [(new(0, riserY, 0), new(1, riserY + 0.5f, 0.5f))],
            StairDirection.East          => [(new(0, riserY, 0), new(0.5f, riserY + 0.5f, 1))],
            StairDirection.West          => [(new(0.5f, riserY, 0), new(1, riserY + 0.5f, 1))],
            StairDirection.NorthEast     => [(new(0.5f, riserY, 0), new(1, riserY + 0.5f, 0.5f))],
            StairDirection.NorthWest     => [(new(0, riserY, 0), new(0.5f, riserY + 0.5f, 0.5f))],
            StairDirection.SouthEast     => [(new(0.5f, riserY, 0.5f), new(1, riserY + 0.5f, 1))],
            StairDirection.SouthWest     => [(new(0, riserY, 0.5f), new(0.5f, riserY + 0.5f, 1))],
            StairDirection.InnerNorthEast => [(new(0, riserY, 0.5f), new(1, riserY + 0.5f, 1)),
                                              (new(0, riserY, 0), new(0.5f, riserY + 0.5f, 1))],
            StairDirection.InnerNorthWest => [(new(0, riserY, 0.5f), new(1, riserY + 0.5f, 1)),
                                              (new(0.5f, riserY, 0), new(1, riserY + 0.5f, 1))],
            StairDirection.InnerSouthEast => [(new(0, riserY, 0), new(1, riserY + 0.5f, 0.5f)),
                                              (new(0, riserY, 0), new(0.5f, riserY + 0.5f, 1))],
            StairDirection.InnerSouthWest => [(new(0, riserY, 0), new(1, riserY + 0.5f, 0.5f)),
                                              (new(0.5f, riserY, 0), new(1, riserY + 0.5f, 1))],
            _ => [(new(0, riserY, 0.5f), new(1, riserY + 0.5f, 1))]
        };
    }

    public override IReadOnlyList<AABB> GetLocalAABBs(ushort variant = 0)
    {
        bool upsideDown = (variant & 0x10) != 0;
        float slabY = upsideDown ? 0.5f : 0f;
        var slab = new AABB(new Vector3(0, slabY, 0), new Vector3(1, slabY + 0.5f, 1));
        var risers = GetRisers(variant);
        var boxes = new List<AABB> { slab };
        foreach (var riser in risers)
            boxes.Add(new AABB(riser.min, riser.max));
        return boxes;
    }

    public override ReadOnlySpan<Vector3> GetWireframeVertices(ushort variant = 0)
    {
        bool upsideDown = (variant & 0x10) != 0;
        float slabY = upsideDown ? 0.5f : 0f;
        var risers = GetRisers(variant);

        var vertsList = new List<Vector3>
        {
            new(0, slabY, 0), new(1, slabY, 0),
            new(1, slabY, 0), new(1, slabY + 0.5f, 0),
            new(1, slabY + 0.5f, 0), new(0, slabY + 0.5f, 0),
            new(0, slabY + 0.5f, 0), new(0, slabY, 0),

            new(0, slabY, 1), new(1, slabY, 1),
            new(1, slabY, 1), new(1, slabY + 0.5f, 1),
            new(1, slabY + 0.5f, 1), new(0, slabY + 0.5f, 1),
            new(0, slabY + 0.5f, 1), new(0, slabY, 1),

            new(0, slabY, 0), new(0, slabY, 1),
            new(1, slabY, 0), new(1, slabY, 1),
            new(1, slabY + 0.5f, 0), new(1, slabY + 0.5f, 1),
            new(0, slabY + 0.5f, 0), new(0, slabY + 0.5f, 1),
        };

        foreach (var riser in risers)
        {
            float riserY = riser.min.Y;
            float riserMaxY = riser.max.Y;

            vertsList.Add(new(riser.min.X, riserY, riser.min.Z));
            vertsList.Add(new(riser.max.X, riserY, riser.min.Z));
            vertsList.Add(new(riser.max.X, riserY, riser.min.Z));
            vertsList.Add(new(riser.max.X, riserMaxY, riser.min.Z));
            vertsList.Add(new(riser.max.X, riserMaxY, riser.min.Z));
            vertsList.Add(new(riser.min.X, riserMaxY, riser.min.Z));
            vertsList.Add(new(riser.min.X, riserMaxY, riser.min.Z));
            vertsList.Add(new(riser.min.X, riserY, riser.min.Z));

            vertsList.Add(new(riser.min.X, riserY, riser.min.Z));
            vertsList.Add(new(riser.min.X, riserY, riser.max.Z));
            vertsList.Add(new(riser.max.X, riserY, riser.min.Z));
            vertsList.Add(new(riser.max.X, riserY, riser.max.Z));
            vertsList.Add(new(riser.max.X, riserMaxY, riser.min.Z));
            vertsList.Add(new(riser.max.X, riserMaxY, riser.max.Z));
            vertsList.Add(new(riser.min.X, riserMaxY, riser.min.Z));
            vertsList.Add(new(riser.min.X, riserMaxY, riser.max.Z));

            vertsList.Add(new(riser.min.X, riserY, riser.max.Z));
            vertsList.Add(new(riser.min.X, riserMaxY, riser.max.Z));
            vertsList.Add(new(riser.max.X, riserY, riser.max.Z));
            vertsList.Add(new(riser.max.X, riserMaxY, riser.max.Z));
        }

        return vertsList.ToArray();
    }
}

// ────────────────────────────────────────────────────────────────

public sealed class HorizontalPlateHitbox : BlockHitbox
{
    public static readonly HorizontalPlateHitbox Instance = new();

    private static readonly AABB BottomAABB = new(Vector3.Zero, new Vector3(1, 0.5f, 1));
    private static readonly AABB TopAABB = new(new Vector3(0, 0.5f, 0), Vector3.One);

    private static readonly Vector3[] WireframeBottom = BuildPlateWireframe(0, 0.5f);
    private static readonly Vector3[] WireframeTop = BuildPlateWireframe(0.5f, 1f);

    public override IReadOnlyList<AABB> GetLocalAABBs(ushort variant = 0)
        => variant == 0 ? [BottomAABB] : [TopAABB];

    public override ReadOnlySpan<Vector3> GetWireframeVertices(ushort variant = 0)
        => variant == 0 ? WireframeBottom : WireframeTop;

    private static Vector3[] BuildPlateWireframe(float yMin, float yMax)
    {
        return
        [
            new(0, yMin, 0), new(1, yMin, 0),
            new(1, yMin, 0), new(1, yMax, 0),
            new(1, yMax, 0), new(0, yMax, 0),
            new(0, yMax, 0), new(0, yMin, 0),

            new(0, yMin, 1), new(1, yMin, 1),
            new(1, yMin, 1), new(1, yMax, 1),
            new(1, yMax, 1), new(0, yMax, 1),
            new(0, yMax, 1), new(0, yMin, 1),

            new(0, yMin, 0), new(0, yMin, 1),
            new(1, yMin, 0), new(1, yMin, 1),
            new(1, yMax, 0), new(1, yMax, 1),
            new(0, yMax, 0), new(0, yMax, 1),
        ];
    }
}

// ────────────────────────────────────────────────────────────────

public sealed class VerticalPlateHitbox : BlockHitbox
{
    public static readonly VerticalPlateHitbox Instance = new();

    private static readonly AABB LeftAABB   = new(Vector3.Zero, new Vector3(0.5f, 1, 1));
    private static readonly AABB RightAABB  = new(new Vector3(0.5f, 0, 0), Vector3.One);
    private static readonly AABB FrontAABB  = new(Vector3.Zero, new Vector3(1, 1, 0.5f));
    private static readonly AABB BackAABB   = new(new Vector3(0, 0, 0.5f), Vector3.One);

    private static readonly Vector3[] WireframeLeft   = BuildVerticalWireframe(0, 0.5f, 0, 1);
    private static readonly Vector3[] WireframeRight  = BuildVerticalWireframe(0.5f, 1, 0, 1);
    private static readonly Vector3[] WireframeFront  = BuildVerticalWireframe(0, 1, 0, 0.5f);
    private static readonly Vector3[] WireframeBack   = BuildVerticalWireframe(0, 1, 0.5f, 1);

    public override IReadOnlyList<AABB> GetLocalAABBs(ushort variant = 0) => variant switch
    {
        1 => [RightAABB],
        2 => [FrontAABB],
        3 => [BackAABB],
        _ => [LeftAABB]
    };

    public override ReadOnlySpan<Vector3> GetWireframeVertices(ushort variant = 0) => variant switch
    {
        1 => WireframeRight,
        2 => WireframeFront,
        3 => WireframeBack,
        _ => WireframeLeft
    };

    private static Vector3[] BuildVerticalWireframe(float xMin, float xMax, float zMin, float zMax)
    {
        return
        [
            new(xMin, 0, zMin), new(xMax, 0, zMin),
            new(xMax, 0, zMin), new(xMax, 1, zMin),
            new(xMax, 1, zMin), new(xMin, 1, zMin),
            new(xMin, 1, zMin), new(xMin, 0, zMin),

            new(xMin, 0, zMax), new(xMax, 0, zMax),
            new(xMax, 0, zMax), new(xMax, 1, zMax),
            new(xMax, 1, zMax), new(xMin, 1, zMax),
            new(xMin, 1, zMax), new(xMin, 0, zMax),

            new(xMin, 0, zMin), new(xMin, 0, zMax),
            new(xMax, 0, zMin), new(xMax, 0, zMax),
            new(xMax, 1, zMin), new(xMax, 1, zMax),
            new(xMin, 1, zMin), new(xMin, 1, zMax),
        ];
    }
}

// ────────────────────────────────────────────────────────────────

public sealed class WireHitbox : BlockHitbox
{
    public static readonly WireHitbox Instance = new();

    private static readonly AABB WireAABB = new(new Vector3(0.375f, 0.375f, 0.375f), new Vector3(0.625f, 0.625f, 0.625f));

    private static readonly Vector3[] Wireframe =
    [
        new(0.375f, 0.375f, 0.375f), new(0.625f, 0.375f, 0.375f),
        new(0.625f, 0.375f, 0.375f), new(0.625f, 0.625f, 0.375f),
        new(0.625f, 0.625f, 0.375f), new(0.375f, 0.625f, 0.375f),
        new(0.375f, 0.625f, 0.375f), new(0.375f, 0.375f, 0.375f),

        new(0.375f, 0.375f, 0.625f), new(0.625f, 0.375f, 0.625f),
        new(0.625f, 0.375f, 0.625f), new(0.625f, 0.625f, 0.625f),
        new(0.625f, 0.625f, 0.625f), new(0.375f, 0.625f, 0.625f),
        new(0.375f, 0.625f, 0.625f), new(0.375f, 0.375f, 0.625f),

        new(0.375f, 0.375f, 0.375f), new(0.375f, 0.375f, 0.625f),
        new(0.625f, 0.375f, 0.375f), new(0.625f, 0.375f, 0.625f),
        new(0.625f, 0.625f, 0.375f), new(0.625f, 0.625f, 0.625f),
        new(0.375f, 0.625f, 0.375f), new(0.375f, 0.625f, 0.625f),
    ];

    public override IReadOnlyList<AABB> GetLocalAABBs(ushort variant = 0) => [WireAABB];
    public override ReadOnlySpan<Vector3> GetWireframeVertices(ushort variant = 0) => Wireframe;

    public override IReadOnlyList<AABB> GetLocalAABBs(
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz, ushort variant = 0)
    {
        const float w = 0.25f;
        const float thickness = 0.25f;
        const float cy = 0.5f;
        float hw = w * 0.5f;
        float hb = thickness * 0.5f;

        bool[] conn = MeshBuilder.GetWireConnections(getWorldBlock, wx, wy, wz);

        float cx = 0.5f - hw;
        float cz = 0.5f - hw;

        var boxes = new List<AABB>();

        boxes.Add(new AABB(
            new Vector3(cx, cy - hb, cz),
            new Vector3(cx + w, cy + hb, cz + w)));

        if (conn[0]) boxes.Add(new AABB(new Vector3(cx + w, cy - hb, cz), new Vector3(1, cy + hb, cz + w)));
        if (conn[1]) boxes.Add(new AABB(new Vector3(0, cy - hb, cz), new Vector3(cx, cy + hb, cz + w)));
        if (conn[2]) boxes.Add(new AABB(new Vector3(cx, cy + hb, cz), new Vector3(cx + w, 1, cz + w)));
        if (conn[3]) boxes.Add(new AABB(new Vector3(cx, 0, cz), new Vector3(cx + w, cy - hb, cz + w)));
        if (conn[4]) boxes.Add(new AABB(new Vector3(cx, cy - hb, cz + w), new Vector3(cx + w, cy + hb, 1)));
        if (conn[5]) boxes.Add(new AABB(new Vector3(cx, cy - hb, 0), new Vector3(cx + w, cy + hb, cz)));

        return boxes;
    }

    public override Vector3[] GetWireframeVertices(
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz, ushort variant = 0)
    {
        var aabbs = GetLocalAABBs(getWorldBlock, wx, wy, wz, variant);
        return BuildWireframeFromAABBs(aabbs);
    }
}

// ────────────────────────────────────────────────────────────────

public sealed class CenteredColumnHitbox : BlockHitbox
{
    private readonly float _size;
    private readonly float _height;
    private readonly AABB _aabb;
    private readonly Vector3[] _wireframe;

    public CenteredColumnHitbox(float size, float height = 1f)
    {
        _size = size;
        _height = height;
        float half = size * 0.5f;
        float ox = 0.5f - half;
        float oz = 0.5f - half;
        _aabb = new AABB(new Vector3(ox, 0, oz), new Vector3(ox + size, height, oz + size));
        _wireframe = BuildColumnWireframe(ox, 0, oz, size, height);
    }

    public override IReadOnlyList<AABB> GetLocalAABBs(ushort variant = 0) => [_aabb];
    public override ReadOnlySpan<Vector3> GetWireframeVertices(ushort variant = 0) => _wireframe;

    private static Vector3[] BuildColumnWireframe(float x0, float y0, float z0, float w, float h)
    {
        float x1 = x0 + w;
        float y1 = y0 + h;
        float z1 = z0 + w;
        return
        [
            new(x0, y0, z0), new(x1, y0, z0),
            new(x1, y0, z0), new(x1, y1, z0),
            new(x1, y1, z0), new(x0, y1, z0),
            new(x0, y1, z0), new(x0, y0, z0),

            new(x0, y0, z1), new(x1, y0, z1),
            new(x1, y0, z1), new(x1, y1, z1),
            new(x1, y1, z1), new(x0, y1, z1),
            new(x0, y1, z1), new(x0, y0, z1),

            new(x0, y0, z0), new(x0, y0, z1),
            new(x1, y0, z0), new(x1, y0, z1),
            new(x1, y1, z0), new(x1, y1, z1),
            new(x0, y1, z0), new(x0, y1, z1),
        ];
    }
}

// ────────────────────────────────────────────────────────────────

public sealed class BranchHitbox : BlockHitbox
{
    public static readonly BranchHitbox Instance = new();

    private static readonly Vector3[] Wireframe =
    [
        new(0.25f, 0, 0.25f), new(0.75f, 0, 0.25f),
        new(0.75f, 0, 0.25f), new(0.75f, 0.5f, 0.25f),
        new(0.75f, 0.5f, 0.25f), new(0.25f, 0.5f, 0.25f),
        new(0.25f, 0.5f, 0.25f), new(0.25f, 0, 0.25f),
        new(0.25f, 0, 0.75f), new(0.75f, 0, 0.75f),
        new(0.75f, 0, 0.75f), new(0.75f, 0.5f, 0.75f),
        new(0.75f, 0.5f, 0.75f), new(0.25f, 0.5f, 0.75f),
        new(0.25f, 0.5f, 0.75f), new(0.25f, 0, 0.75f),
        new(0.25f, 0, 0.25f), new(0.25f, 0, 0.75f),
        new(0.75f, 0, 0.25f), new(0.75f, 0, 0.75f),
        new(0.75f, 0.5f, 0.25f), new(0.75f, 0.5f, 0.75f),
        new(0.25f, 0.5f, 0.25f), new(0.25f, 0.5f, 0.75f),
    ];

    public override IReadOnlyList<AABB> GetLocalAABBs(ushort variant = 0) => [];

    public override ReadOnlySpan<Vector3> GetWireframeVertices(ushort variant = 0) => Wireframe;

    public override IReadOnlyList<AABB> GetLocalAABBs(
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz, ushort variant = 0)
    {
        BlockId self = getWorldBlock(wx, wy, wz);
        float blockSize = BlockRegistry.GetSize(self);
        bool[] conn = MeshBuilder.GetBranchConnections(getWorldBlock, wx, wy, wz);

        float hw = blockSize * 0.5f;
        ChunkMesher.GetBranchOffset(wx, wy, wz, blockSize, out float extraOffX, out float extraOffZ);
        float cx = 0.5f - hw + extraOffX;
        float cz = 0.5f - hw + extraOffZ;

        var boxes = new List<AABB>();

        boxes.Add(new AABB(
            new Vector3(cx, 0, cz),
            new Vector3(cx + blockSize, blockSize, cz + blockSize)));

        if (conn[0]) boxes.Add(new AABB(new Vector3(cx + blockSize, 0, cz), new Vector3(1, blockSize, cz + blockSize)));
        if (conn[1]) boxes.Add(new AABB(new Vector3(0, 0, cz), new Vector3(cx, blockSize, cz + blockSize)));
        if (conn[2]) boxes.Add(new AABB(new Vector3(cx, blockSize, cz), new Vector3(cx + blockSize, 1, cz + blockSize)));
        if (conn[3]) boxes.Add(new AABB(new Vector3(cx, 0, cz), new Vector3(cx + blockSize, 0, cz + blockSize)));
        if (conn[4]) boxes.Add(new AABB(new Vector3(cx, 0, cz + blockSize), new Vector3(cx + blockSize, blockSize, 1)));
        if (conn[5]) boxes.Add(new AABB(new Vector3(cx, 0, 0), new Vector3(cx + blockSize, blockSize, cz)));

        return boxes;
    }

    public override Vector3[] GetWireframeVertices(
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz, ushort variant = 0)
    {
        var aabbs = GetLocalAABBs(getWorldBlock, wx, wy, wz, variant);
        return BuildWireframeFromAABBs(aabbs);
    }
}

// ────────────────────────────────────────────────────────────────

public sealed class RootHitbox : BlockHitbox
{
    public static readonly RootHitbox Instance = new();

    private static readonly Vector3[] Wireframe =
    [
        new(0.25f, 0, 0.25f), new(0.75f, 0, 0.25f),
        new(0.75f, 0, 0.25f), new(0.75f, 0.5f, 0.25f),
        new(0.75f, 0.5f, 0.25f), new(0.25f, 0.5f, 0.25f),
        new(0.25f, 0.5f, 0.25f), new(0.25f, 0, 0.25f),
        new(0.25f, 0, 0.75f), new(0.75f, 0, 0.75f),
        new(0.75f, 0, 0.75f), new(0.75f, 0.5f, 0.75f),
        new(0.75f, 0.5f, 0.75f), new(0.25f, 0.5f, 0.75f),
        new(0.25f, 0.5f, 0.75f), new(0.25f, 0, 0.75f),
        new(0.25f, 0, 0.25f), new(0.25f, 0, 0.75f),
        new(0.75f, 0, 0.25f), new(0.75f, 0, 0.75f),
        new(0.75f, 0.5f, 0.25f), new(0.75f, 0.5f, 0.75f),
        new(0.25f, 0.5f, 0.25f), new(0.25f, 0.5f, 0.75f),
    ];

    public override IReadOnlyList<AABB> GetLocalAABBs(ushort variant = 0) => [];

    public override ReadOnlySpan<Vector3> GetWireframeVertices(ushort variant = 0) => Wireframe;

    public override IReadOnlyList<AABB> GetLocalAABBs(
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz, ushort variant = 0)
    {
        BlockId self = getWorldBlock(wx, wy, wz);
        float blockSize = BlockRegistry.GetSize(self);
        bool[] conn = MeshBuilder.GetBranchConnections(getWorldBlock, wx, wy, wz);

        float offsetX = 0.5f - blockSize * 0.5f;
        float offsetZ = 0.5f - blockSize * 0.5f;

        if (conn[0]) offsetX = 0;
        else if (conn[1]) offsetX = 1.0f - blockSize;
        if (conn[4]) offsetZ = 0;
        else if (conn[5]) offsetZ = 1.0f - blockSize;

        if (conn[3])
        {
            BlockId below = getWorldBlock(wx, wy - 1, wz);
            if (BlockClassifier.IsRoot(below))
            {
                float belowSize = BlockRegistry.GetSize(below);
                float belowHW = belowSize * 0.5f;
                float belowOffsetX = 0.5f - belowHW;
                float belowOffsetZ = 0.5f - belowHW;

                bool[] belowConn =
                [
                    BlockClassifier.IsRootLike(getWorldBlock(wx + 1, wy - 1, wz)),
                    BlockClassifier.IsRootLike(getWorldBlock(wx - 1, wy - 1, wz)),
                    BlockClassifier.IsRootLike(getWorldBlock(wx, wy, wz)),
                    BlockClassifier.IsRootLike(getWorldBlock(wx, wy - 2, wz)),
                    BlockClassifier.IsRootLike(getWorldBlock(wx, wy - 1, wz + 1)),
                    BlockClassifier.IsRootLike(getWorldBlock(wx, wy - 1, wz - 1))
                ];

                if (belowConn[0]) belowOffsetX = 0;
                else if (belowConn[1]) belowOffsetX = 1.0f - belowSize;
                if (belowConn[4]) belowOffsetZ = 0;
                else if (belowConn[5]) belowOffsetZ = 1.0f - belowSize;

                offsetX = belowOffsetX;
                offsetZ = belowOffsetZ;
            }
        }

        ChunkMesher.GetBranchOffset(wx, wy, wz, blockSize, out float extraOffX, out float extraOffZ);
        float cx = System.Math.Clamp(offsetX + extraOffX, 0f, 1.0f - blockSize);
        float cz = System.Math.Clamp(offsetZ + extraOffZ, 0f, 1.0f - blockSize);

        var boxes = new List<AABB>();

        boxes.Add(new AABB(
            new Vector3(cx, 0, cz),
            new Vector3(cx + blockSize, blockSize, cz + blockSize)));

        if (conn[0]) boxes.Add(new AABB(new Vector3(cx + blockSize, 0, cz), new Vector3(1, blockSize, cz + blockSize)));
        if (conn[1]) boxes.Add(new AABB(new Vector3(0, 0, cz), new Vector3(cx, blockSize, cz + blockSize)));
        if (conn[2]) boxes.Add(new AABB(new Vector3(cx, blockSize, cz), new Vector3(cx + blockSize, 1, cz + blockSize)));
        if (conn[3]) boxes.Add(new AABB(new Vector3(cx, 0, cz), new Vector3(cx + blockSize, 0, cz + blockSize)));
        if (conn[4]) boxes.Add(new AABB(new Vector3(cx, 0, cz + blockSize), new Vector3(cx + blockSize, blockSize, 1)));
        if (conn[5]) boxes.Add(new AABB(new Vector3(cx, 0, 0), new Vector3(cx + blockSize, blockSize, cz)));

        return boxes;
    }

    public override Vector3[] GetWireframeVertices(
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz, ushort variant = 0)
    {
        var aabbs = GetLocalAABBs(getWorldBlock, wx, wy, wz, variant);
        return BuildWireframeFromAABBs(aabbs);
    }
}

// ────────────────────────────────────────────────────────────────

public sealed class DoorHitbox : BlockHitbox
{
    public static readonly DoorHitbox Instance = new();

    private const float T = 0.25f;
    private const float H = 0f;

    private static readonly AABB ClosedXAABB = new(new Vector3(0, 0, H), new Vector3(1, 1, H + T));
    private static readonly AABB ClosedZAABB = new(new Vector3(H, 0, 0), new Vector3(H + T, 1, 1));
    private static readonly AABB OpenXAABB = ClosedZAABB;
    private static readonly AABB OpenZAABB = ClosedXAABB;

    private static readonly Vector3[] WireframeClosedX = BuildDoorWireframe(0, 1, H, H + T);
    private static readonly Vector3[] WireframeClosedZ = BuildDoorWireframe(H, H + T, 0, 1);
    private static readonly Vector3[] WireframeOpenX = WireframeClosedZ;
    private static readonly Vector3[] WireframeOpenZ = WireframeClosedX;

    public override IReadOnlyList<AABB> GetLocalAABBs(ushort variant = 0)
    {
        bool xAxis = (variant & 1) == 0;
        bool open = (variant & 2) != 0;
        bool effectiveXAxis = xAxis != open;
        return effectiveXAxis ? [ClosedXAABB] : [ClosedZAABB];
    }

    public override ReadOnlySpan<Vector3> GetWireframeVertices(ushort variant = 0)
    {
        bool xAxis = (variant & 1) == 0;
        bool open = (variant & 2) != 0;
        bool effectiveXAxis = xAxis != open;
        return effectiveXAxis ? WireframeClosedX : WireframeClosedZ;
    }

    private static Vector3[] BuildDoorWireframe(float xMin, float xMax, float zMin, float zMax)
    {
        return
        [
            new(xMin, 0, zMin), new(xMax, 0, zMin),
            new(xMax, 0, zMin), new(xMax, 1, zMin),
            new(xMax, 1, zMin), new(xMin, 1, zMin),
            new(xMin, 1, zMin), new(xMin, 0, zMin),

            new(xMin, 0, zMax), new(xMax, 0, zMax),
            new(xMax, 0, zMax), new(xMax, 1, zMax),
            new(xMax, 1, zMax), new(xMin, 1, zMax),
            new(xMin, 1, zMax), new(xMin, 0, zMax),

            new(xMin, 0, zMin), new(xMin, 0, zMax),
            new(xMax, 0, zMin), new(xMax, 0, zMax),
            new(xMax, 1, zMin), new(xMax, 1, zMax),
            new(xMin, 1, zMin), new(xMin, 1, zMax),
        ];
    }
}

// ────────────────────────────────────────────────────────────────

public sealed class RockHitbox : BlockHitbox
{
    public static readonly RockHitbox Instance = new();

    private static readonly Vector3[] Wireframe =
    [
        new(0.25f, 0, 0.25f), new(0.75f, 0, 0.25f),
        new(0.75f, 0, 0.25f), new(0.75f, 0.5f, 0.25f),
        new(0.75f, 0.5f, 0.25f), new(0.25f, 0.5f, 0.25f),
        new(0.25f, 0.5f, 0.25f), new(0.25f, 0, 0.25f),
        new(0.25f, 0, 0.75f), new(0.75f, 0, 0.75f),
        new(0.75f, 0, 0.75f), new(0.75f, 0.5f, 0.75f),
        new(0.75f, 0.5f, 0.75f), new(0.25f, 0.5f, 0.75f),
        new(0.25f, 0.5f, 0.75f), new(0.25f, 0, 0.75f),
        new(0.25f, 0, 0.25f), new(0.25f, 0, 0.75f),
        new(0.75f, 0, 0.25f), new(0.75f, 0, 0.75f),
        new(0.75f, 0.5f, 0.25f), new(0.75f, 0.5f, 0.75f),
        new(0.25f, 0.5f, 0.25f), new(0.25f, 0.5f, 0.75f),
    ];

    public override IReadOnlyList<AABB> GetLocalAABBs(ushort variant = 0) => [];

    public override ReadOnlySpan<Vector3> GetWireframeVertices(ushort variant = 0) => Wireframe;

    public override IReadOnlyList<AABB> GetLocalAABBs(
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz, ushort variant = 0)
    {
        BlockId self = getWorldBlock(wx, wy, wz);
        float blockSize = BlockRegistry.GetSize(self);

        ChunkMesher.GetRockOffset(wx, wy, wz, blockSize,
            out float offsetX, out float offsetZ, out float sizeX, out float sizeY, out float sizeZ);
        float cx = System.Math.Clamp(0.5f - sizeX * 0.5f + offsetX, 0f, 1.0f - sizeX);
        float cz = System.Math.Clamp(0.5f - sizeZ * 0.5f + offsetZ, 0f, 1.0f - sizeZ);

        return [new AABB(
            new Vector3(cx, 0, cz),
            new Vector3(cx + sizeX, sizeY, cz + sizeZ))];
    }

    public override Vector3[] GetWireframeVertices(
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz, ushort variant = 0)
    {
        var aabbs = GetLocalAABBs(getWorldBlock, wx, wy, wz, variant);
        return BuildWireframeFromAABBs(aabbs);
    }
}

// ────────────────────────────────────────────────────────────────

