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
			List<string> chatHistory = _chatHistory;
			if (!(chatHistory[chatHistory.Count - 1] != command))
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
			int num = _chatSuggestionIndex;
			if (num < 0 || num >= suggestions.Length)
			{
				num = 0;
			}
			string text = suggestions[num];
			int num2 = input.LastIndexOf(' ');
			string text2 = ((num2 >= 0) ? input.Substring(0, num2 + 1) : "");
			_chat.SetInput(text2 + text);
			_chatSuggestionIndex = 0;
		}
	}


	private void ExecuteChatCommand(string raw)
	{
		string text = raw.Trim();
		if (text.Length == 0)
		{
			return;
		}
		float totalTime = _totalTime;
		Vector3 color = new Vector3(0.7f, 0.7f, 0.35f);
		Vector3 okColor = new Vector3(0.4f, 1f, 0.4f);
		Vector3 vector = new Vector3(1f, 0.35f, 0.35f);
		Vector3 color2 = new Vector3(0.85f, 0.85f, 0.85f);
		if (!text.StartsWith('/'))
		{
			_chat.AddMessage(text, color2, totalTime);
			if (_isMultiplayer && _multiplayer != null)
				_multiplayer.SendChat(text, _multiplayer.LocalPlayerId);
			return;
		}
		_chat.AddMessage(text, color, totalTime);
		string[] array = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		if (array.Length == 0)
		{
			return;
		}
		string text2 = array[0].ToLowerInvariant();
		try
		{
			switch (text2)
			{
			case "/weather":
				HandleWeatherCommand(array, okColor, vector, totalTime);
				break;
			case "/time":
				HandleTimeCommand(array, okColor, vector, totalTime);
				break;
			case "/gm":
				HandleGmCommand(array, okColor, vector, totalTime);
				break;
		case "/scale":
			HandleScaleCommand(array, okColor, vector, totalTime);
			break;
		case "/speed":
			HandleSpeedCommand(array, okColor, vector, totalTime);
			break;
			default:
				_chat.AddMessage("Unknown command: " + text2, vector, totalTime);
				break;
			}
		}
		catch (Exception ex)
		{
			_chat.AddMessage("Error: " + ex.Message, vector, totalTime);
		}
	}

	private void HandleWeatherCommand(string[] parts, Vector3 okColor, Vector3 errColor, float time)
	{
		if (parts.Length < 2)
		{
			_chat.AddMessage("Usage: /weather <clear|rain|thunder>", errColor, time);
			return;
		}
		string text = parts[1].ToLowerInvariant();
		switch (text)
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
			_chat.AddMessage("Unknown weather: " + text, errColor, time);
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
		string text = parts[1].ToLowerInvariant();
		if (text == "speed")
		{
			if (!float.TryParse(parts[2], CultureInfo.InvariantCulture, out var result) || result <= 0f)
			{
				_chat.AddMessage("Invalid speed. Use a positive number, e.g. /time speed 2", errColor, time);
				return;
			}
			_dayTimeMultiplier = result;
			_chat.AddMessage($"Time speed set to {result}x", okColor, time);
		}
		else if (text == "set")
		{
			string text2 = parts[2];
			if (text2.Length != 4 || !int.TryParse(text2, out var result2) || result2 < 0 || result2 > 2359)
			{
				_chat.AddMessage("Invalid time. Use HHMM, e.g. /time set 1000 or /time set 0300", errColor, time);
				return;
			}
			int num = result2 / 100;
			int num2 = result2 % 100;
			if (num >= 24 || num2 >= 60)
			{
				_chat.AddMessage("Invalid time. Hours must be 00-23, minutes 00-59", errColor, time);
				return;
			}
			_dayTime = (float)num + (float)num2 / 60f;
			_chat.AddMessage($"Time set to {num:D2}:{num2:D2}", okColor, time);
		}
		else
		{
			_chat.AddMessage("Unknown time subcommand: " + text, errColor, time);
		}
	}

	private void HandleGmCommand(string[] parts, Vector3 okColor, Vector3 errColor, float time)
	{
		if (parts.Length < 2)
		{
			_chat.AddMessage("Usage: /gm <0|1|2>", errColor, time);
			return;
		}
		string text = parts[1].ToLowerInvariant();
		if (text == "1" || text == "creative")
		{
			SetGameMode(GameMode.Creative);
			_chat.AddMessage("Game mode set to creative", okColor, time);
		}
		else if (text == "0" || text == "survival")
		{
			SetGameMode(GameMode.Survival);
			_chat.AddMessage("Game mode set to survival", okColor, time);
		}
		else if (text == "2" || text == "spectator" || text == "spec")
		{
			SetGameMode(GameMode.Spectator);
			_chat.AddMessage("Game mode set to spectator", okColor, time);
		}
		else
		{
			_chat.AddMessage("Unknown game mode: " + text, errColor, time);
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
		string text = parts[2];
		float num;
		if (text.EndsWith("x", StringComparison.OrdinalIgnoreCase))
		{
			string s = text.Substring(0, text.Length - 1);
			if (!float.TryParse(s, CultureInfo.InvariantCulture, out var result) || result <= 0f)
			{
				_chat.AddMessage("Invalid multiplier. Use e.g. /scale set 2x", errColor, time);
				return;
			}
			num = result;
		}
		else
		{
			if (!float.TryParse(text, CultureInfo.InvariantCulture, out var result2) || result2 <= 0f)
			{
				_chat.AddMessage("Invalid height. Use cm (e.g. /scale set 180) or multiplier (e.g. /scale set 2x)", errColor, time);
				return;
			}
			num = result2 / 180f;
		}
		Entity entity = _ecs.GetPlayerEntity();
		if (entity.IsAlive())
		{
			CPlayerScale component = entity.Get<CPlayerScale>()with
			{
				Value = num
			};
			entity.Set<CPlayerScale>(component);
			_chat.AddMessage($"Scale set to {num:F2}x ({num * 180f:F0} cm)", okColor, time);
		}
	}

	private void HandleSpeedCommand(string[] parts, Vector3 okColor, Vector3 errColor, float time)
	{
		if (parts.Length < 2)
		{
			_chat.AddMessage("Usage: /speed <value>  (e.g. /speed 2  |  /speed 2x  |  /speed 0.5)", errColor, time);
			return;
		}
		string text = parts[1];
		float num;
		if (text.EndsWith("x", StringComparison.OrdinalIgnoreCase))
		{
			string s = text.Substring(0, text.Length - 1);
			if (!float.TryParse(s, CultureInfo.InvariantCulture, out var result) || result <= 0f)
			{
				_chat.AddMessage("Invalid multiplier. Use e.g. /speed 2x", errColor, time);
				return;
			}
			num = result;
		}
		else
		{
			if (!float.TryParse(text, CultureInfo.InvariantCulture, out var result2) || result2 <= 0f)
			{
				_chat.AddMessage("Invalid speed. Use a positive number, e.g. /speed 2", errColor, time);
				return;
			}
			num = result2;
		}
		_playerSpeedMultiplier = num;
		_chat.AddMessage($"Player speed multiplier set to {num:F2}x", okColor, time);
	}
}
