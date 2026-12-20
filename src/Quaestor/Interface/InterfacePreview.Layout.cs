using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Sprites;
using UnityEngine.UI;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private static RectTransform Rect(string name, RectTransform parent = null)
    {
        var item = new GameObject(name, Il2CppType.Of<RectTransform>());
        var rect = item.GetComponent<RectTransform>();
        if (parent != null) rect.SetParent(parent, false);
        return rect;
    }

    /**
        <summary>Positions a rect within its parent using normalized anchors and optional pixel offsets.</summary>
    */
    private static void Place(RectTransform rect, float left, float bottom, float right, float top,
        float xMin = 0, float yMin = 0, float xMax = 0, float yMax = 0)
    {
        rect.anchorMin = new Vector2(left, bottom);
        rect.anchorMax = new Vector2(right, top);
        rect.offsetMin = new Vector2(xMin, yMin);
        rect.offsetMax = new Vector2(xMax, yMax);
    }

    private static void SetVisible(RectTransform rect, bool visible)
    {
        if (rect.gameObject.activeSelf != visible) rect.gameObject.SetActive(visible);
    }

    private static RectTransform Surface(RectTransform parent, string name, Color color, bool blocksPointer = true)
    {
        var rect = Rect(name, parent);
        var image = rect.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = blocksPointer;
        return rect;
    }

    private TMP_Text Label(RectTransform parent, string value, int size, Color color, TextAnchor anchor = TextAnchor.MiddleLeft)
    {
        var text = Rect("Text", parent).gameObject.AddComponent<TextMeshProUGUI>();
        text.font = font;
        text.fontSize = size;
        text.text = value;
        text.color = color;
        text.alignment = anchor == TextAnchor.MiddleCenter ? TextAlignmentOptions.Midline : TextAlignmentOptions.MidlineLeft;
        text.enableWordWrapping = false;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.raycastTarget = false;
        return text;
    }

    private static RectTransform Button(RectTransform parent, string name, Action action = null)
    {
        var rect = Surface(parent, name, Color.white);
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = rect.GetComponent<Image>();
        var colors = button.colors;
        colors.normalColor = new Color(.30f, .24f, .17f);
        colors.highlightedColor = new Color(.45f, .34f, .21f);
        colors.pressedColor = new Color(.22f, .17f, .12f);
        colors.selectedColor = colors.normalColor;
        colors.disabledColor = new Color(.21f, .19f, .17f, .42f);
        button.colors = colors;
        var navigation = button.navigation;
        navigation.mode = Navigation.Mode.None;
        button.navigation = navigation;
        button.interactable = action != null;
        if (action != null) button.onClick.AddListener((UnityAction)(() => action()));
        return rect;
    }

    private void FillLabel(RectTransform button, string value)
    {
        var label = Label(button, value, 18, Paper, TextAnchor.MiddleCenter);
        Place(label.rectTransform, 0, 0, 1, 1);
    }

    /**
        <summary>Fits a fixed text action to its font and padding, aligned to the right of its parent.</summary>
    */
    private float FitActionButton(RectTransform button, string value, int fontSize, float height, float rightInset)
    {
        var label = Label(button, value, fontSize, Paper, TextAnchor.MiddleCenter);
        const float padding = 12;
        float width = Mathf.Ceil(label.GetPreferredValues(value).x) + padding * 2;
        Place(button, 1, .5f, 1, .5f, -rightInset - width, -height / 2, -rightInset, height / 2);
        Place(label.rectTransform, 0, 0, 1, 1, padding, 0, -padding, 0);
        return width;
    }

    private void Header(RectTransform parent, string title, Action close)
    {
        var heading = Rect("Header", parent);
        Place(heading, 0, 1, 1, 1, 0, -50, 0, 0);
        var text = Label(heading, title, 29, Ink, TextAnchor.MiddleCenter);
        text.fontStyle = FontStyles.SmallCaps;
        Place(text.rectTransform, 0, 0, 1, 1, 46, 0, -46, 0);
        var button = Button(heading, "Close " + title, close);
        Place(button, 1, .5f, 1, .5f, -37, -17, 0, 17);
        FillLabel(button, "×");
    }

    /**
        <summary>Builds the paper background using the game's available interface textures and a fallback fill.</summary>
    */
    private RectTransform Parchment(RectTransform parent)
    {
        var paper = Surface(parent, "Panel surface", Color.clear);
        Place(paper, 0, 0, 1, 1);
        Place(Surface(paper, "Paper backing", Panel, false), 0, 0, 1, 1, 6, 6, -6, -6);
        if (parchment != null)
        {
            // BaseUI uses this sprite as a simple Image. Keep its frame width stable in the narrow Cursus panel.
            Vector4 uv = DataUtility.GetOuterUV(parchment);
            float[] u = { uv.x, Mathf.Lerp(uv.x, uv.z, .055f), Mathf.Lerp(uv.x, uv.z, .945f), uv.z };
            float[] v = { uv.y, Mathf.Lerp(uv.y, uv.w, .075f), Mathf.Lerp(uv.y, uv.w, .925f), uv.w };
            float[] anchors = { 0, 0, 1, 1 };
            float[] offsets = { 0, 25, -25, 0 };
            for (int y = 0; y < 3; y++)
                for (int x = 0; x < 3; x++)
                {
                    var art = Rect("Native parchment slice", paper).gameObject.AddComponent<RawImage>();
                    art.texture = parchment.texture;
                    art.uvRect = new UnityEngine.Rect(u[x], v[y], u[x + 1] - u[x], v[y + 1] - v[y]);
                    art.raycastTarget = false;
                    Place(art.rectTransform, anchors[x], anchors[y], anchors[x + 1], anchors[y + 1],
                        offsets[x], offsets[y], offsets[x + 1], offsets[y + 1]);
                }
        }
        else
            DrawOutline(paper, Muted, 2);
        var content = Rect("Panel content", paper);
        Place(content, 0, 0, 1, 1, 30, 26, -30, -24);
        return content;
    }

    private void StackCell(RectTransform row, int column, Color color, Faction faction, params string[] pieces)
    {
        var cell = Rect("Stack count", row);
        Place(cell, Columns[column], 0, Columns[column + 1], 1, 10, 0, -6, 0);
        StackCellContents(cell, color, faction, pieces);
    }

    private void StackCell(RectTransform button, Color color, Faction faction, params string[] pieces)
    {
        var cell = Rect("Stack count", button);
        Place(cell, 0, 0, 1, 1, 6, 0, -4, 0);
        StackCellContents(cell, color, faction, pieces);
    }

    /**
        <summary>Draws the goods or faction indicators and quantity in the allotted cell width.</summary>
    */
    private void StackCellContents(RectTransform cell, Color color, Faction faction, string[] pieces, string compact = null)
    {
        TMP_Text firstLabel = null;
        if (compact != null)
        {
            firstLabel = Label(cell, pieces[0], 15, color);
            float detailWidth = pieces.Sum(piece => firstLabel.GetPreferredValues(piece).x) + (pieces.Length - 1) * 18;
            if (detailWidth > cell.rect.width)
            {
                firstLabel.text = compact;
                firstLabel.enableAutoSizing = true;
                firstLabel.fontSizeMin = 11;
                firstLabel.fontSizeMax = 15;
                Place(firstLabel.rectTransform, 0, 0, 1, 1);
                return;
            }
        }
        var layout = cell.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.childAlignment = TextAnchor.MiddleLeft;
        layout.childControlWidth = true;
        layout.childControlHeight = false;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;
        layout.spacing = 2;
        if (faction != null) LoadFactionIcon(faction, InlineSprite(cell, "Faction emblem", 24));
        for (int i = 0; i < pieces.Length; i++)
        {
            var label = i == 0 && firstLabel != null ? firstLabel : Label(cell, pieces[i], 15, color);
            label.overflowMode = TextOverflowModes.Overflow;
            label.rectTransform.sizeDelta = new Vector2(0, 27);
            if (i == pieces.Length - 1) continue;
            var image = InlineSprite(cell, "Stack icon", 14);
            if (stackIconTexture != null)
            {
                Place(image.rectTransform, 0, 0, 1, 1);
                image.texture = stackIconTexture;
                image.enabled = true;
            }
            else
            {
                var fallback = Label(image.rectTransform.parent.GetComponent<RectTransform>(), "st", 11, Muted);
                Place(fallback.rectTransform, 0, 0, 1, 1);
            }
        }
    }

    private Texture2D CreateStackIconTexture()
    {
        Texture2D copy = null;
        try
        {
            var sprite = Resources.Load<Sprite>("market/quantity-cargo-icon");
            if (sprite == null || sprite.texture == null) return null;
            int width = Mathf.RoundToInt(sprite.rect.width);
            int height = Mathf.RoundToInt(sprite.rect.height);
            Vector4 uv = DataUtility.GetOuterUV(sprite);
            if (width <= 0 || height <= 0 || uv.z <= uv.x || uv.w <= uv.y) return null;

            var previous = RenderTexture.active;
            var output = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
            try
            {
                // Copy the native cube once so the table does not depend on the market sprite's lifetime.
                Graphics.Blit(sprite.texture, output, new Vector2(uv.z - uv.x, uv.w - uv.y), new Vector2(uv.x, uv.y));
                RenderTexture.active = output;
                copy = new Texture2D(width, height, TextureFormat.RGBA32, false);
                copy.ReadPixels(new UnityEngine.Rect(0, 0, width, height), 0, 0, false);
                bool hasColor = false;
                foreach (var pixel in copy.GetPixels32())
                {
                    if (pixel.a == 0 || pixel.r == pixel.g && pixel.g == pixel.b) continue;
                    hasColor = true;
                    break;
                }
                if (!hasColor) throw new InvalidDataException("The native cargo sprite did not produce visible cube artwork.");
                copy.Apply(false, true);
                copy.name = "Quaestor cargo stack icon";
                copy.hideFlags = HideFlags.DontUnloadUnusedAsset;
                return copy;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(output);
            }
        }
        catch (Exception error)
        {
            if (copy != null) UnityEngine.Object.Destroy(copy);
            ReportInterfaceReadError("stack icon texture", error);
            return null;
        }
    }

    private static RawImage InlineSprite(RectTransform parent, string name, float size)
    {
        var space = Rect(name, parent);
        space.sizeDelta = new Vector2(size, size);
        space.gameObject.AddComponent<LayoutElement>().preferredWidth = size;
        var image = Rect("Sprite texture", space).gameObject.AddComponent<RawImage>();
        image.raycastTarget = false;
        image.enabled = false;
        return image;
    }

    private static void DrawInlineSprite(RawImage image, Sprite sprite, float size)
    {
        if (image == null || sprite == null || sprite.texture == null || sprite.texture == Texture2D.whiteTexture) return;
        var source = sprite.rect.size;
        var uv = DataUtility.GetOuterUV(sprite);
        if (source.x <= 0 || source.y <= 0 || uv.z <= uv.x || uv.w <= uv.y) return;
        float scale = size / Mathf.Max(source.x, source.y) / 2;
        Place(image.rectTransform, .5f, .5f, .5f, .5f, -source.x * scale, -source.y * scale,
            source.x * scale, source.y * scale);
        image.uvRect = new UnityEngine.Rect(uv.x, uv.y, uv.z - uv.x, uv.w - uv.y);
        image.texture = sprite.texture;
        image.enabled = true;
    }

    private static RectTransform OutlinedRow(RectTransform parent, string name)
    {
        var rect = Surface(parent, name, Color.clear);
        DrawOutline(rect, new Color(.49f, .37f, .24f, .42f), 1);
        return rect;
    }

    private static void DrawOutline(RectTransform rect, Color tone, float width)
    {
        Place(Surface(rect, "Top edge", tone, false), 0, 1, 1, 1, 0, -width, 0, 0);
        Place(Surface(rect, "Bottom edge", tone, false), 0, 0, 1, 0, 0, 0, 0, width);
        Place(Surface(rect, "Left edge", tone, false), 0, 0, 0, 1, 0, 0, width, 0);
        Place(Surface(rect, "Right edge", tone, false), 1, 0, 1, 1, -width, 0, 0, 0);
    }

    private static RectTransform Scroll(RectTransform parent, int top, int inset, int height, out ScrollRect scroll)
    {
        var rect = Surface(parent, "Scroll", Color.clear);
        Place(rect, 0, 0, 1, 1, inset, inset, -inset, -top);
        var viewport = Rect("Viewport", rect);
        Place(viewport, 0, 0, 1, 1, 0, 0, -13, 0);
        viewport.gameObject.AddComponent<RectMask2D>();
        var content = Rect("Rows", viewport);
        content.pivot = new Vector2(0, 1);
        Place(content, 0, 1, 1, 1, 0, -height, 0, 0);

        var track = Surface(rect, "Scrollbar", new Color(.49f, .33f, .16f, .19f));
        Place(track, 1, 0, 1, 1, -10, 0, 0, 0);
        var slider = Rect("Sliding area", track);
        Place(slider, 0, 0, 1, 1, 2, 1, -2, -1);
        var handle = Surface(slider, "Thumb", Muted, false);
        Place(handle, 0, 0, 1, 1);
        var bar = track.gameObject.AddComponent<Scrollbar>();
        bar.direction = Scrollbar.Direction.BottomToTop;
        bar.handleRect = handle;
        bar.targetGraphic = handle.GetComponent<Image>();
        scroll = rect.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = viewport;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 30;
        scroll.verticalScrollbar = bar;
        scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        ScrollToTop(scroll);
        return content;
    }

    private static void DrawTrash(RectTransform parent)
    {
        Place(Surface(parent, "Bin body", Paper, false), .28f, .24f, .72f, .58f);
        Place(Surface(parent, "Bin lid", Paper, false), .23f, .63f, .77f, .71f);
        Place(Surface(parent, "Bin handle", Paper, false), .41f, .74f, .59f, .79f);
    }

    private static void DrawArrow(RectTransform parent, bool up)
    {
        var symbol = Rect("Arrow", parent);
        Place(symbol, .5f, .5f, .5f, .5f, -6, -8, 6, 8);
        if (!up) symbol.localEulerAngles = new Vector3(0, 0, 180);
        Place(Surface(symbol, "Shaft", Paper, false), .43f, 0, .57f, .9f);
        var left = Surface(symbol, "Left tip", Paper, false);
        Place(left, .08f, .65f, .56f, .75f);
        left.localEulerAngles = new Vector3(0, 0, 45);
        var right = Surface(symbol, "Right tip", Paper, false);
        Place(right, .44f, .65f, .92f, .75f);
        right.localEulerAngles = new Vector3(0, 0, -45);
    }

    private static Image Glyph(RectTransform parent, int left, int bottom, int right, int top)
    {
        var rect = Rect("Native icon", parent);
        Place(rect, 0, 0, 0, 0, left, bottom, right, top);
        var icon = rect.gameObject.AddComponent<Image>();
        icon.raycastTarget = false;
        icon.preserveAspect = true;
        icon.enabled = false;
        return icon;
    }

    private static Texture2D LoadArt(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(
            $"VagrusQuaestor.Interface.Art.{name}.png") ?? throw new FileNotFoundException(name);
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        if (!ImageConversion.LoadImage(texture, bytes.ToArray(), true))
            throw new InvalidDataException($"Unable to load {name} icon.");
        texture.wrapMode = TextureWrapMode.Clamp;
        return texture;
    }

    private static void Picture(RectTransform parent, Texture texture, UnityEngine.Rect uv, int left, int bottom, int right, int top)
    {
        var rect = Rect("Launcher art", parent);
        Place(rect, 0, 0, 0, 0, left, bottom, right, top);
        var image = rect.gameObject.AddComponent<RawImage>();
        image.texture = texture;
        image.raycastTarget = false;
        image.uvRect = uv;
    }
}
