using System.Numerics;
using Factoryzation.Common.Math;
using Factoryzation.Common.World;
using Factoryzation.Common.World.Strategies;
using Factoryzation.Game.World;
namespace Factoryzation.Game.Content;

using Factoryzation.Common;
using Factoryzation.Common.Items;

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
		float fractionalY = hitPoint.Y - (float)hitBlock.Y;
		return fractionalY > 0.5f;
	}

	public static ushort DetermineStairDirection(VoxelWorld world, int px, int py, int pz, Vector3 forward, bool upsideDown)
	{
		Vector3 flat = new Vector3(forward.X, 0f, forward.Z);
		if (flat.LengthSquared() < 1e-8f)
			flat = Vector3.UnitZ;
		flat = Vector3.Normalize(flat);

		ushort baseDir;
		if (MathF.Abs(flat.X) >= MathF.Abs(flat.Z))
			baseDir = flat.X > 0f ? (ushort)2 : (ushort)3;
		else
			baseDir = flat.Z > 0f ? (ushort)1 : (ushort)0;
		baseDir = OppositeDir(baseDir);
		(int, int) tuple = AscendVector(baseDir);
		(int, int, int)[] neighborOffsets = new(int, int, int)[4]
		{
			(0, -1, 0),
			(1, 0, 1),
			(0, 1, 2),
			(-1, 0, 3)
		};
		int[] neighborDirs = new int[4];
		for (int i = 0; i < 4; i++)
		{
			int wx = px + neighborOffsets[i].Item1;
			int wz = pz + neighborOffsets[i].Item2;
			neighborDirs[i] = -1;
			if (world.GetBlock(wx, py, wz) != BlockId.Stair)
			{
				continue;
			}
			ushort variant = world.GetVariant(wx, py, wz);
			if ((variant & 0x10) != 0 == upsideDown)
			{
				ushort variantDir = (ushort)(variant & 0xF);
				if (variantDir <= 3)
				{
					neighborDirs[i] = variantDir;
				}
			}
		}
		(int, int)[] connections = new(int, int)[4]
		{
			(0, 1),
			(1, 2),
			(2, 3),
			(3, 0)
		};
		(int, int)[] connectionList = connections;
		for (int j = 0; j < connectionList.Length; j++)
		{
			(int, int) connection = connectionList[j];
			int dirA = neighborDirs[connection.Item1];
			int dirB = neighborDirs[connection.Item2];
			if (dirA >= 0 && dirB >= 0 && dirA <= 1 != dirB <= 1)
			{
				int offsetX = neighborOffsets[connection.Item1].Item1 + neighborOffsets[connection.Item2].Item1;
				int offsetZ = neighborOffsets[connection.Item1].Item2 + neighborOffsets[connection.Item2].Item2;
				(int, int) ascendDirA = AscendVector((ushort)dirA);
				(int, int) ascendDirB = AscendVector((ushort)dirB);
				bool isFlipped = (ascendDirA.Item1 + ascendDirB.Item1) * offsetX + (ascendDirA.Item2 + ascendDirB.Item2) * offsetZ < 0;
				StairDirection stairDirection = ((offsetX < 0 && offsetZ < 0) ? StairDirection.NorthWest : ((offsetX > 0 && offsetZ < 0) ? StairDirection.NorthEast : ((offsetX >= 0 || offsetZ <= 0) ? StairDirection.SouthEast : StairDirection.SouthWest)));
				if (isFlipped)
				{
					return (ushort)stairDirection;
				}
				return (ushort)(stairDirection + 4);
			}
		}
		for (int k = 0; k < 2; k++)
		{
			int ascendX;
			if (k != 0)
			{
				(ascendX, _) = tuple;
			}
			else
			{
				ascendX = -tuple.Item1;
			}
			int rotatedOffsetX = ascendX;
			int rotatedOffsetZ = ((k == 0) ? (-tuple.Item2) : tuple.Item2);
			int rotatedWorldX = px + rotatedOffsetX;
			int rotatedWorldZ = pz + rotatedOffsetZ;
			if (world.GetBlock(rotatedWorldX, py, rotatedWorldZ) != BlockId.Stair)
			{
				continue;
			}
			ushort neighborVariant = world.GetVariant(rotatedWorldX, py, rotatedWorldZ);
			if ((neighborVariant & 0x10) != 0 != upsideDown)
			{
				continue;
			}
			ushort neighborDir = (ushort)(neighborVariant & 0xF);
			if (neighborDir <= 3 && IsPerpendicular(baseDir, neighborDir) && IsCornerConnectionValid(world, px, py, pz, baseDir, upsideDown, neighborDir))
			{
				ushort a = ((k == 0) ? OppositeDir(baseDir) : baseDir);
				ushort b = ((k == 0) ? OppositeDir(neighborDir) : neighborDir);
				StairDirection cornerDirection = CombineCorner(a, b);
				ushort resultDir = (ushort)cornerDirection;
				if (k == 1)
				{
					resultDir += 4;
				}
				return resultDir;
			}
		}
		return baseDir;
	}

	public static (int dx, int dz) AscendVector(ushort dir)
	{
		(int, int) result = dir switch
		{
			0 => (0, -1),
			1 => (0, 1),
			2 => (1, 0),
			3 => (-1, 0),
			_ => (0, 0),
		};
		return result;
	}

	public static bool IsPerpendicular(ushort a, ushort b)
	{
		bool isFirstPair = a <= 1;
		bool isSecondPair = b <= 1;
		return isFirstPair != isSecondPair;
	}

	public static ushort OppositeDir(ushort dir)
	{
		ushort result = dir switch
		{
			0 => 1,
			1 => 0,
			2 => 3,
			3 => 2,
			_ => dir,
		};
		return result;
	}

	public static StairDirection CombineCorner(ushort a, ushort b)
	{
		bool hasNorth = a == 0 || b == 0;
		bool hasEast = a == 1 || b == 1;
		bool hasSouth = a == 2 || b == 2;
		bool hasWest = a == 3 || b == 3;
		if (hasNorth && hasSouth)
		{
			return StairDirection.NorthEast;
		}
		if (hasNorth && hasWest)
		{
			return StairDirection.NorthWest;
		}
		if (hasEast && hasSouth)
		{
			return StairDirection.SouthEast;
		}
		if (hasEast && hasWest)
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
		ushort variantDir = (ushort)(variant & 0xF);
		return variantDir != baseDir;
	}
}
