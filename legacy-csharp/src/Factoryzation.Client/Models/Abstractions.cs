using System.Numerics;

namespace Factoryzation.Client.Models;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

public interface IModelLoader
{
    BbModelData Load(string path, int rootGroupIndex = -1);
}

public interface IMeshBuilder
{
    void Build(BbModelData model);
    BbVertex[] Vertices { get; }
    uint[] Indices { get; }
    int VertexCount { get; }
    int IndexCount { get; }
}

public interface ISkeletalAnimator
{
    void Initialize(IMeshBuilder mesh, BbModelData model);
    BbVertex[] ApplyAnimation(BbAnimationPlayer player);
}

public interface IAnimationPlayer
{
    bool IsPlaying { get; }
    string CurrentAnimation { get; }
    void Play(string animationName);
    void Stop();
    void Update(float deltaTime);
    Dictionary<string, Matrix4x4> AnimatedWorldTransforms { get; }
}
