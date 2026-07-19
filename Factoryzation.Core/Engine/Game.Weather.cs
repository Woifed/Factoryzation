using System.Numerics;
using Silk.NET.Input;
using Silk.NET.Maths;

namespace Factoryzation.Core.Engine;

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
			float num = 0.5f + 0.5f * MathF.Sin(totalTime * 0.27f) * MathF.Sin(totalTime * 0.13f + 1.3f);
			float num2 = 0.5f + 0.5f * MathF.Sin(totalTime * 0.19f + 0.7f);
			float x = totalTime * 0.05f;
			float num3 = 5f + 11f * (0.5f + 0.5f * MathF.Sin(totalTime * 0.11f + 2.1f));
			if (_game._weather == WeatherType.Thunder)
			{
				_game._rainSpeed = 50f + 34f * num;
				_game._rainDensity = (13000f + 2000f * num2) / 20000f;
				_game._rainWind = new Vector2(MathF.Cos(x), MathF.Sin(x)) * (num3 + 28f + 16f * num2);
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
				_game._rainSpeed = 110f + 60f * num;
				_game._rainDensity = 1f;
				_game._rainWind = new Vector2(MathF.Cos(x), MathF.Sin(x)) * (num3 + 40f + 20f * num2);
				_game._lightningFlash = 0f;
				_game._lightningTimer = 0f;
			}
			else if (_game._weather == WeatherType.Rain)
			{
				_game._rainSpeed = 28f + 26f * num;
				_game._rainDensity = (6000f + 2000f * num2) / 20000f;
				_game._rainWind = new Vector2(MathF.Cos(x), MathF.Sin(x)) * num3;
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
