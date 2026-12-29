using System;
using System.Numerics;
using Factoryzation.Common;
using Factoryzation.Common.Math;
using Factoryzation.Common.Ecs;
using Factoryzation.Common.World;
using Factoryzation.Game.Ecs;
using Factoryzation.Game.World;

namespace Factoryzation.Server.Hosting;

/// <summary>Итог серверной валидации ломания.</summary>
public readonly record struct BreakValidation(
    bool Allowed,
    int X, int Y, int Z,
    BlockId Block,
    BlockId Material);

/// <summary>
/// СЕРВЕР — валидация ломания блоков по Action(Break) от клиента.
/// Луч строится из СЕРВЕРНОЙ позиции/прицела игрока, дистанция ≤ 8,
/// проверяется breakable и защита «мировых» блоков (корни/дерево с корнями).
/// Само разрушение (с падением дерева) выполняет колбэк клиента-хоста.
/// </summary>
public sealed class HostBreakValidator
{
    private const float MaxBreakDistance = 8f;

    private readonly WorldFacade _ecs;
    private readonly Func<VoxelWorld?> _world;
    private readonly Func<int, GameMode> _actorMode;
    // Защита мировых блоков: общая для Action(Break) и прямых BlockChange,
    // чтобы клиент не мог обойти её обходным каналом.
    private readonly Func<BlockId, int, int, int, GameMode, bool> _isProtected;
    private readonly Action<int, int, int> _breakWithTreeFall;

    public HostBreakValidator(
        WorldFacade ecs,
        Func<VoxelWorld?> world,
        Func<int, GameMode> actorMode,
        Func<BlockId, int, int, int, GameMode, bool> isProtected,
        Action<int, int, int> breakWithTreeFall)
    {
        _ecs = ecs;
        _world = world;
        _actorMode = actorMode;
        _isProtected = isProtected;
        _breakWithTreeFall = breakWithTreeFall;
    }

    /// <summary>
    /// Валидирует и исполняет ломание. Возвращает данные для дропов
    /// (креатив дропов не создаёт — как и в одиночной игре).
    /// </summary>
    public BreakValidation ValidateAndBreak(int playerId)
    {
        var world = _world();
        if (world == null) return default;

        CEyePosition eye = _ecs.GetPlayerEyePosition(playerId);
        CMoveInput input = _ecs.GetPlayerInput(playerId);
        CGravity gravity = _ecs.GetPlayerGravity(playerId);
        Vector3 aimDir = CameraSyncSystem.GetOrientation(input, -gravity.Dir).Forward;
        Ray ray = new(eye.Value, aimDir, 6f);
        if (!world.Raycast(ray.Origin, ray.Direction, ray.MaxDistance, out var hitBlock, out _, out _))
            return default;

        Vector3 playerPos = _ecs.GetPlayerPosition(playerId);
        Vector3 blockCenter = new(hitBlock.X + 0.5f, hitBlock.Y + 0.5f, hitBlock.Z + 0.5f);
        if (Vector3.Distance(playerPos, blockCenter) > MaxBreakDistance)
            return default;

        BlockId block = world.GetBlock(hitBlock.X, hitBlock.Y, hitBlock.Z);
        if (!BlockRegistry.IsBreakable(block))
            return default;

        GameMode mode = _actorMode(playerId);
        if (_isProtected(block, hitBlock.X, hitBlock.Y, hitBlock.Z, mode))
            return default;

        BlockId broken = block;
        BlockId material = world.GetMaterial(hitBlock.X, hitBlock.Y, hitBlock.Z);
        _breakWithTreeFall(hitBlock.X, hitBlock.Y, hitBlock.Z);

        if (mode == GameMode.Creative)
            return default;

        return new BreakValidation(true, hitBlock.X, hitBlock.Y, hitBlock.Z, broken, material);
    }
}
