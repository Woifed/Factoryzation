using System.Globalization;
using System.Numerics;
using Arch.Core;
using Arch.Core.Extensions;
using Factoryzation.Core.Ecs;
using Factoryzation.Core.Items;
using Factoryzation.Core.Math;
using Factoryzation.Core.World;
using Silk.NET.Input;
using Silk.NET.Maths;

namespace Factoryzation.Core.Engine;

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
		if (modeArg == "1" || modeArg == "creative")
		{
			SetGameMode(GameMode.Creative);
			_chat.AddMessage("Game mode set to creative", okColor, time);
		}
		else if (modeArg == "0" || modeArg == "survival")
		{
			SetGameMode(GameMode.Survival);
			_chat.AddMessage("Game mode set to survival", okColor, time);
		}
		else if (modeArg == "2" || modeArg == "spectator" || modeArg == "spec")
		{
			SetGameMode(GameMode.Spectator);
			_chat.AddMessage("Game mode set to spectator", okColor, time);
		}
		else
		{
			_chat.AddMessage("Unknown game mode: " + modeArg, errColor, time);
		}
	}

	private void SetGameMode(GameMode mode)
	{
		if (_gameMode != mode)
		{
			_gameMode = mode;
			_inventory.SetMode(mode);
			if (mode == GameMode.Creative)
			{
				_inventory.SetHotbarBlocks(new BlockId[9]
				{
					BlockId.Dustone,
					BlockId.Dirt,
					BlockId.Grass,
					BlockId.Wood,
					BlockId.Leaves,
					BlockId.Sand,
					BlockId.Glass,
					BlockId.Water,
					BlockId.DoorDown
				});
				_inventory.SetSlotItem(0, ItemId.MP5);
				_openStorage = CreativeStorage.Create();
			}
			else
			{
				_openStorage = null;
			}
			if (mode == GameMode.Spectator && _ecs != null)
				_ecs.SetPlayerFlying(true);
			else if (mode != GameMode.Spectator && _ecs != null)
				_ecs.SetPlayerFlying(false);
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
}
