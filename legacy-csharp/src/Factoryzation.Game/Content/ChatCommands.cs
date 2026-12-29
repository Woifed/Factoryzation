using System;
using System.Collections.Generic;
using System.Linq;

namespace Factoryzation.Game.Content;

using Factoryzation.Common;
using Factoryzation.Common.Items;

	public static class ChatCommands
	{
		private static readonly (string Name, string[] Args)[] CommandDefs = new(string, string[])[8]
		{
			("/weather", new string[4] { "clear", "rain", "thunder", "superrain" }),
			("/time", new string[2] { "speed", "set" }),
			("/gm", new string[3] { "0", "1", "2" }),
			("/scale", new string[1] { "set" }),
			("/speed", new string[4] { "0.5", "1", "2", "3" }),
			("/gravity", new string[6] { "down", "up", "north", "south", "east", "west" }),
			("/genworld", new string[4] { "64", "256", "1024", "stop" }),
			("/tp", new string[0] { })
		};

		public static string[] GetSuggestions(string input)
	{
		int lastSpaceIndex = input.LastIndexOf(' ');
		string current = ((lastSpaceIndex >= 0) ? input.Substring(lastSpaceIndex + 1) : input);
		if (lastSpaceIndex < 0)
		{
			return (from c in CommandDefs
				select c.Name into n
				where n.StartsWith(current, StringComparison.OrdinalIgnoreCase) && n.Length > current.Length
				select n).ToArray();
		}
		string[] before = input.Substring(0, lastSpaceIndex).Split(' ', StringSplitOptions.RemoveEmptyEntries);
		if (before.Length != 1)
		{
			return Array.Empty<string>();
		}
		(string, string[]) tuple = CommandDefs.FirstOrDefault(((string Name, string[] Args) c) => c.Name.Equals(before[0], StringComparison.OrdinalIgnoreCase));
		if (tuple.Item1 == null)
		{
			return Array.Empty<string>();
		}
		return tuple.Item2.Where((string a) => a.StartsWith(current, StringComparison.OrdinalIgnoreCase) && a.Length > current.Length).ToArray();
	}

}
