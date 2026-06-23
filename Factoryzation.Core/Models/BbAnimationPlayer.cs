using System;
using System.Collections.Generic;
using System.Numerics;

namespace Factoryzation.Core.Models;

public sealed class BbAnimationPlayer
{
    private readonly BbModelData _model;
    private readonly Dictionary<string, BbAnimationData> _animations;
    private BbAnimationData? _currentAnim;
    private string _currentAnimName = "";
    private float _currentTime;

    public string CurrentAnimation => _currentAnimName;
    public float Time => _currentTime;
    public bool IsPlaying => _currentAnim != null;

    public Dictionary<string, Matrix4x4> BoneTransforms { get; } = new();
    public Dictionary<string, Matrix4x4> LocalBoneTransforms { get; } = new();
    private readonly Dictionary<string, Vector3> _positionDeltas = new();

    public BbAnimationPlayer(BbModelData model)
    {
        _model = model;
        _animations = model.Animations;

        foreach (var bone in model.Bones)
        {
            BoneTransforms[bone.Uuid] = Matrix4x4.Identity;
            LocalBoneTransforms[bone.Uuid] = Matrix4x4.Identity;
        }
    }

    public void Play(string animationName)
    {
        if (_currentAnimName == animationName && _currentAnim != null) return;

        if (_animations.TryGetValue(animationName, out var anim))
        {
            _currentAnim = anim;
            _currentAnimName = animationName;
            _currentTime = 0f;
        }
    }

    public void Stop()
    {
        _currentAnim = null;
        _currentAnimName = "";
        _currentTime = 0f;
        _positionDeltas.Clear();

        ResetAllBones();
    }

    public void ApplyBoneTransforms(BbModelMesh mesh, Span<BbVertex> destination)
    {
        mesh.ApplyBoneTransforms(BoneTransforms, destination);
    }

    public void Update(float deltaTime)
    {
        if (_currentAnim == null)
        {
            ResetAllBones();
            return;
        }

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
                if (_currentTime >= length)
                {
                    _currentTime = length;
                }
                break;
            case "hold":
                if (_currentTime >= length)
                {
                    _currentTime = length;
                }
                break;
        }

        ApplyAnimation(_currentAnim, _currentTime);
    }

    private void ApplyAnimation(BbAnimationData anim, float time)
    {
        foreach (var bone in _model.Bones)
        {
            LocalBoneTransforms[bone.Uuid] = bone.Rotation != Vector3.Zero
                ? BbMathHelper.CreateFromEulerDegrees(bone.Rotation)
                : Matrix4x4.Identity;
        }

        foreach (var kvp in anim.Animators)
        {
            string boneUuid = kvp.Key;
            var animator = kvp.Value;

            Vector3 posDelta = Vector3.Zero;
            Vector3 rotDelta = Vector3.Zero;
            Vector3 scaleDelta = Vector3.One;

            foreach (var keyframe in animator.Keyframes)
            {
                Vector3 value = EvaluateKeyframe(keyframe, time, anim.Length);

                switch (keyframe.Channel)
                {
                    case "position":
                        posDelta = value;
                        break;
                    case "rotation":
                        rotDelta = value;
                        break;
                    case "scale":
                        scaleDelta = value;
                        break;
                }
            }

            var boneLocal = Matrix4x4.CreateScale(scaleDelta)
                * BbMathHelper.CreateFromEulerDegrees(rotDelta);

            LocalBoneTransforms[boneUuid] = boneLocal;
            _positionDeltas[boneUuid] = posDelta;
        }

        foreach (var bone in _model.Bones)
        {
            ComputeBoneWorldTransform(bone.Uuid);
        }
    }

    private void ComputeBoneWorldTransform(string boneUuid)
    {
        var bone = FindBone(boneUuid);
        if (bone == null) return;

        Matrix4x4 local = LocalBoneTransforms.GetValueOrDefault(boneUuid, Matrix4x4.Identity);

        Vector3 posDelta = _positionDeltas.GetValueOrDefault(boneUuid, Vector3.Zero);
        Vector3 effectiveOrigin = (bone.Origin + posDelta) * (1f / 16f);

        var boneOriginMatrix = Matrix4x4.CreateTranslation(effectiveOrigin);
        var boneOriginInv = Matrix4x4.CreateTranslation(-effectiveOrigin);

        Matrix4x4 worldTransform = boneOriginInv * local * boneOriginMatrix;

        if (bone.ParentUuid != null && BoneTransforms.TryGetValue(bone.ParentUuid, out var parentWorld))
        {
            worldTransform = worldTransform * parentWorld;
        }

        BoneTransforms[boneUuid] = worldTransform;
    }

    private Vector3 EvaluateKeyframe(BbKeyframe keyframe, float time, float animLength)
    {
        var keyframes = CollectKeyframesForChannel(keyframe);

        if (keyframes.Count == 0)
            return keyframe.Value ?? Vector3.Zero;

        if (keyframes.Count == 1)
            return keyframes[0].Value ?? Vector3.Zero;

        keyframes.Sort((a, b) => a.Time.CompareTo(b.Time));

        BbKeyframe prev = keyframes[0];
        BbKeyframe next = keyframes[^1];

        for (int i = 0; i < keyframes.Count - 1; i++)
        {
            if (time >= keyframes[i].Time && time <= keyframes[i + 1].Time)
            {
                prev = keyframes[i];
                next = keyframes[i + 1];
                break;
            }
        }

        float range = next.Time - prev.Time;
        float t = range > 0.0001f ? (time - prev.Time) / range : 0f;
        t = System.Math.Clamp(t, 0f, 1f);

        Vector3 a = prev.Value ?? Vector3.Zero;
        Vector3 b = next.Value ?? Vector3.Zero;

        return prev.Interpolation switch
        {
            "catmullrom" => CatmullRom(a, b, t),
            _ => Vector3.Lerp(a, b, t)
        };
    }

    private List<BbKeyframe> CollectKeyframesForChannel(BbKeyframe keyframe)
    {
        var result = new List<BbKeyframe>();
        if (_currentAnim == null) return result;

        foreach (var animator in _currentAnim.Animators.Values)
        {
            foreach (var kf in animator.Keyframes)
            {
                if (kf.Channel == keyframe.Channel)
                    result.Add(kf);
            }
        }

        return result;
    }

    private static Vector3 CatmullRom(Vector3 a, Vector3 b, float t)
    {
        float t2 = t * t;
        float t3 = t2 * t;
        return 0.5f * (
            (2f * b) +
            (-a + b) * t +
            (2f * a - 5f * b + 4f * a - b) * t2 +
            (-a + 3f * b - 3f * a + b) * t3);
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
        _positionDeltas.Clear();

        foreach (var bone in _model.Bones)
        {
            LocalBoneTransforms[bone.Uuid] = bone.Rotation != Vector3.Zero
                ? BbMathHelper.CreateFromEulerDegrees(bone.Rotation)
                : Matrix4x4.Identity;
        }

        foreach (var bone in _model.Bones)
        {
            ComputeBoneWorldTransform(bone.Uuid);
        }
    }
}
