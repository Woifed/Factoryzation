using Factoryzation.Common;
using Factoryzation.Game.Ecs;
using Factoryzation.Server.Networking;

namespace Factoryzation.Server.Hosting;

/// <summary>
/// СЕРВЕР — авторитет режимов игроков. Единственная точка изменения режима
/// на хосте: серверный реестр, физические следствия (полёт/ноклип),
/// инвентарь по режиму и рассылка авторитетного GameModeSet клиентам.
/// Клиент применяет только ответный пакет — локальная смена запрещена.
/// </summary>
public sealed class HostGameModeAuthority
{
    private readonly WorldFacade _ecs;
    private readonly MultiplayerPeer _peer;
    private readonly Action<int, GameMode> _setupInventory;
    private readonly Dictionary<int, GameMode> _modes = new();

    public HostGameModeAuthority(WorldFacade ecs, MultiplayerPeer peer, Action<int, GameMode> setupInventory)
    {
        _ecs = ecs;
        _peer = peer;
        _setupInventory = setupInventory;
    }

    /// <summary>Стартовый режим нового подключения (решение сервера).</summary>
    public void AssignInitial(int playerId, GameMode mode) => _modes[playerId] = mode;

    /// <summary>Сменить режим игрока (авторитетно). Игнорирует повторы.</summary>
    public void Change(int playerId, GameMode mode, GameMode localPlayerMode, int localPlayerId)
    {
        if (!_ecs.PlayerExists(playerId)) return;
        if (Resolve(playerId, localPlayerMode, localPlayerId) == mode) return;
        _modes[playerId] = mode;

        bool canFly = AllowsFlight(mode);
        if (!canFly)
        {
            // Лишаем полёта немедленно: «зависший» в воздухе игрок на сервере
            // продолжал бы летать против нового режима.
            _ecs.SetPlayerFlying(playerId, false);
        }
        else if (mode == GameMode.Spectator)
        {
            // Наблюдатель обязан летать: иначе упал бы сквозь мир.
            _ecs.SetPlayerFlying(playerId, true);
        }
        _ecs.SetPlayerNoClip(playerId, mode == GameMode.Spectator);
        // Инвентарь подчиняется режиму: SetMode + стандартный набор при
        // первом креативе, затем снапшот клиенту.
        _setupInventory(playerId, mode);

        _peer.SendGameModeSet(playerId, mode);
    }

    /// <summary>Режим с точки зрения хоста. Локальный игрок хоста живёт в
    /// поле <paramref name="localPlayerMode"/>, остальные — в реестре.</summary>
    public GameMode Resolve(int playerId, GameMode localPlayerMode, int localPlayerId)
    {
        if (playerId == localPlayerId) return localPlayerMode;
        return _modes.TryGetValue(playerId, out var m) ? m : GameMode.Survival;
    }

    public bool Remove(int playerId) => _modes.Remove(playerId);

    public static bool AllowsFlight(GameMode mode)
        => mode == GameMode.Creative || mode == GameMode.Spectator;
}
