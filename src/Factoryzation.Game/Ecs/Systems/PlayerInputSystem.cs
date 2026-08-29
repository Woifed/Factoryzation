using System.Numerics;
using Arch.Core;
using ArchWorld = Arch.Core.World;
using Factoryzation.Common.Math;

namespace Factoryzation.Game.Ecs;

using Factoryzation.Common.Ecs;

/// <summary>
/// Сырой опрос устройств за кадр — заполняется клиентским слоем
/// (Factoryzation.Client), никаких решений о геймплее не содержит.
/// </summary>
public readonly record struct InputSnapshot(
    Vector3 MoveDirection,
    bool SpaceHeld,
    bool SpacePressed,
    bool SprintHeld,
    bool CrouchHeld,
    bool CreativeMode,
    bool SpectatorMode,
    float Yaw,
    float Pitch);

/// <summary>
/// Переводит сырой ввод в <see cref="CMoveInput"/> локального игрока:
/// состояние полёта (двойной пробел в креативе, форс-полёт наблюдателя),
/// вертикальные кнопки полёта и перки брони. Единственная точка,
/// где устройство-ввод превращается в ECS-состояние.
/// </summary>
public static class PlayerInputSystem
{
    private const double FlyToggleWindow = 0.3;
    private static float _flyToggleWindow;

    private static readonly QueryDescription PlayerQuery = new QueryDescription()
        .WithAll<CPlayerTag, CMoveInput, CVelocity, CPhysics, CParkour, CArmor>()
        .WithNone<CRemotePlayer>();

    /// <summary>Перки брони; выполняется каждый кадр независимо от ввода.</summary>
    public static void Update(ArchWorld world, float dt)
    {
        world.Query(in PlayerQuery, (Entity entity, ref CMoveInput input, ref CVelocity vel, ref CPhysics phys, ref CParkour parkour, ref CArmor armor) =>
        {
            armor.ToolSpeedMultiplier = armor.Type == ArmorType.Mining ? 2.0f : 1.0f;
            parkour.MaxJumps = armor.Type == ArmorType.Parkour ? 2 : 1;
        });
    }

    /// <summary>
    /// Применить снимок ввода к локальному игроку и вернуть итоговый
    /// <see cref="CMoveInput"/> (клиент отправляет его по сети).
    /// <paramref name="allowWrite"/>=false имитирует паузу/смерть:
    /// состояние сущности не трогается, но результат всё же возвращается.
    /// </summary>
    public static CMoveInput ApplyLocalInput(ArchWorld world, in InputSnapshot snapshot, float dt, bool allowWrite)
    {
        var s = snapshot;
        _flyToggleWindow = MathF.Max(0f, _flyToggleWindow - dt);

        CMoveInput result = default;
        Entity localEntity = default;
        bool found = false;
        bool flyHeld = false;

        world.Query(in PlayerQuery, (Entity entity, ref CParkour parkour) =>
        {
            if (found) return;
            found = true;
            localEntity = entity;

            // Креатив: двойной пробел переключает полёт (вход только из Normal,
            // выход — только из Flying, чтобы не ломать WallRunning).
            if (s.CreativeMode && !s.SpectatorMode && s.SpacePressed)
            {
                if (_flyToggleWindow > 0f)
                {
                    if (parkour.State == PlayerMovementState.Flying)
                        MovementState.Exit(ref parkour);
                    else if (parkour.State == PlayerMovementState.Normal)
                        MovementState.TryEnter(ref parkour, PlayerMovementState.Flying);
                    _flyToggleWindow = 0f;
                }
                else
                {
                    _flyToggleWindow = (float)FlyToggleWindow;
                }
            }

            // Наблюдатель обязан летать всегда.
            if (s.SpectatorMode && parkour.State != PlayerMovementState.Flying)
                MovementState.TryEnter(ref parkour, PlayerMovementState.Flying);

            flyHeld = s.SpectatorMode || parkour.State == PlayerMovementState.Flying;
        });

        if (!found) return default;

        result = new CMoveInput
        {
            MoveDirection = s.MoveDirection,
            JumpPressed = false,
            SprintHeld = s.SprintHeld,
            CrouchHeld = s.CrouchHeld,
            FlyHeld = flyHeld,
            FlyUpHeld = flyHeld && s.SpaceHeld,
            FlyDownHeld = flyHeld && s.CrouchHeld,
            Yaw = s.Yaw,
            Pitch = s.Pitch
        };
        if (allowWrite)
            world.Set(localEntity, result);
        return result;
    }
}
