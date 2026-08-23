using System;
using System.Collections.Generic;
using System.Numerics;
using Factoryzation.Common.Math;
namespace Factoryzation.Client.Models;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

public sealed class BbAnimationPlayer : IAnimationPlayer
{
    private readonly BbModelData _model;
    private readonly Dictionary<string, BbAnimationData> _animations;
    private readonly List<BbBone> _sortedBones;
    private readonly Dictionary<string, Matrix4x4> _restPoseWorldTransforms = new();
    private BbAnimationData? _currentAnim;
    private string _currentAnimName = "";
    private float _currentTime;
    private int _frameCount;

    public bool Debug { get; set; } = false;
    public string CurrentAnimation => _currentAnimName;
    public float Time => _currentTime;
    public bool IsPlaying => _currentAnim != null;

    public Dictionary<string, Matrix4x4> BoneTransforms { get; } = new();
    public Dictionary<string, Matrix4x4> AnimatedWorldTransforms { get; } = new();

    public BbAnimationPlayer(BbModelData model)
    {
        _model = model;
        _animations = model.Animations;
        _sortedBones = SortBonesByHierarchy();

        ComputeRestPoseWorldTransforms();

        foreach (var bone in _sortedBones)
        {
            BoneTransforms[bone.Uuid] = Matrix4x4.Identity;
            AnimatedWorldTransforms[bone.Uuid] = _restPoseWorldTransforms.TryGetValue(bone.Uuid, out var restW)
                ? restW
                : Matrix4x4.Identity;
        }
    }

    private List<BbBone> SortBonesByHierarchy()
    {
        var boneByUuid = new Dictionary<string, BbBone>();
        foreach (var bone in _model.Bones)
            boneByUuid[bone.Uuid] = bone;

        var sorted = new List<BbBone>();
        var visited = new HashSet<string>();

        foreach (var bone in _model.Bones)
        {
            if (bone.ParentUuid == null || !boneByUuid.ContainsKey(bone.ParentUuid))
                AddBoneAndChildren(bone, boneByUuid, sorted, visited);
        }

        foreach (var bone in _model.Bones)
        {
            if (!visited.Contains(bone.Uuid))
            {
                sorted.Add(bone);
                visited.Add(bone.Uuid);
            }
        }

        return sorted;
    }

    private static void AddBoneAndChildren(BbBone bone, Dictionary<string, BbBone> boneByUuid,
        List<BbBone> sorted, HashSet<string> visited)
    {
        if (visited.Contains(bone.Uuid)) return;
        visited.Add(bone.Uuid);
        sorted.Add(bone);

        foreach (var childUuid in bone.ChildrenUuids)
        {
            if (boneByUuid.TryGetValue(childUuid, out var child))
                AddBoneAndChildren(child, boneByUuid, sorted, visited);
        }
    }

    private void ComputeRestPoseWorldTransforms()
    {
        _restPoseWorldTransforms.Clear();

        if (Debug)
            Console.WriteLine($"[BbAnim] === ComputeRestPoseWorldTransforms ===");

        var restLocal = new Dictionary<string, Matrix4x4>();
        foreach (var bone in _sortedBones)
        {
            restLocal[bone.Uuid] = BbMathHelper.CreateFromEulerDegrees(bone.Rotation);
        }

        foreach (var bone in _sortedBones)
        {
            Vector3 boneOriginLocal = bone.Origin * (1f / 16f);

            if (bone.ParentUuid != null)
            {
                var parentBone = FindBone(bone.ParentUuid);
                if (parentBone != null)
                    boneOriginLocal -= parentBone.Origin * (1f / 16f);
            }

            var boneOriginMat = Matrix4x4.CreateTranslation(boneOriginLocal);

            Matrix4x4 worldTransform = restLocal[bone.Uuid] * boneOriginMat;

            if (bone.ParentUuid != null && _restPoseWorldTransforms.TryGetValue(bone.ParentUuid, out var parentWorld))
            {
                worldTransform = worldTransform * parentWorld;
            }

            _restPoseWorldTransforms[bone.Uuid] = worldTransform;

            if (Debug)
            {
                Console.WriteLine($"[BbAnim] RestPose bone '{bone.Name}' uuid={bone.Uuid}");
                Console.WriteLine($"  rot={bone.Rotation} origin={bone.Origin}({boneOriginLocal})");
                Console.WriteLine($"  local=R*T({boneOriginLocal})");
                Console.WriteLine($"  worldTransform M44=[{worldTransform.M41:F4},{worldTransform.M42:F4},{worldTransform.M43:F4},{worldTransform.M44:F4}]");
                if (bone.ParentUuid != null)
                    Console.WriteLine($"  parent={bone.ParentUuid}");
                Console.WriteLine();
            }
        }
    }

    public float GetAnimationLength(string animationName)
    {
        return _animations.TryGetValue(animationName, out var anim) ? anim.Length : 0f;
    }

    public void Play(string animationName)
    {
        if (_currentAnimName == animationName && _currentAnim != null) return;

        if (_animations.TryGetValue(animationName, out var anim))
        {
            _currentAnim = anim;
            _currentAnimName = animationName;
            _currentTime = 0f;
            _frameCount = 0;

            if (Debug)
            {
                Console.WriteLine($"[BbAnim] Playing '{animationName}', length={anim.Length}s, loop={anim.Loop}");
                foreach (var kv in anim.Animators)
                {
                    Console.WriteLine($"[BbAnim]   Animator bone={kv.Key}, keyframes={kv.Value.Keyframes.Count}");
                    foreach (var kf in kv.Value.Keyframes)
                        Console.WriteLine($"[BbAnim]     ch={kf.Channel} t={kf.Time:F3} interp={kf.Interpolation} val={kf.Value}");
                }
            }
        }
    }

    public void Stop()
    {
        _currentAnim = null;
        _currentAnimName = "";
        _currentTime = 0f;

        ResetAllBones();
    }

    public void Update(float deltaTime)
    {
        if (_currentAnim == null) return;

        _currentTime += deltaTime;

        float length = _currentAnim.Length;
        if (length <= 0) return;

        string loopMode = _currentAnim.Loop;
        switch (loopMode)
        {
            case "loop":
                _currentTime %= length;
                break;
            case "once":
            case "hold":
                if (_currentTime >= length)
                    _currentTime = length;
                break;
        }

        EvaluateAnimation(_currentAnim, _currentTime);
    }

    private void EvaluateAnimation(BbAnimationData anim, float time)
    {
        bool log = Debug && _frameCount < 3;
        if (log)
        {
            Console.WriteLine($"[BbAnim] === Frame {_frameCount} t={time:F4}s ===");
            _frameCount++;
        }

        var animDeltas = new Dictionary<string, (Vector3? RotationDelta, Vector3? PositionDelta, Vector3 Scale)>();

        foreach (var bone in _sortedBones)
        {
            animDeltas[bone.Uuid] = (null, null, Vector3.One);
        }

        foreach (var kvp in anim.Animators)
        {
            string boneUuid = kvp.Key;
            var animator = kvp.Value;

            var channelKeyframes = new Dictionary<string, List<BbKeyframe>>();
            foreach (var kf in animator.Keyframes)
            {
                if (!channelKeyframes.TryGetValue(kf.Channel, out var list))
                {
                    list = new List<BbKeyframe>();
                    channelKeyframes[kf.Channel] = list;
                }
                list.Add(kf);
            }

            var delta = animDeltas[boneUuid];

            foreach (var channelGroup in channelKeyframes)
            {
                string channel = channelGroup.Key;
                var keyframes = channelGroup.Value;
                keyframes.Sort((a, b) => a.Time.CompareTo(b.Time));

                Vector3 value = EvaluateChannel(keyframes, time);

                switch (channel)
                {
                    case "position":
                        delta.PositionDelta = value;
                        break;
                    case "rotation":
                        delta.RotationDelta = value;
                        break;
                    case "scale":
                        delta.Scale = value;
                        break;
                }
            }

            animDeltas[boneUuid] = delta;
        }

        var animWorld = new Dictionary<string, Matrix4x4>();

        foreach (var bone in _sortedBones)
        {
            var delta = animDeltas[bone.Uuid];

            Vector3 boneOriginLocal = bone.Origin * (1f / 16f);

            if (bone.ParentUuid != null)
            {
                var parentBone = FindBone(bone.ParentUuid);
                if (parentBone != null)
                    boneOriginLocal -= parentBone.Origin * (1f / 16f);
            }

            Vector3 positionOffset = delta.PositionDelta.HasValue
                ? delta.PositionDelta.Value * (1f / 16f)
                : Vector3.Zero;
            Vector3 animatedRotation = bone.Rotation + (delta.RotationDelta ?? Vector3.Zero);

            var scaleMatrix = Matrix4x4.CreateScale(delta.Scale);
            var rotMatrix = BbMathHelper.CreateFromEulerDegrees(animatedRotation);

            var animOriginMat = Matrix4x4.CreateTranslation(boneOriginLocal + positionOffset);

            Matrix4x4 worldTransform = scaleMatrix * rotMatrix * animOriginMat;

            if (bone.ParentUuid != null && animWorld.TryGetValue(bone.ParentUuid, out var parentWorld))
            {
                worldTransform = worldTransform * parentWorld;
            }

            animWorld[bone.Uuid] = worldTransform;

            if (log)
            {
                Console.WriteLine($"[BbAnim] Bone '{bone.Name}' uuid={bone.Uuid}");
                Console.WriteLine($"  restRot={bone.Rotation} restOrigin={bone.Origin}({boneOriginLocal})");
                Console.WriteLine($"  deltaRot={delta.RotationDelta} deltaPos={delta.PositionDelta} scale={delta.Scale}");
                Console.WriteLine($"  animRot={animatedRotation} animOrigin={(boneOriginLocal + positionOffset)}");
                Console.WriteLine($"  local=S*R*T({boneOriginLocal + positionOffset})");
                Console.WriteLine($"  worldTransform M44=[{worldTransform.M41:F4},{worldTransform.M42:F4},{worldTransform.M43:F4},{worldTransform.M44:F4}]");
                if (bone.ParentUuid != null)
                    Console.WriteLine($"  parent={bone.ParentUuid}");
                Console.WriteLine();
            }
        }

        foreach (var bone in _sortedBones)
        {
            Matrix4x4 animW = animWorld[bone.Uuid];

            BoneTransforms[bone.Uuid] = animW;
            AnimatedWorldTransforms[bone.Uuid] = animW;
        }
    }

    private Vector3 EvaluateChannel(List<BbKeyframe> keyframes, float time)
    {
        if (keyframes.Count == 0)
            return Vector3.Zero;

        if (time <= keyframes[0].Time)
            return keyframes[0].Value ?? Vector3.Zero;

        if (time >= keyframes[^1].Time)
            return keyframes[^1].Value ?? Vector3.Zero;

        int prevIndex = 0;
        int nextIndex = keyframes.Count - 1;
        for (int i = 0; i < keyframes.Count - 1; i++)
        {
            if (time >= keyframes[i].Time && time <= keyframes[i + 1].Time)
            {
                prevIndex = i;
                nextIndex = i + 1;
                break;
            }
        }

        var prev = keyframes[prevIndex];
        var next = keyframes[nextIndex];

        float range = next.Time - prev.Time;
        float tNorm = range > 1e-4f ? (time - prev.Time) / range : 0f;
        tNorm = MathHelper.Clamp(tNorm, 0f, 1f);

        // Концы сегмента (сверено с Figura Interpolation + FiguraModelPartReader):
        //   p_start = prev.targetB = prev.data_points[1] (или [0] при одной точке)
        //   p_end   = next.targetA = next.data_points[0]
        Vector3 a = (prev.ValueOut ?? prev.Value) ?? Vector3.Zero;   // СТАРТ сегмента
        Vector3 b = (next.Value          ?? Vector3.Zero);           // КОНЕЦ  сегмента

        // Правило выбора интерполяции сегмента (байткод AnimationPlayer.tick):
        //   segInterp = (next == BEZIER) ? BEZIER : prev
        string segInterp = next.Interpolation == "bezier" ? "bezier" : prev.Interpolation;

        if (segInterp == "step")
            return a;   // Figura: frames[current].getTargetB() -> держим значение prev до прихода next

        if (segInterp == "bezier")
        {
            // Время (ось X безье): [0, prev.right_time, next.left_time, 1].
            // next.left_time УЖЕ нормирован (+1, clamp) при парсинге (Шаг B).
            Vector3 rt = prev.BezierRightTime;
            Vector3 lt = next.BezierLeftTime;

            // Значение (ось Y): ручки — это СМЕЩЕНИЯ:
            //   P0 = a (prev.targetB)                  P1 = a + prev.bezier_right_value
            //   P2 = b + next.bezier_left_value        P3 = b (next.targetA)
            Vector3 p0 = a;
            Vector3 p1 = a + prev.BezierRight;
            Vector3 p2 = b + next.BezierLeft;
            Vector3 p3 = b;

            return new Vector3(
                (float)CubicBezier(BezierFindT(tNorm, 0, rt.X, lt.X, 1), p0.X, p1.X, p2.X, p3.X),
                (float)CubicBezier(BezierFindT(tNorm, 0, rt.Y, lt.Y, 1), p0.Y, p1.Y, p2.Y, p3.Y),
                (float)CubicBezier(BezierFindT(tNorm, 0, rt.Z, lt.Z, 1), p0.Z, p1.Z, p2.Z, p3.Z));
        }

        if (segInterp == "catmullrom")
        {
            // Соседи С ЗАЦИКЛИВАНИЕМ — ровно как Figura Interpolation.CATMULLROM
            // (prevPrev==prev -> берём последний кейфрейм; nextNext==next -> первый).
            Vector3 p0 = prevIndex > 0
                ? (keyframes[prevIndex - 1].ValueOut ?? keyframes[prevIndex - 1].Value) ?? a
                : (keyframes[^1].ValueOut ?? keyframes[^1].Value) ?? a;
            Vector3 p3 = nextIndex < keyframes.Count - 1
                ? (keyframes[nextIndex + 1].Value) ?? b
                : (keyframes[0].Value) ?? b;
            return CatmullRom(p0, a, b, p3, tNorm);
        }

        return Vector3.Lerp(a, b, tNorm);
    }

    private static double CubicBezier(double t, double p0, double p1, double p2, double p3)
    {
        double u = 1.0 - t;
        return p0 * u * u * u + 3.0 * p1 * u * u * t + 3.0 * p2 * u * t * t + p3 * t * t * t;
    }

    private static double CubicBezierDeriv(double t, double p0, double p1, double p2, double p3)
    {
        double u = 1.0 - t;
        return 3.0 * (p1 - p0) * u * u + 6.0 * (p2 - p1) * u * t + 3.0 * (p3 - p2) * t * t;
    }

    private static double BezierFindT(double x, double p0, double p1, double p2, double p3)
    {
        double tolerance = 1e-4;
        double t = 0.5;
        for (int i = 0; i < 100; i++)
        {
            double bx = CubicBezier(t, p0, p1, p2, p3);
            double dx = CubicBezierDeriv(t, p0, p1, p2, p3);
            if (dx == 0) break;
            double tNew = t - (bx - x) / dx;
            if (System.Math.Abs(tNew - t) < tolerance) return tNew;
            t = tNew;
        }
        return t;
    }

    private static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float t2 = t * t;
        float t3 = t2 * t;
        return 0.5f * (
            (2f * p1) +
            (-p0 + p2) * t +
            (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
            (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
    }

    private BbBone? FindBone(string uuid)
    {
        foreach (var bone in _model.Bones)
        {
            if (bone.Uuid == uuid) return bone;
        }
        return null;
    }

    private void ResetAllBones()
    {
        foreach (var bone in _sortedBones)
        {
            Matrix4x4 restW = _restPoseWorldTransforms.TryGetValue(bone.Uuid, out var rw) ? rw : Matrix4x4.Identity;
            BoneTransforms[bone.Uuid] = restW;
            AnimatedWorldTransforms[bone.Uuid] = restW;
        }
    }
}
