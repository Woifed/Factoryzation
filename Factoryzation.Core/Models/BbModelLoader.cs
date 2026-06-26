using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text.Json;

namespace Factoryzation.Core.Models;

public sealed class BbModelLoader : IModelLoader
{
    private readonly ResourceLocator _locator;

    public BbModelLoader(ResourceLocator locator)
    {
        _locator = locator;
    }

    public BbModelData Load(string path, int rootGroupIndex = -1)
    {
        string fullPath = _locator.Resolve(path);
        string json = File.ReadAllText(fullPath);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var model = new BbModelData
        {
            Name = root.GetProperty("name").GetString() ?? "",
        };

        ParseResolution(root, model);
        ParseTextures(root, model);

        var boneUuidToIndex = new Dictionary<string, int>();
        var elementUuidToBoneUuid = new Dictionary<string, string>();
        var rootGroupUuids = new List<string>();

        if (root.TryGetProperty("outliner", out var outliner))
        {
            var bones = new List<BbBone>();
            var rootIndex = 0;
            foreach (var item in outliner.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("uuid", out var rootUuid))
                {
                    string rootUuidStr = rootUuid.GetString() ?? "";
                    rootGroupUuids.Add(rootUuidStr);
                }
                ParseOutliner(item, null, bones, boneUuidToIndex, elementUuidToBoneUuid, rootIndex);
                rootIndex++;
            }
            model.Bones = bones.ToArray();
        }

        ParseGroups(root, model, boneUuidToIndex);

        model.RootGroupUuids = rootGroupUuids.ToArray();

        var elementRootGroupMap = new Dictionary<string, string>();
        BuildElementRootGroupMap(model.Bones, outliner, elementRootGroupMap);

        ParseElements(root, model, rootGroupIndex, rootGroupUuids, elementUuidToBoneUuid, elementRootGroupMap, boneUuidToIndex);
        ParseAnimations(root, model, boneUuidToIndex);

        return model;
    }

    private static void ParseResolution(JsonElement root, BbModelData model)
    {
        if (!root.TryGetProperty("resolution", out var res)) return;
        model.TextureWidth = res.GetProperty("width").GetInt32();
        model.TextureHeight = res.GetProperty("height").GetInt32();
    }

    private static void ParseTextures(JsonElement root, BbModelData model)
    {
        if (!root.TryGetProperty("textures", out var textures) || textures.GetArrayLength() == 0) return;
        var tex = textures[0];
        if (tex.TryGetProperty("source", out var source))
        {
            string src = source.GetString() ?? "";
            model.TextureData = DecodeBase64Texture(src);
        }
    }

    private static void ParseGroups(JsonElement root, BbModelData model, Dictionary<string, int> boneUuidToIndex)
    {
        if (!root.TryGetProperty("groups", out var groups)) return;
        foreach (var grp in groups.EnumerateArray())
        {
            string grpUuid = grp.TryGetProperty("uuid", out var gu) ? gu.GetString() ?? "" : "";
            if (grpUuid.Length == 0) continue;
            if (!boneUuidToIndex.TryGetValue(grpUuid, out int idx)) continue;

            if (grp.TryGetProperty("origin", out var origin) && origin.GetArrayLength() >= 3)
                model.Bones[idx].Origin = new Vector3(origin[0].GetSingle(), origin[1].GetSingle(), origin[2].GetSingle());

            if (grp.TryGetProperty("rotation", out var rotation) && rotation.GetArrayLength() >= 3)
                model.Bones[idx].Rotation = new Vector3(rotation[0].GetSingle(), rotation[1].GetSingle(), rotation[2].GetSingle());

            if (grp.TryGetProperty("name", out var name))
                model.Bones[idx].Name = name.GetString() ?? model.Bones[idx].Name;
        }
    }

    private static void ParseElements(JsonElement root, BbModelData model, int rootGroupIndex,
        List<string> rootGroupUuids, Dictionary<string, string> elementUuidToBoneUuid,
        Dictionary<string, string> elementRootGroupMap, Dictionary<string, int> boneUuidToIndex)
    {
        if (!root.TryGetProperty("elements", out var elements)) return;

        if (rootGroupIndex >= 0 && rootGroupIndex < rootGroupUuids.Count)
        {
            string targetRoot = rootGroupUuids[rootGroupIndex];
            var filteredElements = new List<BbElement>();
            foreach (var elem in elements.EnumerateArray())
            {
                var e = ParseElement(elem);
                if (elementUuidToBoneUuid.TryGetValue(e.Uuid, out string? parentBone))
                    e.ParentBoneUuid = parentBone;
                if (elementRootGroupMap.TryGetValue(e.Uuid, out string? elemRoot) && elemRoot == targetRoot)
                {
                    e.RootGroupUuid = elemRoot;
                    if (boneUuidToIndex.TryGetValue(e.ParentBoneUuid ?? "", out int boneIdx))
                        model.Bones[boneIdx].ElementUuids.Add(e.Uuid);
                    filteredElements.Add(e);
                }
            }
            model.Elements = filteredElements.ToArray();
        }
        else
        {
            var elems = new List<BbElement>();
            foreach (var elem in elements.EnumerateArray())
            {
                var e = ParseElement(elem);
                if (elementUuidToBoneUuid.TryGetValue(e.Uuid, out string? parentBone))
                    e.ParentBoneUuid = parentBone;
                if (elementRootGroupMap.TryGetValue(e.Uuid, out string? elemRoot))
                    e.RootGroupUuid = elemRoot;
                if (boneUuidToIndex.TryGetValue(e.ParentBoneUuid ?? "", out int boneIdx))
                    model.Bones[boneIdx].ElementUuids.Add(e.Uuid);
                elems.Add(e);
            }
            model.Elements = elems.ToArray();
        }
    }

    private static void ParseAnimations(JsonElement root, BbModelData model, Dictionary<string, int> boneUuidToIndex)
    {
        if (!root.TryGetProperty("animations", out var animations)) return;
        foreach (var anim in animations.EnumerateArray())
        {
            var a = ParseAnimation(anim, boneUuidToIndex);
            if (a != null)
                model.Animations[a.Name] = a;
        }
    }

    private static void BuildElementRootGroupMap(BbBone[] bones, JsonElement outliner, Dictionary<string, string> elementRootGroupMap)
    {
        if (outliner.ValueKind != JsonValueKind.Array) return;

        foreach (var item in outliner.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("uuid", out var uuid))
            {
                string rootUuid = uuid.GetString() ?? "";
                CollectElementUuids(item, rootUuid, elementRootGroupMap);
            }
        }
    }

    private static void CollectElementUuids(JsonElement element, string rootUuid, Dictionary<string, string> elementRootGroupMap)
    {
        if (element.ValueKind != JsonValueKind.Object) return;

        if (element.TryGetProperty("children", out var children))
        {
            foreach (var child in children.EnumerateArray())
            {
                if (child.ValueKind == JsonValueKind.String)
                {
                    string elemUuid = child.GetString() ?? "";
                    if (elemUuid.Length > 0)
                        elementRootGroupMap[elemUuid] = rootUuid;
                }
                else if (child.ValueKind == JsonValueKind.Object)
                {
                    CollectElementUuids(child, rootUuid, elementRootGroupMap);
                }
            }
        }
    }

    private static void ParseOutliner(JsonElement element, string? parentUuid, List<BbBone> bones,
        Dictionary<string, int> boneUuidToIndex, Dictionary<string, string> elementUuidToBoneUuid, int rootIndex)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                ParseOutliner(item, parentUuid, bones, boneUuidToIndex, elementUuidToBoneUuid, rootIndex);
        }
        else if (element.ValueKind == JsonValueKind.Object)
        {
            var bone = new BbBone
            {
                Uuid = element.TryGetProperty("uuid", out var uuid) ? uuid.GetString() ?? "" : "",
                Name = element.TryGetProperty("name", out var name) ? name.GetString() ?? "" : "",
                ParentUuid = parentUuid
            };

            if (element.TryGetProperty("origin", out var origin) && origin.GetArrayLength() >= 3)
                bone.Origin = new Vector3(origin[0].GetSingle(), origin[1].GetSingle(), origin[2].GetSingle());

            if (element.TryGetProperty("rotation", out var rotation) && rotation.GetArrayLength() >= 3)
                bone.Rotation = new Vector3(rotation[0].GetSingle(), rotation[1].GetSingle(), rotation[2].GetSingle());

            int boneIndex = bones.Count;
            boneUuidToIndex[bone.Uuid] = boneIndex;
            bones.Add(bone);

            if (parentUuid != null && boneUuidToIndex.TryGetValue(parentUuid, out int parentIdx))
                bones[parentIdx].ChildrenUuids.Add(bone.Uuid);

            if (element.TryGetProperty("children", out var children))
            {
                foreach (var child in children.EnumerateArray())
                {
                    if (child.ValueKind == JsonValueKind.String)
                    {
                        string elemUuid = child.GetString() ?? "";
                        if (elemUuid.Length > 0)
                            elementUuidToBoneUuid[elemUuid] = bone.Uuid;
                    }
                    else
                    {
                        ParseOutliner(child, bone.Uuid, bones, boneUuidToIndex, elementUuidToBoneUuid, rootIndex);
                    }
                }
            }
        }
    }

    private static BbElement ParseElement(JsonElement elem)
    {
        var element = new BbElement
        {
            Uuid = elem.TryGetProperty("uuid", out var uuid) ? uuid.GetString() ?? "" : "",
            Name = elem.TryGetProperty("name", out var name) ? name.GetString() ?? "" : "",
            Inflate = elem.TryGetProperty("inflate", out var inflate) ? inflate.GetSingle() : 0f
        };

        if (elem.TryGetProperty("from", out var from) && from.GetArrayLength() >= 3)
            element.From = new Vector3(from[0].GetSingle(), from[1].GetSingle(), from[2].GetSingle());

        if (elem.TryGetProperty("to", out var to) && to.GetArrayLength() >= 3)
            element.To = new Vector3(to[0].GetSingle(), to[1].GetSingle(), to[2].GetSingle());

        if (elem.TryGetProperty("origin", out var origin) && origin.GetArrayLength() >= 3)
            element.Origin = new Vector3(origin[0].GetSingle(), origin[1].GetSingle(), origin[2].GetSingle());

        if (elem.TryGetProperty("rotation", out var rotation) && rotation.GetArrayLength() >= 3)
            element.Rotation = new Vector3(rotation[0].GetSingle(), rotation[1].GetSingle(), rotation[2].GetSingle());

        if (elem.TryGetProperty("faces", out var faces))
            element.Faces = ParseFaces(faces);

        return element;
    }

    private static BbFaceData ParseFaces(JsonElement faces)
    {
        var data = new BbFaceData();
        if (faces.TryGetProperty("north", out var f)) data.North = ParseFace(f);
        if (faces.TryGetProperty("south", out var f2)) data.South = ParseFace(f2);
        if (faces.TryGetProperty("east", out var f3)) data.East = ParseFace(f3);
        if (faces.TryGetProperty("west", out var f4)) data.West = ParseFace(f4);
        if (faces.TryGetProperty("up", out var f5)) data.Up = ParseFace(f5);
        if (faces.TryGetProperty("down", out var f6)) data.Down = ParseFace(f6);
        return data;
    }

    private static BbFace ParseFace(JsonElement face)
    {
        var f = new BbFace();
        if (face.TryGetProperty("uv", out var uv) && uv.GetArrayLength() >= 4)
        {
            f.Uv = [
                uv[0].GetSingle(), uv[1].GetSingle(),
                uv[2].GetSingle(), uv[3].GetSingle()
            ];
        }
        if (face.TryGetProperty("texture", out var tex))
            f.Texture = tex.GetInt32();
        return f;
    }

    private static BbAnimationData? ParseAnimation(JsonElement anim, Dictionary<string, int> boneUuidToIndex)
    {
        if (!anim.TryGetProperty("name", out var nameProp)) return null;

        var animData = new BbAnimationData
        {
            Name = nameProp.GetString() ?? "",
            Length = anim.TryGetProperty("length", out var len) ? len.GetSingle() : 0f,
            Loop = anim.TryGetProperty("loop", out var loop) ? loop.GetString() ?? "loop" : "loop",
            Snapping = anim.TryGetProperty("snapping", out var snap) ? snap.GetInt32() : 24
        };

        if (anim.TryGetProperty("animators", out var animators))
        {
            foreach (var prop in animators.EnumerateObject())
            {
                var animator = prop.Value;
                string boneUuid = prop.Name;
                string boneName = animator.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                string type = animator.TryGetProperty("type", out var t) ? t.GetString() ?? "bone" : "bone";

                if (type != "bone") continue;

                var animatorData = new BbAnimatorData
                {
                    Name = boneName,
                    Type = type
                };

                if (animator.TryGetProperty("keyframes", out var keyframes) && keyframes.ValueKind == JsonValueKind.Array)
                {
                    foreach (var kf in keyframes.EnumerateArray())
                    {
                        var keyframe = ParseKeyframe(kf);
                        if (keyframe != null)
                            animatorData.Keyframes.Add(keyframe);
                    }
                }

                animData.Animators[boneUuid] = animatorData;
            }
        }

        return animData;
    }

    private static BbKeyframe? ParseKeyframe(JsonElement kf)
    {
        if (kf.ValueKind != JsonValueKind.Object) return null;

        var keyframe = new BbKeyframe
        {
            Channel = kf.TryGetProperty("channel", out var ch) ? ch.GetString() ?? "" : "",
            Time = kf.TryGetProperty("time", out var time) ? time.GetSingle() : 0f,
            Interpolation = kf.TryGetProperty("interpolation", out var interp) ? interp.GetString() ?? "linear" : "linear",
            Uniform = kf.TryGetProperty("uniform", out var u) && u.GetBoolean()
        };

        if (kf.TryGetProperty("data_points", out var dataPoints) && dataPoints.GetArrayLength() > 0)
        {
            var dp = dataPoints[0];
            if (dp.TryGetProperty("x", out var x) && dp.TryGetProperty("y", out var y) && dp.TryGetProperty("z", out var z))
            {
                float fx = ParseFloat(x);
                float fy = ParseFloat(y);
                float fz = ParseFloat(z);
                keyframe.Value = new Vector3(fx, fy, fz);
            }
        }

        return keyframe;
    }

    private static byte[] DecodeBase64Texture(string source)
    {
        const string prefix = "data:image/png;base64,";
        if (source.StartsWith(prefix))
            source = source[prefix.Length..];

        return Convert.FromBase64String(source);
    }

    private static float ParseFloat(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Number)
            return element.GetSingle();
        if (element.ValueKind == JsonValueKind.String)
        {
            string? s = element.GetString();
            if (float.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float result))
                return result;
        }
        return 0f;
    }
}
