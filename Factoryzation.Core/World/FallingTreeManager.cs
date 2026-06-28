using System;
using System.Collections.Generic;
using System.Numerics;

namespace Factoryzation.Core.World;

public struct FallingBlock
{
    public Vector3 Position;
    public Vector3 OriginalPosition;
    public Vector3 Velocity;
    public Quaternion Rotation;
    public Vector3 RotationSpeed;
    public BlockId Block;
    public float LifeTime;
    public float MaxLife;
    public bool IsActive;
    public bool IsLeaf;
    public bool[] Connections;
}

public class FallingTreeManager
{
    private const float Gravity = -18f;
    private const float MaxLifeTime = 3.0f;
    private const float HorizontalImpulse = 5.0f;
    private const float InitialAngularVelocity = 0.3f;
    private const float AngularAcceleration = 2.0f;
    private const float GroundDelay = 2.0f;

    private readonly List<FallingBlock> _blocks = new();
    private readonly Random _rng = new();
    private int _pendingTrunkDrops;

    private Vector3 _breakPivot;
    private Vector3 _fallDirection;
    private float _currentAngle;
    private float _angularVelocity;
    private float _speedFactor;
    private bool _isFalling;
    private bool _isLanded;
    private float _groundTimer;

    public IReadOnlyList<FallingBlock> Blocks => _blocks;
    public int ActiveCount { get; private set; }

    public int ConsumeTrunkDrops()
    {
        int count = _pendingTrunkDrops;
        _pendingTrunkDrops = 0;
        return count;
    }

    public void TriggerTreeFall(int wx, int wy, int wz, VoxelWorld world)
    {
        BlockId brokenBlock = world.GetBlock(wx, wy, wz);

        if (BlockClassifier.IsRoot(brokenBlock))
        {
            world.SetBlock(wx, wy, wz, BlockId.Air);
            return;
        }

        if (!BlockClassifier.IsTreeWood(brokenBlock))
        {
            world.SetBlock(wx, wy, wz, BlockId.Air);
            return;
        }

        var collected = new List<(int X, int Y, int Z, BlockId Id)>();
        var visited = new HashSet<(int, int, int)>();

        CollectTreeBlocksAbove(wx, wy, wz, world, collected, visited);
        CollectLeavesAbove(wx, wy, wz, world, collected, visited);

        if (collected.Count <= 1)
        {
            _pendingTrunkDrops = 0;
            world.SetBlock(wx, wy, wz, BlockId.Air);
            return;
        }

        _pendingTrunkDrops = 0;
        for (int i = 0; i < collected.Count; i++)
        {
            if (BlockClassifier.IsTrunk(collected[i].Id))
                _pendingTrunkDrops++;
        }

        float fallDirX = (float)_rng.NextDouble() - 0.5f;
        float fallDirZ = (float)_rng.NextDouble() - 0.5f;
        float fallDirLen = MathF.Sqrt(fallDirX * fallDirX + fallDirZ * fallDirZ);
        if (fallDirLen < 0.01f)
        {
            fallDirX = 1f;
            fallDirZ = 0f;
        }
        else
        {
            fallDirX /= fallDirLen;
            fallDirZ /= fallDirLen;
        }

        _breakPivot = new Vector3(wx + 0.5f, wy + 0.5f, wz + 0.5f);
        _fallDirection = new Vector3(fallDirX, 0f, fallDirZ);
        _currentAngle = 0f;
        _speedFactor = 1.0f / MathF.Sqrt(collected.Count);
        _angularVelocity = InitialAngularVelocity * _speedFactor;
        _isFalling = true;
        _isLanded = false;
        _groundTimer = 0f;

        var connections = new List<bool[]>();
        for (int i = 0; i < collected.Count; i++)
        {
            var (bx, by, bz, blockId) = collected[i];
            if (BlockClassifier.IsBranch(blockId) || BlockClassifier.IsTrunk(blockId))
                connections.Add(MeshBuilder.GetBranchConnections(
                    (x, y, z) => world.GetBlock(x, y, z), bx, by, bz));
            else
                connections.Add(null!);
        }

        for (int i = 0; i < collected.Count; i++)
        {
            var (bx, by, bz, blockId) = collected[i];

            world.SetBlock(bx, by, bz, BlockId.Air);

            bool isLeaf = blockId == BlockId.Leaves;
            float lifeMult = isLeaf ? 0.7f : 1.0f;

            Vector3 blockPos = new Vector3(bx + 0.5f, by + 0.5f, bz + 0.5f);

            var block = new FallingBlock
            {
                Position = blockPos,
                OriginalPosition = blockPos,
                Velocity = Vector3.Zero,
                Rotation = Quaternion.Identity,
                RotationSpeed = Vector3.Zero,
                Block = blockId,
                LifeTime = 0f,
                MaxLife = MaxLifeTime * lifeMult,
                IsActive = true,
                IsLeaf = isLeaf,
                Connections = connections[i]
            };

            _blocks.Add(block);
        }

        ActiveCount = _blocks.Count;
    }

    private void CollectTreeBlocksAbove(int wx, int wy, int wz, VoxelWorld world,
        List<(int X, int Y, int Z, BlockId Id)> collected, HashSet<(int, int, int)> visited)
    {
        var stack = new Stack<(int, int, int)>();
        stack.Push((wx, wy, wz));

        while (stack.Count > 0)
        {
            var (cx, cy, cz) = stack.Pop();
            var key = (cx, cy, cz);
            if (!visited.Add(key)) continue;

            if (cy < wy) continue;

            BlockId id = world.GetBlock(cx, cy, cz);
            if (!BlockClassifier.IsTreeWood(id) || BlockClassifier.IsRoot(id)) continue;

            collected.Add((cx, cy, cz, id));

            for (int dy = 0; dy <= 2; dy++)
            {
                BlockId neighbor = world.GetBlock(cx, cy + dy, cz);
                if (BlockClassifier.IsTreeWood(neighbor) && !visited.Contains((cx, cy + dy, cz)))
                    stack.Push((cx, cy + dy, cz));
            }

            for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
            {
                if (dx == 0 && dz == 0) continue;
                BlockId neighbor = world.GetBlock(cx + dx, cy, cz + dz);
                if (BlockClassifier.IsTreeWood(neighbor) && !visited.Contains((cx + dx, cy, cz + dz)))
                    stack.Push((cx + dx, cy, cz + dz));
            }
        }
    }

    private void CollectLeavesAbove(int wx, int wy, int wz, VoxelWorld world,
        List<(int X, int Y, int Z, BlockId Id)> collected, HashSet<(int, int, int)> visited)
    {
        int woodCount = collected.Count;
        for (int i = 0; i < woodCount; i++)
        {
            var (cx, cy, cz, _) = collected[i];

            for (int dx = -4; dx <= 4; dx++)
            for (int dy = -3; dy <= 8; dy++)
            for (int dz = -4; dz <= 4; dz++)
            {
                int bx = cx + dx;
                int by = cy + dy;
                int bz = cz + dz;
                var key = (bx, by, bz);
                if (visited.Contains(key)) continue;

                BlockId id = world.GetBlock(bx, by, bz);
                if (id == BlockId.Leaves)
                {
                    collected.Add((bx, by, bz, id));
                    visited.Add(key);
                }
            }
        }
    }

    public void Update(float deltaTime, VoxelWorld world)
    {
        if (_isFalling && !_isLanded && _blocks.Count > 0)
        {
            _angularVelocity += AngularAcceleration * _speedFactor * deltaTime;
            _currentAngle += _angularVelocity * deltaTime;

            bool angleCapped = false;
            if (_currentAngle > MathF.PI * 0.5f)
            {
                _currentAngle = MathF.PI * 0.5f;
                angleCapped = true;
            }

            float cos = MathF.Cos(_currentAngle);
            float sin = MathF.Sin(_currentAngle);

            float axisX = -_fallDirection.Z;
            float axisZ = _fallDirection.X;

            for (int i = 0; i < _blocks.Count; i++)
            {
                if (!_blocks[i].IsActive) continue;

                var block = _blocks[i];
                block.LifeTime += deltaTime;

                Vector3 offset = block.OriginalPosition - _breakPivot;

                float kDotV = axisX * offset.X + axisZ * offset.Z;
                float crossX = -_fallDirection.X * offset.Y;
                float crossY = _fallDirection.X * offset.X + _fallDirection.Z * offset.Z;
                float crossZ = -_fallDirection.Z * offset.Y;

                float rotX = offset.X * cos + crossX * sin + axisX * kDotV * (1f - cos);
                float rotY = offset.Y * cos + crossY * sin;
                float rotZ = offset.Z * cos + crossZ * sin + axisZ * kDotV * (1f - cos);

                block.Position = _breakPivot + new Vector3(rotX, rotY, rotZ);

                block.Rotation = Quaternion.CreateFromAxisAngle(
                    new Vector3(-_fallDirection.Z, 0, _fallDirection.X),
                    _currentAngle);

                _blocks[i] = block;
            }

            bool shouldStop = angleCapped;

            if (!shouldStop)
            {
                for (int i = 0; i < _blocks.Count; i++)
                {
                    if (!_blocks[i].IsActive || _blocks[i].IsLeaf) continue;

                    int bx = (int)MathF.Floor(_blocks[i].Position.X);
                    int by = (int)MathF.Floor(_blocks[i].Position.Y);
                    int bz = (int)MathF.Floor(_blocks[i].Position.Z);

                    BlockId cell = world.GetBlock(bx, by, bz);
                    if (cell != BlockId.Air && cell != BlockId.Water)
                    {
                        shouldStop = true;
                        break;
                    }
                }
            }

            if (shouldStop)
            {
                _isLanded = true;
                _groundTimer = 0f;
            }
        }
        else if (_isLanded && _blocks.Count > 0)
        {
            _groundTimer += deltaTime;
            if (_groundTimer >= GroundDelay)
            {
                for (int i = 0; i < _blocks.Count; i++)
                {
                    if (_blocks[i].IsActive)
                    {
                        var b = _blocks[i];
                        b.IsActive = false;
                        _blocks[i] = b;
                    }
                }
            }
        }

        if (_isFalling)
        {
            bool allDone = true;
            for (int i = 0; i < _blocks.Count; i++)
            {
                if (_blocks[i].IsActive) { allDone = false; break; }
            }

            if (allDone || _blocks.Count == 0)
            {
                _blocks.Clear();
                _isFalling = false;
                _isLanded = false;
            }
        }

        ActiveCount = 0;
        for (int i = 0; i < _blocks.Count; i++)
        {
            if (_blocks[i].IsActive) ActiveCount++;
        }
    }

    public void Clear()
    {
        _blocks.Clear();
        _isFalling = false;
        _isLanded = false;
        ActiveCount = 0;
    }
}
