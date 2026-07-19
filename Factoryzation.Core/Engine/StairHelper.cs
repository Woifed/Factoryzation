using System.Numerics;
using Factoryzation.Core.Math;
using Factoryzation.Core.World;

namespace Factoryzation.Core.Engine;

public static class StairHelper
{
	public static bool DetermineStairUpsideDown(Vector3Int hitNormal, Vector3 hitPoint, Vector3Int hitBlock)
	{
		if ((float)hitNormal.Y > 0.5f)
		{
			return false;
		}
		if ((float)hitNormal.Y < -0.5f)
		{
			return true;
		}
		float num = hitPoint.Y - (float)hitBlock.Y;
		return num > 0.5f;
	}

	public static ushort DetermineStairDirection(VoxelWorld world, int px, int py, int pz, float yaw, bool upsideDown)
	{
		float x = yaw * ((float)System.Math.PI / 180f);
		float num = MathF.Cos(x);
		float num2 = MathF.Sin(x);
		ushort num3 = ((!(MathF.Abs(num) >= MathF.Abs(num2))) ? ((!(num2 > 0f)) ? ((ushort)1) : ((ushort)0)) : ((ushort)((num > 0f) ? 3 : 2)));
		(int, int) tuple = AscendVector(num3);
		(int, int, int)[] array = new(int, int, int)[4]
		{
			(0, -1, 0),
			(1, 0, 1),
			(0, 1, 2),
			(-1, 0, 3)
		};
		int[] array2 = new int[4];
		for (int i = 0; i < 4; i++)
		{
			int wx = px + array[i].Item1;
			int wz = pz + array[i].Item2;
			array2[i] = -1;
			if (world.GetBlock(wx, py, wz) != BlockId.Stair)
			{
				continue;
			}
			ushort variant = world.GetVariant(wx, py, wz);
			if ((variant & 0x10) != 0 == upsideDown)
			{
				ushort num4 = (ushort)(variant & 0xF);
				if (num4 <= 3)
				{
					array2[i] = num4;
				}
			}
		}
		(int, int)[] array3 = new(int, int)[4]
		{
			(0, 1),
			(1, 2),
			(2, 3),
			(3, 0)
		};
		(int, int)[] array4 = array3;
		for (int j = 0; j < array4.Length; j++)
		{
			(int, int) tuple2 = array4[j];
			int num5 = array2[tuple2.Item1];
			int num6 = array2[tuple2.Item2];
			if (num5 >= 0 && num6 >= 0 && num5 <= 1 != num6 <= 1)
			{
				int num7 = array[tuple2.Item1].Item1 + array[tuple2.Item2].Item1;
				int num8 = array[tuple2.Item1].Item2 + array[tuple2.Item2].Item2;
				(int, int) tuple3 = AscendVector((ushort)num5);
				(int, int) tuple4 = AscendVector((ushort)num6);
				bool flag = (tuple3.Item1 + tuple4.Item1) * num7 + (tuple3.Item2 + tuple4.Item2) * num8 < 0;
				StairDirection stairDirection = ((num7 < 0 && num8 < 0) ? StairDirection.NorthWest : ((num7 > 0 && num8 < 0) ? StairDirection.NorthEast : ((num7 >= 0 || num8 <= 0) ? StairDirection.SouthEast : StairDirection.SouthWest)));
				if (flag)
				{
					return (ushort)stairDirection;
				}
				return (ushort)(stairDirection + 4);
			}
		}
		for (int k = 0; k < 2; k++)
		{
			int num9;
			if (k != 0)
			{
				(num9, _) = tuple;
			}
			else
			{
				num9 = -tuple.Item1;
			}
			int num10 = num9;
			int num11 = ((k == 0) ? (-tuple.Item2) : tuple.Item2);
			int wx2 = px + num10;
			int wz2 = pz + num11;
			if (world.GetBlock(wx2, py, wz2) != BlockId.Stair)
			{
				continue;
			}
			ushort variant2 = world.GetVariant(wx2, py, wz2);
			if ((variant2 & 0x10) != 0 != upsideDown)
			{
				continue;
			}
			ushort num12 = (ushort)(variant2 & 0xF);
			if (num12 <= 3 && IsPerpendicular(num3, num12) && IsCornerConnectionValid(world, px, py, pz, num3, upsideDown, num12))
			{
				ushort a = ((k == 0) ? OppositeDir(num3) : num3);
				ushort b = ((k == 0) ? OppositeDir(num12) : num12);
				StairDirection stairDirection2 = CombineCorner(a, b);
				ushort num13 = (ushort)stairDirection2;
				if (k == 1)
				{
					num13 += 4;
				}
				return num13;
			}
		}
		return num3;
	}

	public static (int dx, int dz) AscendVector(ushort dir)
	{
		if (1 == 0)
		{
		}
		(int, int) result = dir switch
		{
			0 => (0, -1),
			1 => (0, 1),
			2 => (1, 0),
			3 => (-1, 0),
			_ => (0, 0),
		};
		if (1 == 0)
		{
		}
		return result;
	}

	public static bool IsPerpendicular(ushort a, ushort b)
	{
		bool flag = a <= 1;
		bool flag2 = b <= 1;
		return flag != flag2;
	}

	public static ushort OppositeDir(ushort dir)
	{
		if (1 == 0)
		{
		}
		ushort result = dir switch
		{
			0 => 1,
			1 => 0,
			2 => 3,
			3 => 2,
			_ => dir,
		};
		if (1 == 0)
		{
		}
		return result;
	}

	public static StairDirection CombineCorner(ushort a, ushort b)
	{
		bool flag = a == 0 || b == 0;
		bool flag2 = a == 1 || b == 1;
		bool flag3 = a == 2 || b == 2;
		bool flag4 = a == 3 || b == 3;
		if (flag && flag3)
		{
			return StairDirection.NorthEast;
		}
		if (flag && flag4)
		{
			return StairDirection.NorthWest;
		}
		if (flag2 && flag3)
		{
			return StairDirection.SouthEast;
		}
		if (flag2 && flag4)
		{
			return StairDirection.SouthWest;
		}
		return (StairDirection)a;
	}

	public static bool IsCornerConnectionValid(VoxelWorld world, int px, int py, int pz, ushort baseDir, bool upsideDown, ushort neighborDir)
	{
		(int, int) tuple = AscendVector(neighborDir);
		int wx = px - tuple.Item1;
		int wz = pz - tuple.Item2;
		if (world.GetBlock(wx, py, wz) != BlockId.Stair)
		{
			return true;
		}
		ushort variant = world.GetVariant(wx, py, wz);
		if ((variant & 0x10) != 0 != upsideDown)
		{
			return true;
		}
		ushort num = (ushort)(variant & 0xF);
		return num != baseDir;
	}
}
