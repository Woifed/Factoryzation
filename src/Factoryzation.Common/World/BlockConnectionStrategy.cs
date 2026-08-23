using System;

namespace Factoryzation.Common.World;

public abstract class BlockConnectionStrategy
{
    public abstract bool ConnectsTo(BlockId id);

    public bool[] GetConnections(
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz)
    {
        return
        [
            ConnectsTo(getWorldBlock(wx + 1, wy, wz)),
            ConnectsTo(getWorldBlock(wx - 1, wy, wz)),
            ConnectsTo(getWorldBlock(wx, wy + 1, wz)),
            ConnectsTo(getWorldBlock(wx, wy - 1, wz)),
            ConnectsTo(getWorldBlock(wx, wy, wz + 1)),
            ConnectsTo(getWorldBlock(wx, wy, wz - 1))
        ];
    }
}

public sealed class BranchConnectionStrategy : BlockConnectionStrategy
{
    public static readonly BranchConnectionStrategy Instance = new();

    public override bool ConnectsTo(BlockId id) => BlockClassifier.IsBranchLike(id);
}

public sealed class RootConnectionStrategy : BlockConnectionStrategy
{
    public static readonly RootConnectionStrategy Instance = new();

    public override bool ConnectsTo(BlockId id) => BlockClassifier.IsRootLike(id);
}

public static class ConnectionStrategies
{
    public static BlockConnectionStrategy For(BlockId blockId)
        => BlockClassifier.IsRoot(blockId) ? RootConnectionStrategy.Instance : BranchConnectionStrategy.Instance;
}
