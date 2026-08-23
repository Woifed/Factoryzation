using System;
using System.Collections.Generic;
using System.Linq;
using Factoryzation.Common.Math;
using System.Numerics;

namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

public static class SkyMath
{
	public static Vector3 ComputeSunDirection(float timeHours)
	{
		float x = timeHours / 24f * 2f * (float)System.Math.PI - (float)System.Math.PI / 2f;
		float y = MathF.Sin(x);
		float sunHorizontal = MathF.Cos(x);
		return Vector3.Normalize(new Vector3(sunHorizontal, y, 0.3f));
	}

	public static float ComputeDayFactor(float sunY)
	{
		return MathHelper.Clamp(sunY * 2f + 0.5f, 0f, 1f);
	}

	public static Vector3 ComputeSkyColor(float dayFactor)
	{
		Vector3 dayColor = new Vector3(0.74f, 0.86f, 0.96f);
		Vector3 twilightColor = new Vector3(0.85f, 0.55f, 0.35f);
		Vector3 nightColor = new Vector3(0.02f, 0.02f, 0.08f);
		if (dayFactor > 0.6f)
		{
			return Vector3.Lerp(twilightColor, dayColor, (dayFactor - 0.6f) / 0.4f);
		}
		if (dayFactor > 0.2f)
		{
			return Vector3.Lerp(nightColor, twilightColor, (dayFactor - 0.2f) / 0.4f);
		}
		return nightColor;
	}

	public static Vector3 ComputeZenithColor(float dayFactor)
	{
		Vector3 dayColor = new Vector3(0.35f, 0.55f, 0.92f);
		Vector3 twilightColor = new Vector3(0.15f, 0.1f, 0.25f);
		Vector3 nightColor = new Vector3(0.005f, 0.005f, 0.03f);
		if (dayFactor > 0.6f)
		{
			return Vector3.Lerp(twilightColor, dayColor, (dayFactor - 0.6f) / 0.4f);
		}
		if (dayFactor > 0.2f)
		{
			return Vector3.Lerp(nightColor, twilightColor, (dayFactor - 0.2f) / 0.4f);
		}
		return nightColor;
	}

	public static Vector3 ComputeSunsetColor(float dayFactor)
	{
		Vector3 dayColor = new Vector3(0.55f, 0.72f, 0.92f);
		Vector3 twilightColor = new Vector3(0.45f, 0.25f, 0.55f);
		Vector3 nightColor = new Vector3(0.01f, 0.01f, 0.05f);
		if (dayFactor > 0.6f)
		{
			return Vector3.Lerp(twilightColor, dayColor, (dayFactor - 0.6f) / 0.4f);
		}
		if (dayFactor > 0.2f)
		{
			return Vector3.Lerp(nightColor, twilightColor, (dayFactor - 0.2f) / 0.4f);
		}
		return nightColor;
	}

	public static Vector3 ComputeAtmosphereColor(float dayFactor)
	{
		Vector3 dayColor = new Vector3(0.52f, 0.73f, 0.92f);
		Vector3 twilightColor = new Vector3(0.75f, 0.45f, 0.3f);
		Vector3 nightColor = new Vector3(0.01f, 0.01f, 0.05f);
		if (dayFactor > 0.6f)
		{
			return Vector3.Lerp(twilightColor, dayColor, (dayFactor - 0.6f) / 0.4f);
		}
		if (dayFactor > 0.2f)
		{
			return Vector3.Lerp(nightColor, twilightColor, (dayFactor - 0.2f) / 0.4f);
		}
		return nightColor;
	}

	public static float ComputeAmbient(float dayFactor)
	{
		return MathHelper.Lerp(0.01f, 0.4f, dayFactor);
	}

	public static float ComputeDiffuse(float dayFactor)
	{
		return MathHelper.Lerp(0.008f, 0.6f, dayFactor);
	}

	public static Vector3 PlayerColor(int playerId)
	{
		float h = (playerId * 0.37f) % 1f;
		float r = MathF.Abs(h * 3f - 1.5f) - 0.5f;
		float g = 1f - MathF.Abs(h * 3f - 1f);
		float b = 1f - MathF.Abs(h * 3f - 2f);
		return new Vector3(MathHelper.Clamp(r, 0.2f, 1f), MathHelper.Clamp(g, 0.2f, 1f), MathHelper.Clamp(b, 0.2f, 1f));
	}
}
