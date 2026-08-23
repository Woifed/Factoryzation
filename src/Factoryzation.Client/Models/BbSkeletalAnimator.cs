using System;
using System.Collections.Generic;
using System.Numerics;

namespace Factoryzation.Client.Models;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

public sealed class BbSkeletalAnimator : ISkeletalAnimator
{
    private BbMeshBuilder _mesh = null!;
    private BbModelData _model = null!;
    private BbVertex[] _baseVertices = [];
    private int[] _elementVertexRanges = [];

    public void Initialize(IMeshBuilder mesh, BbModelData model)
    {
        if (mesh is not BbMeshBuilder bbMesh)
            throw new ArgumentException("mesh must be BbMeshBuilder", nameof(mesh));

        _mesh = bbMesh;
        _model = model;
        _baseVertices = bbMesh.BaseVertices;
        _elementVertexRanges = bbMesh.ElementVertexRanges;
    }

    public BbVertex[] ApplyAnimation(BbAnimationPlayer player)
    {
        if (_baseVertices.Length == 0) return _baseVertices;

        var result = (BbVertex[])_baseVertices.Clone();

        for (int e = 0; e < _model.Elements.Length; e++)
        {
            var elem = _model.Elements[e];
            int startVertex = e < _elementVertexRanges.Length ? _elementVertexRanges[e] : 0;
            int endVertex = e + 1 < _elementVertexRanges.Length ? _elementVertexRanges[e + 1] : result.Length;

            if (string.IsNullOrEmpty(elem.ParentBoneUuid)) continue;
            if (!player.AnimatedWorldTransforms.TryGetValue(elem.ParentBoneUuid, out var boneWorld)) continue;

            for (int i = startVertex; i < endVertex && i < result.Length; i++)
            {
                var v = result[i];
                v.Position = Vector3.Transform(v.Position, boneWorld);
                v.Normal = Vector3.Normalize(Vector3.TransformNormal(v.Normal, boneWorld));
                result[i] = v;
            }
        }

        return result;
    }
}
