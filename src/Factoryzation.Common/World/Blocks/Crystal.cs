using System.Numerics;
using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Blocks;

using Factoryzation.Common.World.Strategies;

/// <summary>
/// Кристалл: декоративный блок, крепящийся к любой грани соседнего блока.
/// Ориентация (вариант 0..5) выбирается при установке по нормали грани:
/// 0 — на пол (+Y), 1 — под потолок (-Y), 2/3 — ±X, 4/5 — ±Z.
/// Геометрия — из Models/Crystal.bbmodel, запекается клиентом в
/// BlockModelGeometry; меш строит CrystalMeshStrategy. Текстура — загружается
/// через ModelTextureRegistry из модели (встроенная base64 или внешний файл),
/// НЕ тайл атласа. Цвет белый: текстура полноцветная, тинт в шейдере искажал бы её оттенки.
/// </summary>
public sealed class Crystal : BlockDefinition
{
    public override BlockData Data => new(BlockId.Crystal, "Crystal", false, true, 0.45f,
        Vector3.One,
        0, 0, 0,
        breakable: true, size: 1f, hasCollision: false);

    public override BlockHitbox Hitbox => CrystalHitbox.Instance;

    public override BlockMeshStrategy? MeshStrategy => CrystalMeshStrategy.Instance;
}
