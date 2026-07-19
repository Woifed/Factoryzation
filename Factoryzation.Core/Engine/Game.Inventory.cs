using System.Numerics;
using Factoryzation.Core.Ecs;
using Factoryzation.Core.Items;
using Factoryzation.Core.Math;
using Factoryzation.Core.World;
using Silk.NET.Input;
using Silk.NET.Maths;

namespace Factoryzation.Core.Engine;

public partial class Game
{

	private void HandleInventoryClick(float mouseX, float mouseY, int screenW, int screenH, bool rightClick, bool doubleClick = false)
	{
		if (_inventory == null)
		{
			return;
		}
		if (doubleClick && _inventory.HasHeldItem)
		{
			_inventory.GatherHeld();
			if (_openStorage != null)
			{
				_inventory.GatherFromOther(_openStorage);
			}
			return;
		}
		float num = mouseX / (float)screenW * 2f - 1f;
		float num2 = 1f - mouseY / (float)screenH * 2f;
		float num3 = 0.08f;
		float num4 = num3 * 8f / 5f;
		float num5 = 0.006f;
		float num6 = 9f * num3 + 8f * num5;
		float num7 = (0f - num6) / 2f;
		if (_openStorage != null)
		{
			if (_openStorage.Kind == StorageKind.Creative)
			{
				float num8 = 0.6f + (float)_openScrollOffset * (num4 + num5);
				for (int i = 0; i < _openStorage.Size; i++)
				{
					if (!_openStorage.HasContent(i))
					{
						continue;
					}
					int num9 = i % 9;
					int num10 = i / 9;
					float num11 = num7 + (float)num9 * (num3 + num5);
					float num12 = num8 - (float)num10 * (num4 + num5);
					if (!(num12 < -1.1f) && !(num12 > 0.9f) && num >= num11 && num <= num11 + num3 && num2 >= num12 && num2 <= num12 + num4)
					{
						if (_inventory.HasHeldItem)
						{
							_inventory.ClearHeld();
						}
						else
						{
							_inventory.TakeFromStorage(_openStorage, i, rightClick);
						}
						return;
					}
				}
			}
			else
			{
				float num13 = 0.6f;
				for (int j = 0; j < _openStorage.Rows; j++)
				{
					for (int k = 0; k < 9; k++)
					{
						int slot = (_openStorage.Rows - 1 - j) * 9 + k;
						float num14 = num7 + (float)k * (num3 + num5);
						float num15 = num13 - (float)j * (num4 + num5);
						if (num >= num14 && num <= num14 + num3 && num2 >= num15 && num2 <= num15 + num4)
						{
							if (rightClick)
							{
								_inventory.TakeFromStorage(_openStorage, slot, rightClick: true);
							}
							else
							{
								_inventory.TakeFromStorage(_openStorage, slot, rightClick: false);
							}
							return;
						}
					}
				}
			}
		}
		float num16 = -0.448f;
		for (int l = 0; l < 4; l++)
		{
			for (int m = 0; m < 9; m++)
			{
				int slot2 = (3 - l) * 9 + m;
				float num17 = num7 + (float)m * (num3 + num5);
				float num18 = num16 - (float)l * (num4 + num5);
				if (num >= num17 && num <= num17 + num3 && num2 >= num18 && num2 <= num18 + num4)
				{
					if (rightClick)
					{
						_inventory.PickUpSlotRight(slot2);
					}
					else
					{
						_inventory.PickUpSlot(slot2);
					}
					return;
				}
			}
		}
	}

	private bool TryGetInventorySlotAt(float mouseX, float mouseY, int screenW, int screenH, out Storage? storage, out int slot)
	{
		storage = null;
		slot = -1;
		float num = mouseX / (float)screenW * 2f - 1f;
		float num2 = 1f - mouseY / (float)screenH * 2f;
		float num3 = 0.08f;
		float num4 = num3 * 8f / 5f;
		float num5 = 0.006f;
		float num6 = 9f * num3 + 8f * num5;
		float num7 = (0f - num6) / 2f;
		if (_openStorage != null && !_openStorage.IsReadOnly)
		{
			float num8 = 0.6f;
			for (int i = 0; i < _openStorage.Rows; i++)
			{
				for (int j = 0; j < 9; j++)
				{
					int num9 = (_openStorage.Rows - 1 - i) * 9 + j;
					float num10 = num7 + (float)j * (num3 + num5);
					float num11 = num8 - (float)i * (num4 + num5);
					if (num >= num10 && num <= num10 + num3 && num2 >= num11 && num2 <= num11 + num4)
					{
						storage = _openStorage;
						slot = num9;
						return true;
					}
				}
			}
		}
		float num12 = -0.448f;
		for (int k = 0; k < 4; k++)
		{
			for (int l = 0; l < 9; l++)
			{
				int num13 = (3 - k) * 9 + l;
				float num14 = num7 + (float)l * (num3 + num5);
				float num15 = num12 - (float)k * (num4 + num5);
				if (num >= num14 && num <= num14 + num3 && num2 >= num15 && num2 <= num15 + num4)
				{
					storage = _inventory.Grid;
					slot = num13;
					return true;
				}
			}
		}
		return false;
	}

	private void FinalizeDrag()
	{
		if (_inventory == null || _dragStorage == null)
		{
			return;
		}
		int count = _dragSlots.Count;
		if (count == 1)
		{
			_inventory.PlaceHeld(_dragSlots[0]);
		}
		else if (count > 1)
		{
			int heldCount = _inventory.HeldCount;
			int num = heldCount / count;
			int num2 = heldCount % count;
			for (int i = 0; i < count; i++)
			{
				int num3 = ((num != 0) ? (num + ((i >= count - num2) ? 1 : 0)) : ((i < heldCount) ? 1 : 0));
				if (num3 > 0)
				{
					_inventory.PlaceDrag(_dragStorage, _dragSlots[i], num3);
				}
			}
		}
		_isDragging = false;
		_dragStorage = null;
		_dragSlots.Clear();
	}

	private void CancelDrag()
	{
		_isDragging = false;
		_dragStorage = null;
		_dragSlots.Clear();
	}
}
