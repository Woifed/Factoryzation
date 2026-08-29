using System;
using System.Collections.Generic;
using System.Numerics;
using Factoryzation.Common.Math;
using Factoryzation.Common.Networking;
using Factoryzation.Common.World;
using Factoryzation.Game.World;
using Factoryzation.Server.Networking;

namespace Factoryzation.Server.Hosting;

/// <summary>
/// СЕРВЕР — авторитетное применение BlockChange от клиентов.
/// Применяет изменение в серверных координатах (клиент шлёт свои
/// обфусцированные, но сервер решает, где реально менять мир), подавляет
/// повторную ретрансляцию через <see cref="BlockBroadcastSuppressor"/> и
/// рассылает изменение всем ОСТАЛЬНЫМ клиентам (их offset'ы прибавляются
/// per-recipient внутри peer). Дропы сломанного блока — через колбэк.
/// </summary>
public sealed class HostBlockChangeService
{
    private readonly VoxelWorld _world;
    private readonly MultiplayerPeer _peer;
    private readonly BlockBroadcastSuppressor _suppressor;
    private readonly Action<BlockId, Vector3, int> _spawnDrop;

    public HostBlockChangeService(
        VoxelWorld world,
        MultiplayerPeer peer,
        BlockBroadcastSuppressor suppressor,
        Action<BlockId, Vector3, int> spawnDrop)
    {
        _world = world;
        _peer = peer;
        _suppressor = suppressor;
        _spawnDrop = spawnDrop;
    }

    public void Apply(BlockChangePacket block)
    {
        BlockId oldBlock = _world.GetBlock(block.X, block.Y, block.Z);
        BlockId oldMaterial = _world.GetMaterial(block.X, block.Y, block.Z);

        _suppressor.Suppress(block.X, block.Y, block.Z);
        try
        {
            if (block.IsMaterial)
                _world.SetBlockMaterial(block.X, block.Y, block.Z, block.Block);
            else if (block.Variant != 0 || block.Block == BlockId.Air)
                _world.SetBlockWithVariant(block.X, block.Y, block.Z, block.Block, block.Variant);
            else
                _world.SetBlock(block.X, block.Y, block.Z, block.Block);
        }
        finally
        {
            _suppressor.TryConsume(block.X, block.Y, block.Z);
        }

        // Retransmit: остальные клиенты должны увидеть изменение у себя.
        _peer.SendBlockChange(new BlockChangePacket(block.PlayerId, block.X, block.Y, block.Z, block.Block, block.Variant, block.IsMaterial));

        // Дроп сломанного блока: только для реального «слома» (Air, не материал).
        if (block.Block == BlockId.Air && !block.IsMaterial)
        {
            Vector3 center = new(block.X + 0.5f, block.Y + 0.5f, block.Z + 0.5f);
            _spawnDrop(oldBlock, center, 1);
            if (BlockClassifier.IsCoverTarget(oldBlock) && oldMaterial != BlockId.Air)
                _spawnDrop(oldMaterial, center, 1);

            // Каскад: кристаллы, крепившиеся к удалённому блоку, обваливаются
            // (и сами могут держать следующие кристаллы). Удаление идёт через
            // SetBlock → OnWorldBlockChanged рассылает изменения клиентам сам.
            var pending = new Queue<Vector3Int>();
            pending.Enqueue(new Vector3Int(block.X, block.Y, block.Z));
            while (pending.Count > 0)
            {
                var removedCell = pending.Dequeue();
                foreach (var c in CrystalAttachment.FindSupportedCrystals(
                    removedCell.X, removedCell.Y, removedCell.Z, _world.GetBlock, _world.GetVariant))
                {
                    BlockId oldCrystal = _world.GetBlock(c.X, c.Y, c.Z);
                    _world.SetBlock(c.X, c.Y, c.Z, BlockId.Air);
                    Vector3 cc = new(c.X + 0.5f, c.Y + 0.5f, c.Z + 0.5f);
                    _spawnDrop(oldCrystal, cc, 1);
                    pending.Enqueue(c);
                }
            }
        }
    }
}
