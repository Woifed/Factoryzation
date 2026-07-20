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
		float ndcX = mouseX / (float)screenW * 2f - 1f;
		float ndcY = 1f - mouseY / (float)screenH * 2f;
		float slotSize = 0.08f;
		float slotHeight = slotSize * 8f / 5f;
		float slotGap = 0.006f;
		float gridWidth = 9f * slotSize + 8f * slotGap;
		float gridLeft = (0f - gridWidth) / 2f;
		if (_openStorage != null)
		{
			if (_openStorage.Kind == StorageKind.Creative)
			{
				float openTop = 0.6f + (float)_openScrollOffset * (slotHeight + slotGap);
				for (int i = 0; i < _openStorage.Size; i++)
				{
					if (!_openStorage.HasContent(i))
					{
						continue;
					}
					int col = i % 9;
					int row = i / 9;
					float slotX = gridLeft + (float)col * (slotSize + slotGap);
					float slotY = openTop - (float)row * (slotHeight + slotGap);
					if (!(slotY < -1.1f) && !(slotY > 0.9f) && ndcX >= slotX && ndcX <= slotX + slotSize && ndcY >= slotY && ndcY <= slotY + slotHeight)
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
				float containerTop = 0.6f;
				for (int j = 0; j < _openStorage.Rows; j++)
				{
					for (int k = 0; k < 9; k++)
					{
						int slot = (_openStorage.Rows - 1 - j) * 9 + k;
						float slotX = gridLeft + (float)k * (slotSize + slotGap);
						float slotY = containerTop - (float)j * (slotHeight + slotGap);
						if (ndcX >= slotX && ndcX <= slotX + slotSize && ndcY >= slotY && ndcY <= slotY + slotHeight)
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
		float invTop = -0.448f;
		for (int l = 0; l < 4; l++)
		{
			for (int m = 0; m < 9; m++)
			{
				int slot2 = (3 - l) * 9 + m;
				float slotX = gridLeft + (float)m * (slotSize + slotGap);
				float slotY = invTop - (float)l * (slotHeight + slotGap);
				if (ndcX >= slotX && ndcX <= slotX + slotSize && ndcY >= slotY && ndcY <= slotY + slotHeight)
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
		float ndcX = mouseX / (float)screenW * 2f - 1f;
		float ndcY = 1f - mouseY / (float)screenH * 2f;
		float slotSize = 0.08f;
		float slotHeight = slotSize * 8f / 5f;
		float slotGap = 0.006f;
		float gridWidth = 9f * slotSize + 8f * slotGap;
		float gridLeft = (0f - gridWidth) / 2f;
		if (_openStorage != null && !_openStorage.IsReadOnly)
		{
			float containerTop = 0.6f;
			for (int i = 0; i < _openStorage.Rows; i++)
			{
				for (int j = 0; j < 9; j++)
				{
					int candidateSlot = (_openStorage.Rows - 1 - i) * 9 + j;
					float slotX = gridLeft + (float)j * (slotSize + slotGap);
					float slotY = containerTop - (float)i * (slotHeight + slotGap);
					if (ndcX >= slotX && ndcX <= slotX + slotSize && ndcY >= slotY && ndcY <= slotY + slotHeight)
					{
						storage = _openStorage;
						slot = candidateSlot;
						return true;
					}
				}
			}
		}
		float invTop = -0.448f;
		for (int k = 0; k < 4; k++)
		{
			for (int l = 0; l < 9; l++)
			{
				int candidateSlot = (3 - k) * 9 + l;
				float slotX = gridLeft + (float)l * (slotSize + slotGap);
				float slotY = invTop - (float)k * (slotHeight + slotGap);
				if (ndcX >= slotX && ndcX <= slotX + slotSize && ndcY >= slotY && ndcY <= slotY + slotHeight)
				{
					storage = _inventory.Grid;
					slot = candidateSlot;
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
			int perSlot = heldCount / count;
			int remainder = heldCount % count;
			for (int i = 0; i < count; i++)
			{
				int slotCount = ((perSlot != 0) ? (perSlot + ((i >= count - remainder) ? 1 : 0)) : ((i < heldCount) ? 1 : 0));
				if (slotCount > 0)
				{
					_inventory.PlaceDrag(_dragStorage, _dragSlots[i], slotCount);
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
