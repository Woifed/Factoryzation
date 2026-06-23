using System;
using System.Collections.Generic;
using System.Numerics;

namespace Factoryzation.Core.Models;

public sealed class BbModelData
{
    public string Name { get; set; } = "";
    public int TextureWidth { get; set; }
    public int TextureHeight { get; set; }
    public byte[]? TextureData { get; set; }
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
    public Vector3? Value { get; set; }
    public bool Uniform { get; set; }
}
