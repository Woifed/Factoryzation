using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Factoryzation.Core.Models;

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

public struct ElementBoneBinding
{
    public int StartVertex;
    public int VertexCount;
    public string BoneUuid;

    public ElementBoneBinding(int startVertex, int vertexCount, string boneUuid)
    {
        StartVertex = startVertex;
        VertexCount = vertexCount;
        BoneUuid = boneUuid;
    }
}

public sealed class BbModelMesh : IDisposable
{
    private const float Scale = 1f / 16f;

    public BbVertex[] Vertices { get; private set; } = [];
    public BbVertex[] BaseVertices { get; private set; } = [];
    public uint[] Indices { get; private set; } = [];
    public ElementBoneBinding[] Bindings { get; private set; } = [];
    public int VertexCount => Vertices.Length;
    public int IndexCount => Indices.Length;

    public uint Vbo { get; set; }
    public uint Ibo { get; set; }
    public uint Vao { get; set; }
    public bool IsUploaded { get; set; }

    public void Build(BbModelData model)
    {
        var vertices = new List<BbVertex>();
        var indices = new List<uint>();
        var bindings = new List<ElementBoneBinding>();
        uint vertexOffset = 0;

        int texW = model.TextureWidth > 0 ? model.TextureWidth : 64;
        int texH = model.TextureHeight > 0 ? model.TextureHeight : 64;

        var boneMap = new Dictionary<string, BbBone>();
        foreach (var bone in model.Bones)
            boneMap[bone.Uuid] = bone;

        var elemStarts = new List<int>();

        foreach (var elem in model.Elements)
        {
            elemStarts.Add(vertices.Count);
            BuildCube(elem, vertices, indices, ref vertexOffset, texW, texH);
            int vertexCount = vertices.Count - elemStarts[^1];

            if (vertexCount > 0 && !string.IsNullOrEmpty(elem.ParentBoneUuid))
                bindings.Add(new ElementBoneBinding(elemStarts[^1], vertexCount, elem.ParentBoneUuid));
        }

        ConvertBlockbenchToOpenGL(vertices);

        BaseVertices = vertices.ToArray();

        for (int i = 0; i < model.Elements.Length; i++)
        {
            ApplyBoneHierarchyRotation(model.Elements[i], vertices, elemStarts[i], boneMap);
        }

        Vertices = vertices.ToArray();
        Indices = indices.ToArray();
        Bindings = bindings.ToArray();
    }

    public void ApplyBoneTransforms(Dictionary<string, Matrix4x4> boneTransforms, Span<BbVertex> destination)
    {
        BaseVertices.AsSpan().CopyTo(destination);

        foreach (var binding in Bindings)
        {
            if (!boneTransforms.TryGetValue(binding.BoneUuid, out var boneMatrix))
                continue;

            Matrix4x4 normalMatrix = Matrix4x4.Identity;
            if (Matrix4x4.Invert(boneMatrix, out var inverted))
                normalMatrix = Matrix4x4.Transpose(inverted);

            for (int i = binding.StartVertex; i < binding.StartVertex + binding.VertexCount; i++)
            {
                ref var v = ref destination[i];
                v.Position = Vector3.Transform(v.Position, boneMatrix);
                v.Normal = Vector3.Normalize(Vector3.TransformNormal(v.Normal, normalMatrix));
            }
        }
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

    private static void ApplyBoneHierarchyRotation(BbElement elem, List<BbVertex> vertices, int startVertex, Dictionary<string, BbBone> boneMap)
    {
        string? currentUuid = elem.ParentBoneUuid;
        var transforms = new List<(Matrix4x4 Matrix, Vector3 Origin)>();

        while (!string.IsNullOrEmpty(currentUuid) && boneMap.TryGetValue(currentUuid, out var bone))
        {
            if (bone.Rotation != Vector3.Zero)
            {
                Vector3 boneOrigin = bone.Origin * Scale;
                Matrix4x4 rotMatrix = BbMathHelper.CreateFromEulerDegrees(bone.Rotation);
                transforms.Add((rotMatrix, boneOrigin));
            }
            currentUuid = bone.ParentUuid;
        }

        Matrix4x4 combined = Matrix4x4.Identity;
        for (int t = 0; t < transforms.Count; t++)
        {
            var (rotMatrix, origin) = transforms[t];
            Matrix4x4 pivot = Matrix4x4.CreateTranslation(-origin) * rotMatrix * Matrix4x4.CreateTranslation(origin);
            combined = combined * pivot;
        }

        for (int i = startVertex; i < vertices.Count; i++)
        {
            var v = vertices[i];
            v.Position = Vector3.Transform(v.Position, combined);
            v.Normal = Vector3.Normalize(Vector3.TransformNormal(v.Normal, combined));
            vertices[i] = v;
        }
    }

    private static void ConvertBlockbenchToOpenGL(List<BbVertex> vertices)
    {
        // Blockbench and OpenGL use the same coordinate system (right-handed, X-right, Y-up, Z-towards-viewer).
        // No coordinate conversion is needed.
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

internal static class BbMathHelper
{
    public static float DegreesToRadians(float degrees) => degrees * MathF.PI / 180f;

    public static Matrix4x4 CreateFromEulerDegrees(Vector3 euler)
    {
        float rx = DegreesToRadians(euler.X);
        float ry = DegreesToRadians(euler.Y);
        float rz = DegreesToRadians(euler.Z);
        return Matrix4x4.CreateRotationX(rx) * Matrix4x4.CreateRotationY(ry) * Matrix4x4.CreateRotationZ(rz);
    }
}
