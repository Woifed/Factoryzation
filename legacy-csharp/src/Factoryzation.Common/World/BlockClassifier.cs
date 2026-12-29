using System.Runtime.CompilerServices;

namespace Factoryzation.Common.World;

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
    public static bool IsRock(BlockId id)
        => id == BlockId.SmallRock6;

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

    // TODO: Добавить Мультиблоки, чтобы не было DoorUp и DoorDown, а только один тип блока, Door.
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

    /// <summary>
    /// A block is transparent for meshing purposes when it is air or flagged
    /// transparent in its definition. Drives face-culling decisions.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsTransparent(BlockId id)
        => id == BlockId.Air || BlockRegistry.IsTransparent(id);

    /// <summary>
    /// Size (in block units, 0..1) that a neighbor block occupies along the
    /// axis perpendicular to the given face. Used to decide whether the
    /// neighbor fully covers this block's face.
    /// </summary>
    public static float GetAxisSize(BlockId id, int face)
    {
        if (id == BlockId.HorizontalPlate) return face is 2 or 3 ? 0.5f : 1.0f;
        if (id == BlockId.VerticalPlate) return face is 0 or 1 ? 0.5f : 1.0f;
        return BlockRegistry.GetSize(id);
    }

    /// <summary>
    /// Whether a solid neighbor block fills the plane perpendicular to the
    /// given face, so this block's face against it can be culled.
    /// </summary>
    public static bool NeighborFillsPerpendicular(BlockId neighbor, int face)
    {
        if (neighbor == BlockId.Stair) return false;
        if (neighbor == BlockId.HorizontalPlate) return face is 2 or 3;
        if (neighbor == BlockId.VerticalPlate) return face is 0 or 1;
        if (neighbor == BlockId.Wire) return false;
        if (IsBranchOrRoot(neighbor)) return false;
        if (IsDoor(neighbor)) return false;
        if (BlockRegistry.GetSize(neighbor) >= 1.0f) return true;
        if (BlockRegistry.GetScaleWidthOnly(neighbor)) return face is 2 or 3;
        return false;
    }
}
