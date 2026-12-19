using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using MissionCargo = VagrusQuaestor.TradePlanner.MissionCargo;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private const int MissionMaterialsPerLine = 4;
    private const int MissionCargoLineHeight = 24;
    private const int MissionMaterialWidth = 48;

    private static int MissionMaterialsThatFit(float width) =>
        Math.Clamp((int)(width - 13) / MissionMaterialWidth, 1, MissionMaterialsPerLine);

    private static int MissionCargoLines(int count, int perLine) => (count + perLine - 1) / perLine;

    private static int MissionRowHeight(int count, int perLine = MissionMaterialsPerLine) =>
        Math.Max(TradeRowHeight, MissionCargoLines(count, perLine) * MissionCargoLineHeight + 10);

    /**
        <summary>Renders required cargo materials and slot quantities using the available row width.</summary>
    */
    private void DrawMissionCargo(RectTransform row, float left, float right, IReadOnlyList<MissionCargo> cargo,
        int perLine = MissionMaterialsPerLine)
    {
        var cell = Rect("Mission cargo", row);
        Place(cell, left, 0, right, 1, 7, 0, -6);
        if (cargo.Count == 0)
        {
            Place(Label(cell, "Cargo unavailable", 14, Muted).rectTransform, 0, 0, 1, 1);
            return;
        }

        int top = MissionCargoLines(cargo.Count, perLine) * MissionCargoLineHeight / 2;
        for (int i = 0; i < cargo.Count; i++)
        {
            var item = cargo[i];
            int x = i % perLine * MissionMaterialWidth;
            int y = top - i / perLine * MissionCargoLineHeight;
            var material = Rect(item.Name, cell);
            Place(material, 0, .5f, 0, .5f, x, y - MissionCargoLineHeight, x + MissionMaterialWidth, y);

            var iconArea = Rect("Material icon area", material);
            Place(iconArea, 0, 0, 1, 1, 0, 0, -28);
            var icon = Rect("Material icon", iconArea).gameObject.AddComponent<RawImage>();
            LoadGoodsIcon(null, icon, item.Name, item.GoodsId, 20);

            Color color = item.ShortOnSpace ? Red : Ink;
            if (item.StackSize <= 0)
            {
                Place(Label(material, "?", 14, Muted).rectTransform, 0, 0, 1, 1, 20);
                continue;
            }
            string count = StackCount(item.Units, item.StackSize);
            var amount = Label(material, count, 14, color, TextAnchor.MiddleCenter);
            amount.enableAutoSizing = true;
            amount.fontSizeMin = 10;
            amount.fontSizeMax = 14;
            Place(amount.rectTransform, 0, 0, 1, 1, 20, 0, -12);

            if (stackIconTexture == null)
            {
                Place(Label(material, "st", 11, color).rectTransform, 0, 0, 1, 1, 37);
                continue;
            }
            // Explicit height keeps the stack cube visible independently of text layout.
            var stack = Rect("Stack icon", material).gameObject.AddComponent<RawImage>();
            stack.raycastTarget = false;
            stack.texture = stackIconTexture;
            stack.color = item.ShortOnSpace ? Red : Color.white;
            Place(stack.rectTransform, 0, .5f, 0, .5f, 36, -5, 46, 5);
        }
    }
}
