using System;
using System.Collections.Generic;
using System.Numerics;

namespace Factoryzation.Client.Models;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

public sealed class BbModelData
{
    public string Name { get; set; } = "";
    public int TextureWidth { get; set; }
    public int TextureHeight { get; set; }
    public byte[]? TextureData { get; set; }
    public string? TextureFilePath { get; set; }
    public bool HasExternalTexture { get; set; }
    public BbElement[] Elements { get; set; } = [];
    public BbBone[] Bones { get; set; } = [];
    public string[] RootGroupUuids { get; set; } = [];
    public Dictionary<string, BbAnimationData> Animations { get; set; } = new();
}

public sealed class BbElement
{
    public string Uuid { get; set; } = "";
    public string Name { get; set; } = "";
    public Vector3 From { get; set; }
    public Vector3 To { get; set; }
    public Vector3 Origin { get; set; }
    public Vector3 Rotation { get; set; }
    public float Inflate { get; set; }
    public string? ParentBoneUuid { get; set; }
    public string? RootGroupUuid { get; set; }
    public BbFaceData Faces { get; set; } = new();
}

public sealed class BbFaceData
{
    public BbFace North { get; set; } = new();
    public BbFace South { get; set; } = new();
    public BbFace East { get; set; } = new();
    public BbFace West { get; set; } = new();
    public BbFace Up { get; set; } = new();
    public BbFace Down { get; set; } = new();
}

public sealed class BbFace
{
    public float[] Uv { get; set; } = [0, 0, 1, 1];
    public int Texture { get; set; }
}

public sealed class BbBone
{
    public string Uuid { get; set; } = "";
    public string Name { get; set; } = "";
    public Vector3 Origin { get; set; }
    public Vector3 Rotation { get; set; }
    public string? ParentUuid { get; set; }
    public List<string> ChildrenUuids { get; set; } = new();
    public List<string> ElementUuids { get; set; } = new();
}

public sealed class BbAnimationData
{
    public string Name { get; set; } = "";
    public float Length { get; set; }
    public string Loop { get; set; } = "loop";
    public int Snapping { get; set; } = 24;
    public Dictionary<string, BbAnimatorData> Animators { get; set; } = new();
}

public sealed class BbAnimatorData
{
    public string Name { get; set; } = "";
    public string Type { get; set; } = "bone";
    public List<BbKeyframe> Keyframes { get; set; } = new();
}

public sealed class BbKeyframe
{
    public string Channel { get; set; } = "";
    public float Time { get; set; }
    public string Interpolation { get; set; } = "linear";
    public Vector3? Value    { get; set; }  // data_points[0] (targetA / "pre")  — значение НА ВХОДЕ в кейфрейм
    public Vector3? ValueOut { get; set; }  // data_points[1] (targetB / "end")  — значение НА ВЫХОДЕ; null => = Value
    public bool Uniform { get; set; }

    // BB5 bezier-ручки (СМЕЩЕНИЯ; значение — в градусах/блоках, время — нормировано в [0..1] сегмента, см. Шаг B)
    public Vector3 BezierLeft      { get; set; }  // bezier_left_value  — value offset левой ручки NEXT (влияет на p2)
    public Vector3 BezierRight     { get; set; }  // bezier_right_value — value offset правой ручки PREV (влияет на p1)
    public Vector3 BezierLeftTime  { get; set; }  // clamp(bezier_left_time  + 1, 0, 1)
    public Vector3 BezierRightTime { get; set; }  // clamp(bezier_right_time,     0, 1)
    public bool BezierLinked       { get; set; }
}
