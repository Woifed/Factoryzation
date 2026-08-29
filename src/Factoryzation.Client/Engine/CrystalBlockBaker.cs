using System;
using System.Numerics;
using Factoryzation.Common.World;
using Factoryzation.Client.Models;
using Factoryzation.Engine.Rendering;

namespace Factoryzation.Client;

/// <summary>
/// Запекание Models/Crystal.bbmodel в чанковую геометрию.
/// Модель стоит «на полу» (основание в y=0): для каждого из 6 вариантов
/// крепления поворачиваем её так, чтобы основание прилегало к грани,
/// на которую игрок ставит блок. Варианты регистрируются в
/// Common.BlockModelGeometry; текстура модели — регистрируется через
/// ModelTextureRegistry.
/// </summary>
public static class CrystalBlockBaker
{
    /// <summary>Грузит модель и регистрирует 6 вариантов в BlockModelGeometry.
    /// Ошибки загрузки глотаются: блок останется без геометрии (не мешится),
    /// но игра продолжит работать.</summary>
    public static void BakeGeometry(ModelTextureRegistry textureRegistry)
    {
        BbModelData model;
        try
        {
            model = new BbModelLoader().Load("Models/Crystal.bbmodel");
        }
        catch (Exception)
        {
            return;
        }

        // Register crystal texture via registry
        if (model.HasExternalTexture && !string.IsNullOrEmpty(model.TextureFilePath))
        {
            textureRegistry.RegisterTexture("crystal", model.TextureFilePath, model.TextureWidth, model.TextureHeight);
        }
        else if (model.TextureData != null && model.TextureData.Length > 0)
        {
            textureRegistry.RegisterTexture("crystal", model.TextureData, model.TextureWidth, model.TextureHeight);
        }

        using var builder = new BbMeshBuilder();
        builder.Build(model);
        if (builder.Vertices.Length == 0) return;

        // BbMeshBuilder наматывает грани E/W/Up/Down по часовой стрелке
        // снаружи (North/South — против). Рендереры моделей это не замечают:
        // BlockModelRenderer рисует с отключённым CullFace. Чанковый же
        // пайплайн отсекает задние грани, поэтому до запекания приводим
        // обход каждого треугольника в соответствие с его нормалью.
        NormalizeWinding(builder.Vertices, builder.Indices);

        // Повороты локальной системы: базовая модель растёт вдоль +Y из
        // точки (0,0,0); после центрирования (сдвиг на -0.5) поворот вокруг
        // центра сам укладывает основание на нужную грань ячейки:
        //   0:+Y (пол)   1:-Y (потолок)   2:+X   3:-X   4:+Z   5:-Z
        var rotations = new Matrix4x4[6]
        {
            Matrix4x4.Identity,
            Matrix4x4.CreateRotationX(MathF.PI),
            Matrix4x4.CreateRotationZ(-MathF.PI / 2f),
            Matrix4x4.CreateRotationZ(MathF.PI / 2f),
            Matrix4x4.CreateRotationX(MathF.PI / 2f),
            Matrix4x4.CreateRotationX(-MathF.PI / 2f),
        };

        Vector3 centerShift = new(-0.5f, -0.5f, -0.5f);
        var srcVerts = builder.Vertices;
        var variants = new BlockModelGeometry.BakedVariant[rotations.Length];
        for (int v = 0; v < rotations.Length; v++)
        {
            var verts = new Vertex[srcVerts.Length];
            for (int i = 0; i < srcVerts.Length; i++)
            {
                var pos = Vector3.Transform(srcVerts[i].Position + centerShift, rotations[v]);
                var normal = Vector3.Normalize(Vector3.TransformNormal(srcVerts[i].Normal, rotations[v]));
                verts[i] = new Vertex(pos, normal, Vector3.One, 1f, srcVerts[i].Uv);
            }
            variants[v] = new BlockModelGeometry.BakedVariant
            {
                Vertices = verts,
                Indices = (uint[])builder.Indices.Clone()
            };
        }

        BlockModelGeometry.Register(BlockId.Crystal, variants);
    }

    /// <summary>
    /// Для каждого треугольника сравнивает геометрическую нормаль
    /// (cross(p1-p0, p2-p0)) с сохранённой нормалью вершины и при
    /// расхождении меняет местами второй и третий индекс, делая обход
    /// против часовой стрелки при взгляде с внешней стороны грани.
    /// </summary>
    private static void NormalizeWinding(BbVertex[] verts, uint[] indices)
    {
        for (int t = 0; t + 2 < indices.Length; t += 3)
        {
            Vector3 a = verts[indices[t]].Position;
            Vector3 b = verts[indices[t + 1]].Position;
            Vector3 c = verts[indices[t + 2]].Position;
            Vector3 geometric = Vector3.Cross(b - a, c - a);
            if (Vector3.Dot(geometric, verts[indices[t]].Normal) < 0f)
            {
                (indices[t + 1], indices[t + 2]) = (indices[t + 2], indices[t + 1]);
            }
        }
    }
}
