using System;
using System.Collections.Generic;
using System.Numerics;
using Factoryzation.Common.Ecs;
using Factoryzation.Common.Networking;
using Factoryzation.Common.Items;
using Factoryzation.Common.Math;
using Factoryzation.Game.Ecs;
using Factoryzation.Common.World;
using Factoryzation.Game.World;
using Factoryzation.Server.Networking;

namespace Factoryzation.Server.Hosting;

/// <summary>Результат авторитетного выстрела: чем закончился рейкаст хоста.
/// <see cref="Alive"/>=false — стрелок мёртв, пакет игнорируется целиком.</summary>
public readonly record struct ShotResolution(
    bool Alive,
    bool Hit,
    int VictimId,
    float Damage,
    Vector3 Origin,
    Vector3 Direction,
    Vector3 TraceEnd);

/// <summary>
/// СЕРВЕР — авторитетное разрешение выстрелов.
/// Игнорирует клиентские origin/direction: луч строится из серверного
/// состояния стрелка (глаза + прицел). Жертвы отматываются на момент
/// выстрела (lag compensation по истории позиций), стены блокируют попадания.
/// Применяет урон и рассылает Damage/Death; визуал (трассеры, локальные
/// сообщения) остаётся в клиенте через колбэки.
/// </summary>
public sealed class HostShotResolver
{
    private const float MaxHistorySeconds = 1.0f;
    private const float MaxShotDistance = 1000f;

    private readonly WorldFacade _ecs;
    private readonly Func<VoxelWorld?> _world;
    private readonly MultiplayerPeer _peer;
    // playerId → история снимков (время, позиция, высота, ширина).
    private readonly Dictionary<int, List<(float Time, Vector3 Pos, float Height, float Width)>> _history = new();

    /// <summary>Урон засчитан локальному игроку-хосту (для его UI-сообщения).</summary>
    public Action<DamagePacket>? LocalDamageApplied { get; set; }
    /// <summary>Кто-то умер от выстрела (после применения урона).</summary>
    public Action<int, int>? PlayerKilled { get; set; }

    public HostShotResolver(WorldFacade ecs, Func<VoxelWorld?> world, MultiplayerPeer peer)
    {
        _ecs = ecs;
        _world = world;
        _peer = peer;
    }

    /// <summary>Записать снимок позиции игрока для лаг-компенсации (каждый тик).</summary>
    public void Record(int playerId, float time, Vector3 pos, float height, float width)
    {
        if (!_history.TryGetValue(playerId, out var list))
        {
            list = new List<(float, Vector3, float, float)>();
            _history[playerId] = list;
        }
        list.Add((time, pos, height, width));
        while (list.Count > 0 && time - list[0].Time > MaxHistorySeconds)
            list.RemoveAt(0);
    }

    public void RemovePlayer(int playerId) => _history.Remove(playerId);

    /// <summary>Авторитетно разрешить выстрел: урон применяется здесь.</summary>
    public ShotResolution Resolve(ShotPacket shot, float serverTime)
    {
        if (_ecs.IsPlayerDead(shot.ShooterId))
            return new ShotResolution(false, false, -1, 0f, default, default, default);

        // Серверный луч: полностью игнорируем слова клиента о позиции/прицеле.
        CEyePosition shooterEye = _ecs.GetPlayerEyePosition(shot.ShooterId);
        CMoveInput shooterInput = _ecs.GetPlayerInput(shot.ShooterId);
        Vector3 origin = shooterEye.Value;
        Vector3 direction = WorldFacade.GetAimDirection(shooterInput.Yaw, shooterInput.Pitch, -_ecs.GetPlayerGravity(shot.ShooterId).Dir);

        // Момент выстрела с точки зрения хоста: текущее время минус половина RTT.
        float shotTime = serverTime - shot.Rtt * 0.0005f;
        if (shotTime < 0f) shotTime = 0f;

        float bestT = float.PositiveInfinity;
        int hitId = -1;
        foreach (var kv in _ecs.Players)
        {
            if (kv.Key == shot.ShooterId) continue;
            if (_ecs.IsPlayerDead(kv.Key)) continue;
            AABB box = GetHistoricalHitbox(kv.Key, shotTime);
            if (box.Min == box.Max) continue;
            if (!box.Raycast(origin, direction, MaxShotDistance, out float t, out _)) continue;
            // Стены блокируют: игроки за твёрдыми блоками неуязвимы.
            var w = _world();
            if (w != null && w.Raycast(origin, direction, t - 0.01f, out _, out _, out _))
                continue;
            if (t < bestT)
            {
                bestT = t;
                hitId = kv.Key;
            }
        }

        if (hitId < 0)
            return new ShotResolution(false, false, -1, 0f, default, default, default);

        float dmg = ItemRegistry.Get(shot.WeaponId).Damage;
        bool wasAlive = !_ecs.IsPlayerDead(hitId);
        _ecs.ApplyPlayerDamage(hitId, dmg);
        _peer.SendDamage(hitId, dmg, shot.ShooterId);
        if (hitId == _peer.LocalPlayerId)
            LocalDamageApplied?.Invoke(new DamagePacket(hitId, dmg, shot.ShooterId));
        if (wasAlive && _ecs.IsPlayerDead(hitId))
        {
            _peer.SendDeath(hitId, shot.ShooterId);
            PlayerKilled?.Invoke(hitId, shot.ShooterId);
        }

        return new ShotResolution(true, true, hitId, dmg, origin, direction, origin + direction * bestT);
    }

    private AABB GetHistoricalHitbox(int playerId, float time)
    {
        if (_history.TryGetValue(playerId, out var list) && list.Count > 0)
        {
            (float t, Vector3 pos, float height, float width) best = list[0];
            foreach (var snap in list)
            {
                if (snap.Time <= time) best = snap;
                else break;
            }
            return CollisionSystem.GetBoundingBox(best.pos, best.width, best.height);
        }
        return _ecs.GetPlayerHitbox(playerId);
    }
}
