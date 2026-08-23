using System.Numerics;
using Silk.NET.Input;

namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

public partial class Game
{
	private sealed class WeatherManager
	{
		private readonly Game _game;

		public WeatherManager(Game game)
		{
			_game = game;
		}

		public void UpdateRainWeather(float dt)
		{
			float totalTime = _game._totalTime;
			float windPhaseA = 0.5f + 0.5f * MathF.Sin(totalTime * 0.27f) * MathF.Sin(totalTime * 0.13f + 1.3f);
			float windPhaseB = 0.5f + 0.5f * MathF.Sin(totalTime * 0.19f + 0.7f);
			float windAngle = totalTime * 0.05f;
			float windSpeedBase = 5f + 11f * (0.5f + 0.5f * MathF.Sin(totalTime * 0.11f + 2.1f));
			if (_game._weather == WeatherType.Thunder)
			{
				_game._rainSpeed = 50f + 34f * windPhaseA;
				_game._rainDensity = (13000f + 2000f * windPhaseB) / 20000f;
				_game._rainWind = new Vector2(MathF.Cos(windAngle), MathF.Sin(windAngle)) * (windSpeedBase + 28f + 16f * windPhaseB);
				if (_game._prevWeather != WeatherType.Thunder)
				{
					_game._lightningTimer = 120f + (float)Random.Shared.NextDouble() * 120f;
				}
				if (_game._lightningTimer <= 0f && _game._lightningFlash <= 0f)
				{
					_game._lightningFlash = 1f;
					_game._lightningTimer = 120f + (float)Random.Shared.NextDouble() * 120f;
				}
				_game._lightningTimer -= dt;
				_game._lightningFlash = MathF.Max(0f, _game._lightningFlash - dt * 4f);
			}
			else if (_game._weather == WeatherType.SuperRain)
			{
				_game._rainSpeed = 110f + 60f * windPhaseA;
				_game._rainDensity = 1f;
				_game._rainWind = new Vector2(MathF.Cos(windAngle), MathF.Sin(windAngle)) * (windSpeedBase + 40f + 20f * windPhaseB);
				_game._lightningFlash = 0f;
				_game._lightningTimer = 0f;
			}
			else if (_game._weather == WeatherType.Rain)
			{
				_game._rainSpeed = 28f + 26f * windPhaseA;
				_game._rainDensity = (6000f + 2000f * windPhaseB) / 20000f;
				_game._rainWind = new Vector2(MathF.Cos(windAngle), MathF.Sin(windAngle)) * windSpeedBase;
				_game._lightningFlash = 0f;
				_game._lightningTimer = 0f;
			}
			else
			{
				_game._lightningFlash = 0f;
				_game._lightningTimer = 0f;
			}
			_game._prevWeather = _game._weather;
		}
	}
}
