using Factoryzation.Common.World.Blocks;

namespace Factoryzation.Common.World;

/// <summary>
/// Явный реестр всех определений блоков. Новый блок обязан быть добавлен
/// сюда — компилятор и код-ревью контролируют полноту лучше, чем
/// рефлексивное сканирование сборки, которое молча пропускало бы
/// определения из других сборок.
/// </summary>
public static class AllBlocks
{
    public static readonly BlockDefinition[] Definitions =
    [
        new Air(),
        new Dustone(),
        new Dirt(),
        new Grass(),
        new Wood(),
        new Leaves(),
        new Sand(),
        new Water(),
        new IronOre(),
        new CoalOre(),
        new CopperOre(),
        new FactoryBlock(),
        new ConveyorBelt(),
        new Assembler(),
        new Glass(),
        new Branch(),
        new Sapling(),
        new Trunk16(),
        new Trunk14(),
        new Trunk12(),
        new Trunk10(),
        new Trunk8(),
        new Trunk4(),
        new Branch8(),
        new Branch6(),
        new Branch4(),
        new Stair(),
        new HorizontalPlate(),
        new VerticalPlate(),
        new Wire(),
        new Root(),
        new Root8(),
        new Root6(),
        new Root4(),
        new DoorDown(),
        new DoorUp(),
        new Frame(),
        new Lava(),
        new SmallRock6(),
        new Lantern(),
        new Crystal()
    ];
}
