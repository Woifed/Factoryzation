using System.Globalization;
using System.Numerics;
using Arch.Core;
using Arch.Core.Extensions;
using Factoryzation.Common.Ecs;
using Factoryzation.Game.Ecs;
using Factoryzation.Common.Items;
using Factoryzation.Common.Math;
using Factoryzation.Common.World;
using Factoryzation.Common.World.Strategies;
using Factoryzation.Game.World;
using Silk.NET.Input;

namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

public partial class Game
{

	private void AddChatHistory(string command)
	{
		if (_chatHistory.Count != 0)
		{
			List<string> chatHistoryList = _chatHistory;
			if (!(chatHistoryList[chatHistoryList.Count - 1] != command))
			{
				return;
			}
		}
		_chatHistory.Add(command);
	}

	private void InsertSelectedSuggestion()
	{
		string input = _chat.Input;
		string[] suggestions = ChatCommands.GetSuggestions(input);
		if (suggestions.Length != 0)
		{
			int suggestionIndex = _chatSuggestionIndex;
			if (suggestionIndex < 0 || suggestionIndex >= suggestions.Length)
			{
				suggestionIndex = 0;
			}
			string suggestion = suggestions[suggestionIndex];
			int lastSpaceIndex = input.LastIndexOf(' ');
			string prefix = ((lastSpaceIndex >= 0) ? input.Substring(0, lastSpaceIndex + 1) : "");
			_chat.SetInput(prefix + suggestion);
			_chatSuggestionIndex = 0;
		}
	}


	private void ExecuteChatCommand(string raw)
	{
		string command = raw.Trim();
		if (command.Length == 0)
		{
			return;
		}
		float totalTime = _totalTime;
		Vector3 chatColor = new Vector3(0.7f, 0.7f, 0.35f);
		Vector3 okColor = new Vector3(0.4f, 1f, 0.4f);
		Vector3 errorColor = new Vector3(1f, 0.35f, 0.35f);
		Vector3 systemColor = new Vector3(0.85f, 0.85f, 0.85f);
		if (!command.StartsWith('/'))
		{
			_chat.AddMessage(command, systemColor, totalTime);
			if (_isMultiplayer && _multiplayer != null)
				_multiplayer.SendChat(command, _multiplayer.LocalPlayerId);
			return;
		}
		_chat.AddMessage(command, chatColor, totalTime);
		string[] tokens = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		if (tokens.Length == 0)
		{
			return;
		}
		string commandName = tokens[0].ToLowerInvariant();
		try
		{
			switch (commandName)
			{
			case "/weather":
				HandleWeatherCommand(tokens, okColor, errorColor, totalTime);
				break;
			case "/time":
				HandleTimeCommand(tokens, okColor, errorColor, totalTime);
				break;
			case "/gm":
				HandleGmCommand(tokens, okColor, errorColor, totalTime);
				break;
		case "/scale":
			HandleScaleCommand(tokens, okColor, errorColor, totalTime);
			break;
		case "/speed":
			HandleSpeedCommand(tokens, okColor, errorColor, totalTime);
			break;
		case "/gravity":
			HandleGravityCommand(tokens, okColor, errorColor, totalTime);
			break;
	case "/genworld":
		HandleGenWorldCommand(tokens, okColor, errorColor, totalTime);
		break;
	case "/tp":
		HandleTeleportCommand(tokens, okColor, errorColor, totalTime);
		break;
	default:
				_chat.AddMessage("Unknown command: " + commandName, errorColor, totalTime);
				break;
			}
		}
		catch (Exception ex)
		{
			_chat.AddMessage("Error: " + ex.Message, errorColor, totalTime);
		}
	}

	private void HandleWeatherCommand(string[] parts, Vector3 okColor, Vector3 errColor, float time)
	{
		if (parts.Length < 2)
		{
			_chat.AddMessage("Usage: /weather <clear|rain|thunder>", errColor, time);
			return;
		}
		string weatherName = parts[1].ToLowerInvariant();
		switch (weatherName)
		{
		case "clear":
			_weather = WeatherType.Clear;
			_chat.AddMessage("Weather set to clear", okColor, time);
			break;
		case "rain":
			_weather = WeatherType.Rain;
			_chat.AddMessage("Weather set to rain", okColor, time);
			break;
		case "thunder":
			_weather = WeatherType.Thunder;
			_chat.AddMessage("Weather set to thunder", okColor, time);
			break;
		case "superrain":
			_weather = WeatherType.SuperRain;
			_chat.AddMessage("Weather set to super rain", okColor, time);
			break;
		default:
			_chat.AddMessage("Unknown weather: " + weatherName, errColor, time);
			break;
		}
	}

	private void HandleTimeCommand(string[] parts, Vector3 okColor, Vector3 errColor, float time)
	{
		if (parts.Length < 3)
		{
			_chat.AddMessage("Usage: /time <speed|set> <value>", errColor, time);
			return;
		}
		string subcommand = parts[1].ToLowerInvariant();
		if (subcommand == "speed")
		{
			if (!float.TryParse(parts[2], CultureInfo.InvariantCulture, out var parsedSpeed) || parsedSpeed <= 0f)
			{
				_chat.AddMessage("Invalid speed. Use a positive number, e.g. /time speed 2", errColor, time);
				return;
			}
			_dayTimeMultiplier = parsedSpeed;
			_chat.AddMessage($"Time speed set to {parsedSpeed}x", okColor, time);
		}
		else if (subcommand == "set")
		{
			string timeString = parts[2];
			if (timeString.Length != 4 || !int.TryParse(timeString, out var parsedTime) || parsedTime < 0 || parsedTime > 2359)
			{
				_chat.AddMessage("Invalid time. Use HHMM, e.g. /time set 1000 or /time set 0300", errColor, time);
				return;
			}
			int hours = parsedTime / 100;
			int minutes = parsedTime % 100;
			if (hours >= 24 || minutes >= 60)
			{
				_chat.AddMessage("Invalid time. Hours must be 00-23, minutes 00-59", errColor, time);
				return;
			}
			_dayTime = (float)hours + (float)minutes / 60f;
			_chat.AddMessage($"Time set to {hours:D2}:{minutes:D2}", okColor, time);
		}
		else
		{
			_chat.AddMessage("Unknown time subcommand: " + subcommand, errColor, time);
		}
	}

	private void HandleGmCommand(string[] parts, Vector3 okColor, Vector3 errColor, float time)
	{
		if (parts.Length < 2)
		{
			_chat.AddMessage("Usage: /gm <0|1|2>", errColor, time);
			return;
		}
		string modeArg = parts[1].ToLowerInvariant();
		GameMode target;
		if (modeArg == "1" || modeArg == "creative")
			target = GameMode.Creative;
		else if (modeArg == "0" || modeArg == "survival")
			target = GameMode.Survival;
		else if (modeArg == "2" || modeArg == "spectator" || modeArg == "spec")
			target = GameMode.Spectator;
		else
		{
			_chat.AddMessage("Unknown game mode: " + modeArg, errColor, time);
			return;
		}
		if (_isMultiplayer && _multiplayer != null && !_isHost)
		{
			// Клиент НЕ меняет режим сам: только просит сервер. Применение
			// произойдёт из авторитетного GameModeSet (иначе взломанный
			// клиент назначал бы себе креатив без ведома сервера).
			_multiplayer.SendGameModeRequest(target);
			_chat.AddMessage("Requested game mode " + target + " from server", okColor, time);
			return;
		}
		SetGameMode(target);
		_chat.AddMessage("Game mode set to " + target, okColor, time);
	}

	private void SetGameMode(GameMode mode)
	{
		if (_gameMode != mode)
		{
			_gameMode = mode;
			// Wireframe (F3+V) разрешён только в креативе.
			if (mode != GameMode.Creative && _wireframeMode)
			{
				_wireframeMode = false;
				_renderer?.SetWireframeMode(false);
				if (_weaponRenderer != null)
					_weaponRenderer.WireframeMode = false;
			}
			_inventory.SetMode(mode);
			if (mode == GameMode.Creative)
			{
				_openStorage = CreativeStorage.Create();
			}
			else
			{
				_openStorage = null;
			}
			if (_ecs != null)
			{
				int localId = _isMultiplayer && _multiplayer != null ? _multiplayer.LocalPlayerId : 0;
				if (mode == GameMode.Spectator)
					_ecs.SetPlayerFlying(true);
				else if (mode == GameMode.Survival)
					_ecs.SetPlayerFlying(false);
				_ecs.SetPlayerNoClip(localId, mode == GameMode.Spectator);
				// Хост — владелец режимов: свой режим он применил локально и
				// теперь рассылает авторитетное значение клиентам.
				if (_isMultiplayer && _isHost && _multiplayer != null)
				{
					_gameModeAuthority?.AssignInitial(localId, mode);
					_multiplayer.SendGameModeSet(localId, mode);
				}
			}
		}
	}

	private void HandleScaleCommand(string[] parts, Vector3 okColor, Vector3 errColor, float time)
	{
		if (parts.Length < 3 || !parts[1].Equals("set", StringComparison.OrdinalIgnoreCase))
		{
			_chat.AddMessage("Usage: /scale set <value>  (cm, e.g. 180  |  multiplier, e.g. 2x)", errColor, time);
			return;
		}
		string valueText = parts[2];
		float scaleMult;
		if (valueText.EndsWith("x", StringComparison.OrdinalIgnoreCase))
		{
			string numText = valueText.Substring(0, valueText.Length - 1);
			if (!float.TryParse(numText, CultureInfo.InvariantCulture, out var parsedMult) || parsedMult <= 0f)
			{
				_chat.AddMessage("Invalid multiplier. Use e.g. /scale set 2x", errColor, time);
				return;
			}
			scaleMult = parsedMult;
		}
		else
		{
			if (!float.TryParse(valueText, CultureInfo.InvariantCulture, out var parsedCm) || parsedCm <= 0f)
			{
				_chat.AddMessage("Invalid height. Use cm (e.g. /scale set 180) or multiplier (e.g. /scale set 2x)", errColor, time);
				return;
			}
			scaleMult = parsedCm / 180f;
		}
		Entity entity = _ecs.GetPlayerEntity();
		if (entity.IsAlive())
		{
			CPlayerScale component = entity.Get<CPlayerScale>()with
			{
				Value = scaleMult
			};
			entity.Set<CPlayerScale>(component);
			_chat.AddMessage($"Scale set to {scaleMult:F2}x ({scaleMult * 180f:F0} cm)", okColor, time);
		}
	}

	private void HandleSpeedCommand(string[] parts, Vector3 okColor, Vector3 errColor, float time)
	{
		if (parts.Length < 2)
		{
			_chat.AddMessage("Usage: /speed <value>  (e.g. /speed 2  |  /speed 2x  |  /speed 0.5)", errColor, time);
			return;
		}
		string valueText = parts[1];
		float speedMult;
		if (valueText.EndsWith("x", StringComparison.OrdinalIgnoreCase))
		{
			string numText = valueText.Substring(0, valueText.Length - 1);
			if (!float.TryParse(numText, CultureInfo.InvariantCulture, out var parsedMult) || parsedMult <= 0f)
			{
				_chat.AddMessage("Invalid multiplier. Use e.g. /speed 2x", errColor, time);
				return;
			}
			speedMult = parsedMult;
		}
		else
		{
			if (!float.TryParse(valueText, CultureInfo.InvariantCulture, out var parsedSpeed) || parsedSpeed <= 0f)
			{
				_chat.AddMessage("Invalid speed. Use a positive number, e.g. /speed 2", errColor, time);
				return;
			}
			speedMult = parsedSpeed;
		}
		_playerSpeedMultiplier = speedMult;
		_chat.AddMessage($"Player speed multiplier set to {speedMult:F2}x", okColor, time);
	}

	// Состояние предгенерации мира (/genworld).
	private bool _pregenActive;
	private int _pregenLastDone;
	private float _pregenLastSampleTime;
	private float _pregenEta = -1f;
	private const string PregenChatKey = "genworld";

	private void HandleGenWorldCommand(string[] parts, Vector3 okColor, Vector3 errColor, float time)
	{
		if (_world == null || _ecs == null)
		{
			_chat.AddMessage("World is not loaded", errColor, time);
			return;
		}

		// /genworld stop — отменить запущенную предгенерацию.
		if (parts.Length >= 2 && parts[1].Equals("stop", StringComparison.OrdinalIgnoreCase))
		{
			if (!_world.IsPregenerating)
			{
				_chat.AddMessage("No world pregeneration is running", errColor, time);
				return;
			}
			_world.StopPregeneration();
			return;
		}

		if (_world.IsPregenerating)
		{
			_chat.AddMessage("Pregeneration is already running — /genworld stop to cancel", errColor, time);
			return;
		}

		if (parts.Length < 2
			|| !int.TryParse(parts[1], CultureInfo.InvariantCulture, out int count)
			|| count <= 0)
		{
			_chat.AddMessage("Usage: /genworld <chunks> | /genworld stop   (e.g. /genworld 256)", errColor, time);
			return;
		}

		if (count > 100000)
		{
			_chat.AddMessage("Too many chunks (max 100000)", errColor, time);
			return;
		}

		var centerChunk = _ecs.GetPlayerPosition().ToChunkCoords(VoxelWorld.ChunkSize);
		_world.StartPregeneration(count, centerChunk);

		if (!_world.IsPregenerating)
		{
			_chat.AddMessage("Nothing to generate — all chunks around you are already loaded", okColor, time);
			return;
		}

		_pregenActive = true;
		_pregenLastDone = 0;
		_pregenLastSampleTime = time;
		_pregenEta = -1f;
		var (done, total) = _world.PregenProgress;
		_chat.AddOrUpdateMessage(PregenChatKey, $"Generating world: 0/{total} chunks (0%)", okColor, time);
	}

	// Вызывается из Game.Update: двигает live-строку прогресса в чате и
	// переводит её в финальное сообщение, когда предгенерация закончилась.
	private void UpdatePregenProgress()
	{
		if (_world == null) return;

		if (!_world.IsPregenerating)
		{
			if (_pregenActive)
			{
				_pregenActive = false;
				var (done, total) = _world.PregenProgress;
				string finalText = done >= total
					? $"World pregeneration complete: {total} chunks"
					: $"World pregeneration stopped: {done}/{total} chunks";
				_chat.AddOrUpdateMessage(PregenChatKey, finalText, new Vector3(0.4f, 1f, 0.4f), _totalTime);
				_chat.ReleaseMessage(PregenChatKey);
				_pregenEta = -1f;
			}
			return;
		}

		var (doneNow, totalNow) = _world.PregenProgress;

		// Скорость (чанков/с) по скользящему окну, ETA — с экспоненциальным
		// сглаживанием, чтобы цифры не дёргались от кадра к кадру.
		float dt = _totalTime - _pregenLastSampleTime;
		if (dt >= 0.5f)
		{
			float rate = (doneNow - _pregenLastDone) / dt;
			if (rate > 0.01f)
			{
				float eta = (totalNow - doneNow) / rate;
				_pregenEta = _pregenEta < 0f ? eta : _pregenEta * 0.7f + eta * 0.3f;
			}
			_pregenLastDone = doneNow;
			_pregenLastSampleTime = _totalTime;
		}

		int pct = totalNow > 0 ? (int)(100f * doneNow / totalNow) : 100;
		string etaText = _pregenEta >= 0f ? $", ~{(int)_pregenEta}s left" : "";
		_chat.AddOrUpdateMessage(PregenChatKey,
			$"Generating world: {doneNow}/{totalNow} chunks ({pct}%{etaText}) — /genworld stop to cancel",
			new Vector3(0.4f, 1f, 0.4f), _totalTime);
	}

	private void HandleGravityCommand(string[] parts, Vector3 okColor, Vector3 errColor, float time)
	{
		if (parts.Length < 2)
		{
			_chat.AddMessage("Usage: /gravity <down|up|north|south|east|west>", errColor, time);
			return;
		}
		string dirArg = parts[1].ToLowerInvariant();
		GravityDirection dir;
		Vector3 gravityVec;
		switch (dirArg)
		{
		case "down":
			dir = GravityDirection.Down;
			gravityVec = new Vector3(0f, -1f, 0f);
			break;
		case "up":
			dir = GravityDirection.Up;
			gravityVec = new Vector3(0f, 1f, 0f);
			break;
		case "north":
			dir = GravityDirection.North;
			gravityVec = new Vector3(0f, 0f, -1f);
			break;
		case "south":
			dir = GravityDirection.South;
			gravityVec = new Vector3(0f, 0f, 1f);
			break;
		case "east":
			dir = GravityDirection.East;
			gravityVec = new Vector3(1f, 0f, 0f);
			break;
		case "west":
			dir = GravityDirection.West;
			gravityVec = new Vector3(-1f, 0f, 0f);
			break;
		default:
			_chat.AddMessage("Unknown gravity direction: " + dirArg, errColor, time);
			return;
		}
		Entity entity = _ecs.GetPlayerEntity();
		if (entity.IsAlive())
		{
			CGravity gravity = entity.Get<CGravity>() with { Dir = gravityVec, Current = dir };
			entity.Set<CGravity>(gravity);
			_chat.AddMessage($"Gravity set to {dirArg}", okColor, time);
		}
	}

	private void HandleTeleportCommand(string[] parts, Vector3 okColor, Vector3 errColor, float time)
	{
		if (_ecs == null)
		{
			_chat.AddMessage("World is not loaded", errColor, time);
			return;
		}
		if (parts.Length < 4)
		{
			_chat.AddMessage("Usage: /tp <x> <y> <z>", errColor, time);
			return;
		}
		if (!float.TryParse(parts[1], CultureInfo.InvariantCulture, out float x)
			|| !float.TryParse(parts[2], CultureInfo.InvariantCulture, out float y)
			|| !float.TryParse(parts[3], CultureInfo.InvariantCulture, out float z))
		{
			_chat.AddMessage("Invalid coordinates. Use numbers, e.g. /tp 100 64 -200", errColor, time);
			return;
		}
		int localId = _isMultiplayer && _multiplayer != null ? _multiplayer.LocalPlayerId : 0;
		_ecs.SetPlayerPosition(localId, new Vector3(x, y, z));
		_chat.AddMessage($"Teleported to {x:F1} {y:F1} {z:F1}", okColor, time);
	}
}
