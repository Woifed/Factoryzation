using System.Numerics;
using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Blocks;

using Factoryzation.Common.World.Strategies;

// TODO: Добавить Мультиблоки, чтобы не было DoorUp и DoorDown, а только один тип блока, Door.
public sealed class DoorDown : BlockDefinition
{
    public override BlockData Data => new(BlockId.DoorDown, "Door Down", false, true, 1.5f, Vector3.One, AtlasConfig.DoorDownTex, AtlasConfig.DoorDownTex, AtlasConfig.DoorDownTex);

    public override BlockHitbox Hitbox => DoorHitbox.Instance;
    public override BlockMeshStrategy? MeshStrategy => new DoorMeshStrategy();
}
