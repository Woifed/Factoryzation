using System;
using System.Collections.Generic;
using System.Numerics;
using Silk.NET.OpenGL;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
using Factoryzation.Common.World.Strategies;
using Factoryzation.Game.World;
namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

internal sealed partial class HudRenderer : IDisposable
{


    public unsafe void RenderInventory(Storage playerStorage, Storage? openStorage, float time, int openScrollOffset, BlockId heldBlock, ItemId heldItem, int heldCount, float mouseScreenX, float mouseScreenY, int screenW, int screenH, Storage? dragStorage = null, Dictionary<int, int>? dragPreview = null)
    {
        _gl.Disable(EnableCap.DepthTest);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        _gl.UseProgram(_hudProgram);
        _gl.BindVertexArray(_hudVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _hudVbo);

        _text!.DrawQuad(-1f, -1f, 2f, 2f, 0f, 0f, 0f, 0.65f);

        float slotW = 0.08f;
        float slotH = slotW * 8f / 5f;
        float gap = 0.006f;

        if (openStorage != null)
        {
            if (openStorage.Kind == StorageKind.Creative)
                RenderCreativePanel(openStorage, time, slotW, slotH, gap, openScrollOffset);
            else
                RenderStoragePanel(openStorage, slotW, slotH, gap, OpenStorageTopY, dragStorage, dragPreview, heldBlock, heldItem);
        }

        RenderPlayerPanel(playerStorage, slotW, slotH, gap, openStorage != null, dragStorage, dragPreview, heldBlock, heldItem);

        if (heldBlock != BlockId.Air || heldItem != ItemId.None)
        {
            float cursorNX = (mouseScreenX / screenW) * 2f - 1f;
            float cursorNY = 1f - (mouseScreenY / screenH) * 2f;

            if (heldItem != ItemId.None)
            {
                var itemData = ItemRegistry.Get(heldItem);
                string name = itemData.Name;
                float nameScale = 0.006f;
                _text.DrawText(name,
                    cursorNX - TextHelper.MeasureWidth(name, nameScale) / 2f,
                    cursorNY + 0.01f,
                    nameScale, 1f, 1f, 0.5f);
            }
            else if (heldBlock != BlockId.Air)
            {
                RenderInventoryBlock(cursorNX, cursorNY, 0.08f, heldBlock);
            }

            if (heldCount > 1)
            {
                string countText = heldCount.ToString();
                float countScale = 0.005f;
                float tw = countText.Length * countScale * 4f;
                _text.DrawText(countText, cursorNX + 0.02f - tw, cursorNY - 0.03f, countScale, 1f, 1f, 1f);
            }
        }

        {
            float cursorNX = (mouseScreenX / screenW) * 2f - 1f;
            float cursorNY = 1f - (mouseScreenY / screenH) * 2f;

            float gridWidth = Inventory.GridCols * slotW + (Inventory.GridCols - 1) * gap;
            float gridX = -gridWidth / 2f;

            string? tooltipName = null;

            if (openStorage != null)
            {
                if (openStorage.Kind == StorageKind.Creative)
                {
                    float startY = OpenStorageTopY + openScrollOffset * (slotH + gap);
                    for (int i = 0; i < openStorage.Size; i++)
                    {
                        if (!openStorage.HasContent(i)) continue;
                        int col = i % Inventory.GridCols;
                        int row = i / Inventory.GridCols;
                        float x = gridX + col * (slotW + gap);
                        float y = startY - row * (slotH + gap);
                        if (y < -1.1f || y > 0.9f) continue;
                        if (cursorNX >= x && cursorNX <= x + slotW && cursorNY >= y && cursorNY <= y + slotH)
                        {
                            if (openStorage.IsItem(i))
                                tooltipName = ItemRegistry.Get(openStorage.GetItem(i)).Name;
                            else
                                tooltipName = BlockRegistry.Get(openStorage.GetBlock(i)).Name;
                            break;
                        }
                    }
                }
                else
                {
                    float startY = OpenStorageTopY;
                    for (int row = 0; row < openStorage.Rows; row++)
                    {
                        for (int col = 0; col < Inventory.GridCols; col++)
                        {
                            int slot = (openStorage.Rows - 1 - row) * Inventory.GridCols + col;
                            float x = gridX + col * (slotW + gap);
                            float y = startY - row * (slotH + gap);
                            if (cursorNX >= x && cursorNX <= x + slotW && cursorNY >= y && cursorNY <= y + slotH)
                            {
                                if (openStorage.HasBlock(slot))
                                    tooltipName = BlockRegistry.Get(openStorage.GetBlock(slot)).Name;
                                else if (openStorage.HasItem(slot))
                                    tooltipName = ItemRegistry.Get(openStorage.GetItem(slot)).Name;
                                break;
                            }
                        }
                        if (tooltipName != null) break;
                    }
                }
            }

            if (tooltipName == null)
            {
                float gridY = -0.448f;
                for (int row = 0; row < Inventory.GridRows; row++)
                {
                    for (int col = 0; col < Inventory.GridCols; col++)
                    {
                        int slot = (Inventory.GridRows - 1 - row) * Inventory.GridCols + col;
                        float x = gridX + col * (slotW + gap);
                        float y = gridY - row * (slotH + gap);
                        if (cursorNX >= x && cursorNX <= x + slotW && cursorNY >= y && cursorNY <= y + slotH)
                        {
                            if (playerStorage.HasBlock(slot))
                                tooltipName = BlockRegistry.Get(playerStorage.GetBlock(slot)).Name;
                            else if (playerStorage.HasItem(slot))
                                tooltipName = ItemRegistry.Get(playerStorage.GetItem(slot)).Name;
                            break;
                        }
                    }
                    if (tooltipName != null) break;
                }
            }

            if (tooltipName != null)
            {
                float ttScale = 0.008f;
                float ttW = TextHelper.MeasureWidth(tooltipName, ttScale) + 0.012f;
                float ttH = ttScale * 2.5f;
                float ttX = cursorNX - ttW / 2f;
                float ttY = cursorNY + 0.025f;
                if (ttX + ttW > 0.98f) ttX = 0.98f - ttW;
                if (ttX < -0.98f) ttX = -0.98f;
                _text!.DrawQuad(ttX, ttY, ttW, ttH, 0.08f, 0.08f, 0.12f, 0.92f);
                _text.DrawText(tooltipName, ttX + 0.006f, ttY + ttScale * 0.4f, ttScale, 1f, 1f, 1f);
            }
        }

        _gl.BindVertexArray(0);
        _gl.Disable(EnableCap.Blend);
        _gl.Enable(EnableCap.DepthTest);
    }

    private unsafe void RenderPlayerPanel(Storage storage, float slotW, float slotH, float gap, bool drawBackground, Storage? dragStorage = null, Dictionary<int, int>? dragPreview = null, BlockId dragBlock = BlockId.Air, ItemId dragItem = ItemId.None)
    {
        float gridWidth = Inventory.GridCols * slotW + (Inventory.GridCols - 1) * gap;
        float gridX = -gridWidth / 2f;
        float gridY = -0.448f;

        if (drawBackground)
        {
            float pad = 0.01f;
            float bgLeft = gridX - pad;
            float bgTop = gridY + slotH + pad;
            float bgRight = gridX + gridWidth + pad;
            float bgBottom = gridY - (Inventory.GridRows - 1) * (slotH + gap) - pad;
            _text!.DrawQuad(bgLeft, bgBottom, bgRight - bgLeft, bgTop - bgBottom,
                0.15f, 0.15f, 0.2f, 0.85f);
        }

        for (int row = 0; row < Inventory.GridRows; row++)
        {
            for (int col = 0; col < Inventory.GridCols; col++)
            {
                int slot = (Inventory.GridRows - 1 - row) * Inventory.GridCols + col;
                float x = gridX + col * (slotW + gap);
                float y = gridY - row * (slotH + gap);

                float bgR = 0.22f, bgG = 0.22f, bgB = 0.28f;
                if (slot < Inventory.HotbarSize)
                {
                    bgR = 0.18f; bgG = 0.25f; bgB = 0.35f;
                }

                _text!.DrawQuad(x, y, slotW, slotH, bgR, bgG, bgB, 0.9f);
                _text!.DrawQuad(x + 0.003f, y + 0.003f, slotW - 0.006f, slotH - 0.006f,
                    bgR + 0.06f, bgG + 0.06f, bgB + 0.06f, 0.85f);

                if (storage.HasBlock(slot))
                {
                    float blockCX = x + slotW * 0.5f;
                    float blockCY = y + slotH * 0.5f;
                    RenderInventoryBlock(blockCX, blockCY, slotW, storage.GetBlock(slot));

                    int count = storage.GetCount(slot);
                    if (count > 1)
                    {
                        string countText = count.ToString();
                        float countScale = 0.006f;
                        float tw = countText.Length * countScale * 4f;
                        _text.DrawText(countText, x + slotW - tw - 0.003f, y + slotH * 0.35f, countScale, 1f, 1f, 1f);
                    }
                }
                else if (storage.HasItem(slot))
                {
                    var itemData = ItemRegistry.Get(storage.GetItem(slot));
                    string name = itemData.Name;
                    float nameScale = 0.005f;
                    _text.DrawText(name,
                        x + slotW * 0.5f - TextHelper.MeasureWidth(name, nameScale) / 2f,
                        y + slotH * 0.5f - nameScale * 2f,
                        nameScale, 0.9f, 0.8f, 0.3f);

                    int count = storage.GetCount(slot);
                    if (count > 1)
                    {
                        string countText = count.ToString();
                        float countScale = 0.006f;
                        float tw = countText.Length * countScale * 4f;
                        _text.DrawText(countText, x + slotW - tw - 0.003f, y + slotH * 0.35f, countScale, 1f, 1f, 1f);
                    }
                }

                if (dragStorage == storage && dragPreview != null && dragPreview.TryGetValue(slot, out int ghostCount))
                {
                    RenderDragGhost(storage, slot, x, y, slotW, slotH, dragBlock, dragItem, ghostCount);
                }
            }
        }
    }

    private unsafe void RenderStoragePanel(Storage storage, float slotW, float slotH, float gap, float startY, Storage? dragStorage = null, Dictionary<int, int>? dragPreview = null, BlockId dragBlock = BlockId.Air, ItemId dragItem = ItemId.None)
    {
        float gridWidth = Inventory.GridCols * slotW + (Inventory.GridCols - 1) * gap;
        float gridX = -gridWidth / 2f;

        float pad = 0.02f;
        float bgLeft = gridX - pad;
        float bgRight = gridX + gridWidth + pad;
        float bgTop = startY + slotH + pad;
        float bgBottom = startY - (storage.Rows - 1) * (slotH + gap) - pad;
        _text!.DrawQuad(bgLeft, bgBottom, bgRight - bgLeft, bgTop - bgBottom,
            0.15f, 0.15f, 0.2f, 0.85f);

        for (int row = 0; row < storage.Rows; row++)
        {
            for (int col = 0; col < Inventory.GridCols; col++)
            {
                int slot = (storage.Rows - 1 - row) * Inventory.GridCols + col;
                float x = gridX + col * (slotW + gap);
                float y = startY - row * (slotH + gap);

                float bgR = 0.22f, bgG = 0.22f, bgB = 0.28f;
                if (storage.Kind == StorageKind.Chest)
                {
                    bgR = 0.3f; bgG = 0.22f; bgB = 0.15f;
                }

                _text!.DrawQuad(x, y, slotW, slotH, bgR, bgG, bgB, 0.9f);
                _text!.DrawQuad(x + 0.003f, y + 0.003f, slotW - 0.006f, slotH - 0.006f,
                    bgR + 0.06f, bgG + 0.06f, bgB + 0.06f, 0.85f);

                if (storage.HasBlock(slot))
                {
                    float blockCX = x + slotW * 0.5f;
                    float blockCY = y + slotH * 0.5f;
                    RenderInventoryBlock(blockCX, blockCY, slotW, storage.GetBlock(slot));
                }
                else if (storage.HasItem(slot))
                {
                    var itemData = ItemRegistry.Get(storage.GetItem(slot));
                    string name = itemData.Name;
                    float nameScale = 0.005f;
                    _text.DrawText(name,
                        x + slotW * 0.5f - TextHelper.MeasureWidth(name, nameScale) / 2f,
                        y + slotH * 0.5f - nameScale * 2f,
                        nameScale, 0.9f, 0.8f, 0.3f);
                }

                int count = storage.GetCount(slot);
                if (count > 1)
                {
                    string countText = count.ToString();
                    float countScale = 0.006f;
                    float tw = countText.Length * countScale * 4f;
                    _text.DrawText(countText, x + slotW - tw - 0.003f, y + slotH * 0.35f, countScale, 1f, 1f, 1f);
                }

                if (dragStorage == storage && dragPreview != null && dragPreview.TryGetValue(slot, out int ghostCount))
                {
                    RenderDragGhost(storage, slot, x, y, slotW, slotH, dragBlock, dragItem, ghostCount);
                }
            }
        }
    }

    private unsafe void RenderCreativePanel(Storage storage, float time, float slotW, float slotH, float gap, int scrollOffset)
    {
        float gridWidth = Inventory.GridCols * slotW + (Inventory.GridCols - 1) * gap;
        float gridX = -gridWidth / 2f;
        float startY = OpenStorageTopY + scrollOffset * (slotH + gap);

        _gl.UseProgram(_hudProgram);
        _gl.BindVertexArray(_hudVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _hudVbo);

        float playerGridY = -0.448f;

        float pad = 0.02f;
        float bgLeft = gridX - pad;
        float bgRight = gridX + gridWidth + pad;
        float bgTop = startY + slotH + pad;
        float bgBottom = playerGridY - (Inventory.GridRows - 1) * (slotH + gap) - pad;
        _text!.DrawQuad(bgLeft, bgBottom, bgRight - bgLeft, bgTop - bgBottom,
            0.15f, 0.15f, 0.2f, 0.85f);

        for (int i = 0; i < storage.Size; i++)
        {
            if (!storage.HasContent(i)) continue;

            int col = i % Inventory.GridCols;
            int row = i / Inventory.GridCols;

            float x = gridX + col * (slotW + gap);
            float y = startY - row * (slotH + gap);

            if (y < -1.1f || y > 0.9f) continue;

            float bgR = 0.22f, bgG = 0.22f, bgB = 0.28f;
            if (storage.IsItem(i))
            {
                bgR = 0.28f; bgG = 0.22f; bgB = 0.18f;
            }
            _text!.DrawQuad(x, y, slotW, slotH, bgR, bgG, bgB, 0.9f);
            _text!.DrawQuad(x + 0.003f, y + 0.003f, slotW - 0.006f, slotH - 0.006f,
                bgR + 0.06f, bgG + 0.06f, bgB + 0.06f, 0.85f);

            float blockCX = x + slotW * 0.5f;
            float blockCY = y + slotH * 0.5f;

            if (storage.IsItem(i))
            {
                var itemData = ItemRegistry.Get(storage.GetItem(i));
                string name = itemData.Name;
                float nameScale = 0.005f;
                _text.DrawText(name,
                    blockCX - TextHelper.MeasureWidth(name, nameScale) / 2f,
                    blockCY - nameScale * 2f,
                    nameScale, 0.9f, 0.8f, 0.3f);
            }
            else
            {
                RenderInventoryBlock(blockCX, blockCY, slotW, storage.GetBlock(i));
            }
        }
    }

    private unsafe void RenderDragGhost(Storage storage, int slot, float x, float y, float slotW, float slotH, BlockId block, ItemId item, int ghostCount)
    {
        if (ghostCount <= 0)
        {
            _text!.DrawQuad(x, y, slotW, slotH, 0.95f, 0.3f, 0.3f, 0.28f);
            return;
        }

        _text!.DrawQuad(x + 0.003f, y + 0.003f, slotW - 0.006f, slotH - 0.006f, 0.28f, 0.28f, 0.34f, 0.9f);

        _text.DrawQuad(x, y, slotW, slotH, 0.35f, 0.95f, 0.45f, 0.22f);

        float cx = x + slotW * 0.5f;
        float cy = y + slotH * 0.5f;

        if (item != ItemId.None)
        {
            var itemData = ItemRegistry.Get(item);
            string name = itemData.Name;
            float nameScale = 0.005f;
            _text.DrawText(name,
                cx - TextHelper.MeasureWidth(name, nameScale) / 2f,
                cy - nameScale * 2f,
                nameScale, 0.8f, 0.95f, 0.7f);
        }
        else
        {
            RenderInventoryBlock(cx, cy, slotW, block, 0.5f);
        }

        int existing = storage.HasContent(slot)
            && storage.GetBlock(slot) == block
            && storage.GetItem(slot) == item
            ? storage.GetCount(slot) : 0;
        int total = existing + ghostCount;

        if (total > 0)
        {
            string countText = total.ToString();
            float countScale = 0.006f;
            float tw = countText.Length * countScale * 4f;
            _text.DrawText(countText, x + slotW - tw - 0.003f, y + slotH * 0.35f, countScale, 0.5f, 1f, 0.6f);
        }
    }
}
