using System;
using System.Collections.Generic;
using System.Numerics;

using Factoryzation.Common;

using Factoryzation.Common.Items;

using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Strategies;

public class DoorMeshStrategy : BlockMeshStrategy
{
    private const float Thickness = 0.25f;

    public override void GenerateMesh(
        List<Vertex> verts, List<uint> inds,
        Vector3 worldPos, BlockId blockId,
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz,
        Vector3 color, float ao, Vector4[] uvRects,
        ushort variant = 0,
        HashSet<(int X, int Y, int Z)>? exposedLogTops = null)
    {
        Vector4 uvRect = uvRects[0];
        bool xAxis = (variant & 1) == 0;
        bool open = (variant & 2) != 0;
        bool effectiveXAxis = xAxis != open;

        Vector3 origin;
        Vector3 size;

        if (effectiveXAxis)
        {
            origin = new(0, 0, 0);
            size = new(1, 1, Thickness);
        }
        else
        {
            origin = new(0, 0, 0);
            size = new(Thickness, 1, 1);
        }

        Faces faces = Faces.All;

        float uMin = uvRect.X, vMin = uvRect.Y;
        float uMax = uvRect.Z, vMax = uvRect.W;

        Vector4 edgeUV = MeshBuilder.GetUVRect(10);
        Vector4 edgeXFace = ScaleUV(edgeUV, size.Z, size.Y);
        Vector4 edgeYFace = ScaleUV(edgeUV, size.X, size.Z);
        Vector4 edgeZFace = ScaleUV(edgeUV, size.X, size.Y);

        Vector3 o = worldPos + origin;

        if (faces.HasFlag(Faces.Right))
        {
            if (!effectiveXAxis)
                AddQuad(verts, inds,
                    o + new Vector3(size.X, 0, 0), o + new Vector3(size.X, size.Y, 0),
                    o + new Vector3(size.X, size.Y, size.Z), o + new Vector3(size.X, 0, size.Z),
                    new Vector3(1, 0, 0), color, ao, uMin, vMin, uMax, vMax);
            else
                AddQuad(verts, inds,
                    o + new Vector3(size.X, 0, 0), o + new Vector3(size.X, size.Y, 0),
                    o + new Vector3(size.X, size.Y, size.Z), o + new Vector3(size.X, 0, size.Z),
                    new Vector3(1, 0, 0), color, ao, edgeXFace.X, edgeXFace.Y, edgeXFace.Z, edgeXFace.W);
        }

        if (faces.HasFlag(Faces.Left))
        {
            if (!effectiveXAxis)
                AddQuad(verts, inds,
                    o + new Vector3(0, 0, size.Z), o + new Vector3(0, size.Y, size.Z),
                    o + new Vector3(0, size.Y, 0), o + new Vector3(0, 0, 0),
                    new Vector3(-1, 0, 0), color, ao, uMin, vMin, uMax, vMax);
            else
                AddQuad(verts, inds,
                    o + new Vector3(0, 0, size.Z), o + new Vector3(0, size.Y, size.Z),
                    o + new Vector3(0, size.Y, 0), o + new Vector3(0, 0, 0),
                    new Vector3(-1, 0, 0), color, ao, edgeXFace.X, edgeXFace.Y, edgeXFace.Z, edgeXFace.W);
        }

        if (faces.HasFlag(Faces.Top))
            AddQuad(verts, inds,
                o + new Vector3(0, size.Y, 0), o + new Vector3(0, size.Y, size.Z),
                o + new Vector3(size.X, size.Y, size.Z), o + new Vector3(size.X, size.Y, 0),
                new Vector3(0, 1, 0), color, ao, edgeYFace.X, edgeYFace.Y, edgeYFace.Z, edgeYFace.W);

        if (faces.HasFlag(Faces.Bottom))
            AddQuad(verts, inds,
                o + new Vector3(0, 0, size.Z), o + new Vector3(0, 0, 0),
                o + new Vector3(size.X, 0, 0), o + new Vector3(size.X, 0, size.Z),
                new Vector3(0, -1, 0), color, ao, edgeYFace.X, edgeYFace.Y, edgeYFace.Z, edgeYFace.W);

        if (faces.HasFlag(Faces.Front))
        {
            if (effectiveXAxis)
                AddQuad(verts, inds,
                    o + new Vector3(size.X, 0, size.Z), o + new Vector3(size.X, size.Y, size.Z),
                    o + new Vector3(0, size.Y, size.Z), o + new Vector3(0, 0, size.Z),
                    new Vector3(0, 0, 1), color, ao, uMin, vMin, uMax, vMax);
            else
                AddQuad(verts, inds,
                    o + new Vector3(size.X, 0, size.Z), o + new Vector3(size.X, size.Y, size.Z),
                    o + new Vector3(0, size.Y, size.Z), o + new Vector3(0, 0, size.Z),
                    new Vector3(0, 0, 1), color, ao, edgeZFace.X, edgeZFace.Y, edgeZFace.Z, edgeZFace.W);
        }

        if (faces.HasFlag(Faces.Back))
        {
            if (effectiveXAxis)
                AddQuad(verts, inds,
                    o + new Vector3(0, 0, 0), o + new Vector3(0, size.Y, 0),
                    o + new Vector3(size.X, size.Y, 0), o + new Vector3(size.X, 0, 0),
                    new Vector3(0, 0, -1), color, ao, uMin, vMin, uMax, vMax);
            else
                AddQuad(verts, inds,
                    o + new Vector3(0, 0, 0), o + new Vector3(0, size.Y, 0),
                    o + new Vector3(size.X, size.Y, 0), o + new Vector3(size.X, 0, 0),
                    new Vector3(0, 0, -1), color, ao, edgeZFace.X, edgeZFace.Y, edgeZFace.Z, edgeZFace.W);
        }
    }

    private static void AddQuad(
        List<Vertex> verts, List<uint> inds,
        Vector3 v0, Vector3 v1, Vector3 v2, Vector3 v3,
        Vector3 normal, Vector3 color, float ao,
        float uMin, float vMin, float uMax, float vMax)
    {
        uint b = (uint)verts.Count;
        verts.Add(new Vertex(v0, normal, color, ao, new Vector2(uMin, vMax)));
        verts.Add(new Vertex(v1, normal, color, ao, new Vector2(uMin, vMin)));
        verts.Add(new Vertex(v2, normal, color, ao, new Vector2(uMax, vMin)));
        verts.Add(new Vertex(v3, normal, color, ao, new Vector2(uMax, vMax)));
        inds.Add(b); inds.Add(b + 1); inds.Add(b + 3);
        inds.Add(b + 1); inds.Add(b + 2); inds.Add(b + 3);
    }

    private static Vector4 ScaleUV(Vector4 uv, float uScale, float vScale)
    {
        float uRange = uv.Z - uv.X;
        float vRange = uv.W - uv.Y;
        return new Vector4(uv.X, uv.W - vRange * vScale, uv.X + uRange * uScale, uv.W);
    }
}
