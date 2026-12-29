using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Factoryzation.Client.Models;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

[StructLayout(LayoutKind.Sequential)]
public struct BbVertex
{
    public Vector3 Position;
    public Vector3 Normal;
    public Vector2 Uv;

    public const uint Stride = 32;

    public BbVertex(Vector3 position, Vector3 normal, Vector2 uv)
    {
        Position = position;
        Normal = normal;
        Uv = uv;
    }
}

public sealed class BbMeshBuilder : IMeshBuilder, IDisposable
{
    private const float Scale = 1f / 16f;

    public BbVertex[] Vertices { get; private set; } = [];
    public uint[] Indices { get; private set; } = [];
    public int VertexCount => Vertices.Length;
    public int IndexCount => Indices.Length;

    internal BbVertex[] BaseVertices { get; private set; } = [];
    internal int[] ElementVertexRanges { get; private set; } = [];

    public void Build(BbModelData model)
    {
        var vertices = new List<BbVertex>();
        var indices = new List<uint>();
        uint vertexOffset = 0;

        int texW = model.TextureWidth > 0 ? model.TextureWidth : 64;
        int texH = model.TextureHeight > 0 ? model.TextureHeight : 64;

        var elemRanges = new List<int>();

        foreach (var elem in model.Elements)
        {
            Vector3 parentOriginBB = Vector3.Zero;
            if (!string.IsNullOrEmpty(elem.ParentBoneUuid))
            {
                foreach (var bone in model.Bones)
                {
                    if (bone.Uuid == elem.ParentBoneUuid)
                    {
                        parentOriginBB = bone.Origin;
                        break;
                    }
                }
            }

            var localElem = new BbElement
            {
                Uuid = elem.Uuid,
                Name = elem.Name,
                From = elem.From - parentOriginBB,
                To = elem.To - parentOriginBB,
                Origin = elem.Origin - parentOriginBB,
                Rotation = elem.Rotation,
                Inflate = elem.Inflate,
                ParentBoneUuid = elem.ParentBoneUuid,
                RootGroupUuid = elem.RootGroupUuid,
                Faces = elem.Faces
            };

            int startVertex = vertices.Count;
            BuildCube(localElem, vertices, indices, ref vertexOffset, texW, texH);
            elemRanges.Add(startVertex);
        }

        Vertices = vertices.ToArray();
        Indices = indices.ToArray();
        BaseVertices = (BbVertex[])Vertices.Clone();
        ElementVertexRanges = elemRanges.ToArray();
    }

    private static void BuildCube(BbElement elem, List<BbVertex> vertices, List<uint> indices,
        ref uint vertexOffset, int texW, int texH)
    {
        Vector3 from = elem.From * Scale;
        Vector3 to = elem.To * Scale;
        float inflate = elem.Inflate * Scale;

        from -= new Vector3(inflate, inflate, inflate);
        to += new Vector3(inflate, inflate, inflate);

        Vector3 size = to - from;
        if (size.X <= 0 || size.Y <= 0 || size.Z <= 0) return;

        Vector3 elemOrigin = elem.Origin * Scale;
        Matrix4x4 elemRotMatrix = Matrix4x4.Identity;
        bool hasElemRotation = elem.Rotation != Vector3.Zero;
        if (hasElemRotation)
        {
            elemRotMatrix = BbMathHelper.CreateFromEulerDegrees(elem.Rotation);
        }

        float fx = from.X, fy = from.Y, fz = from.Z;
        float tx = to.X, ty = to.Y, tz = to.Z;

        AddFace(vertices, indices, ref vertexOffset, texW, texH,
            elem.Faces.North, new Vector3(0, 0, -1),
            new Vector3(fx, ty, fz), new Vector3(tx, ty, fz),
            new Vector3(tx, fy, fz), new Vector3(fx, fy, fz),
            elemRotMatrix, elemOrigin, hasElemRotation);

        AddFace(vertices, indices, ref vertexOffset, texW, texH,
            elem.Faces.South, new Vector3(0, 0, 1),
            new Vector3(tx, ty, tz), new Vector3(fx, ty, tz),
            new Vector3(fx, fy, tz), new Vector3(tx, fy, tz),
            elemRotMatrix, elemOrigin, hasElemRotation);

        AddFace(vertices, indices, ref vertexOffset, texW, texH,
            elem.Faces.East, new Vector3(1, 0, 0),
            new Vector3(tx, ty, tz), new Vector3(tx, ty, fz),
            new Vector3(tx, fy, fz), new Vector3(tx, fy, tz),
            elemRotMatrix, elemOrigin, hasElemRotation);

        AddFace(vertices, indices, ref vertexOffset, texW, texH,
            elem.Faces.West, new Vector3(-1, 0, 0),
            new Vector3(fx, ty, fz), new Vector3(fx, ty, tz),
            new Vector3(fx, fy, tz), new Vector3(fx, fy, fz),
            elemRotMatrix, elemOrigin, hasElemRotation);

        AddFace(vertices, indices, ref vertexOffset, texW, texH,
            elem.Faces.Up, new Vector3(0, 1, 0),
            new Vector3(fx, ty, fz), new Vector3(tx, ty, fz),
            new Vector3(tx, ty, tz), new Vector3(fx, ty, tz),
            elemRotMatrix, elemOrigin, hasElemRotation);

        AddFace(vertices, indices, ref vertexOffset, texW, texH,
            elem.Faces.Down, new Vector3(0, -1, 0),
            new Vector3(fx, fy, tz), new Vector3(tx, fy, tz),
            new Vector3(tx, fy, fz), new Vector3(fx, fy, fz),
            elemRotMatrix, elemOrigin, hasElemRotation);
    }

    private static Vector3 RotateVertex(Vector3 pos, Matrix4x4 rotMatrix, Vector3 origin)
    {
        Vector3 p = pos - origin;
        p = Vector3.Transform(p, rotMatrix);
        return p + origin;
    }

    private static void AddFace(
        List<BbVertex> vertices, List<uint> indices, ref uint vertexOffset,
        int texW, int texH,
        BbFace face, Vector3 normal,
        Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3,
        Matrix4x4 elemRotMatrix, Vector3 elemOrigin, bool hasElemRotation)
    {
        float u0 = face.Uv[0] / texW;
        float v0 = face.Uv[1] / texH;
        float u1 = face.Uv[2] / texW;
        float v1 = face.Uv[3] / texH;

        if (u0 == u1 || v0 == v1) return;

        if (hasElemRotation)
        {
            p0 = RotateVertex(p0, elemRotMatrix, elemOrigin);
            p1 = RotateVertex(p1, elemRotMatrix, elemOrigin);
            p2 = RotateVertex(p2, elemRotMatrix, elemOrigin);
            p3 = RotateVertex(p3, elemRotMatrix, elemOrigin);
            normal = Vector3.Normalize(Vector3.TransformNormal(normal, elemRotMatrix));
        }

        uint v = vertexOffset;

        vertices.Add(new BbVertex(p0, normal, new Vector2(u0, v0)));
        vertices.Add(new BbVertex(p1, normal, new Vector2(u1, v0)));
        vertices.Add(new BbVertex(p2, normal, new Vector2(u1, v1)));
        vertices.Add(new BbVertex(p0, normal, new Vector2(u0, v0)));
        vertices.Add(new BbVertex(p2, normal, new Vector2(u1, v1)));
        vertices.Add(new BbVertex(p3, normal, new Vector2(u0, v1)));

        indices.Add(v);
        indices.Add(v + 1);
        indices.Add(v + 2);
        indices.Add(v + 3);
        indices.Add(v + 4);
        indices.Add(v + 5);

        vertexOffset += 6;
    }

    public void Dispose()
    {
        Vertices = [];
        Indices = [];
    }
}
