using System.Runtime.CompilerServices;

namespace Factoryzation.Core.World;

public static class BlockClassifier
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsBranch(BlockId id)
        => id == BlockId.Branch || id == BlockId.Branch8 ||
           id == BlockId.Branch6 || id == BlockId.Branch4;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsRoot(BlockId id)
        => id == BlockId.Root || id == BlockId.Root8 ||
           id == BlockId.Root6 || id == BlockId.Root4;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsTrunk(BlockId id)
        => id == BlockId.Trunk16 || id == BlockId.Trunk14 ||
           id == BlockId.Trunk12 || id == BlockId.Trunk10 ||
           id == BlockId.Trunk8 || id == BlockId.Trunk4 ||
           id == BlockId.Wood;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsBranchOrRoot(BlockId id)
        => IsBranch(id) || IsRoot(id);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsTrunkOrBranch(BlockId id)
        => IsBranch(id) || IsTrunk(id);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsTrunkOrRoot(BlockId id)
        => IsRoot(id) || IsTrunk(id);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsBranchLike(BlockId id)
        => IsBranch(id) || IsTrunk(id);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsRootLike(BlockId id)
        => IsRoot(id) || IsTrunk(id);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsTreeWood(BlockId id)
        => IsBranchOrRoot(id) || IsTrunk(id);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsDoor(BlockId id)
        => id == BlockId.DoorDown || id == BlockId.DoorUp;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsFluid(BlockId id)
        => id == BlockId.Water || id == BlockId.Lava;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsReplaceable(BlockId id)
        => id == BlockId.Air || IsFluid(id);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsCoverTarget(BlockId id)
        => id == BlockId.Stair || id == BlockId.HorizontalPlate ||
           id == BlockId.VerticalPlate;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsCoverMaterial(BlockId id)
    {
        if (id == BlockId.Air || id == BlockId.Water || id == BlockId.Sapling ||
            id == BlockId.Wire || id == BlockId.Frame) return false;
        if (IsDoor(id) || IsBranchOrRoot(id) || IsTrunk(id)) return false;
        if (id == BlockId.ConveyorBelt || id == BlockId.Assembler) return false;
        if (IsCoverTarget(id)) return false;
        return BlockRegistry.IsSolid(id);
    }
}
