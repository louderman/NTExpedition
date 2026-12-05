using TMPro;
using UnityEngine;
using UnityEngine.UI;

internal static class GameplayUiStyle
{
    internal const float ToolbarHeight = 38;
    internal const float ToolbarFontSize = 19;
    internal static readonly Color Panel = new Color32(23, 31, 34, 248);
    internal static readonly Color Track = new Color32(43, 57, 59, 255);
    internal static readonly Color Edge = new Color32(77, 97, 100, 255);
    internal static readonly Color Text = new Color32(244, 231, 199, 255);
    internal static readonly Color Cyan = new Color32(99, 187, 176, 255);
    internal static readonly Color Amber = new Color32(240, 178, 70, 255);
    internal static readonly Color Danger = new Color32(227, 117, 112, 255);

    internal static void Place(RectTransform rect, Vector2 anchor, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = anchor;
        rect.localScale = Vector3.one;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    internal static Image Block(Transform parent, string name, Color color)
    {
        var image = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        image.transform.SetParent(parent, false);
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    internal static void Frame(Image image, Color fill, Color edge)
    {
        image.sprite = null;
        image.color = fill;
        var outline = image.GetComponent<Outline>();
        if (outline == null) outline = image.gameObject.AddComponent<Outline>();
        outline.effectColor = edge;
        outline.effectDistance = new Vector2(1, -1);
        outline.useGraphicAlpha = false;
    }

    internal static TMP_Text Label(Transform parent, string name, string value, float size,
        TextAlignmentOptions alignment = TextAlignmentOptions.Center, TMP_FontAsset font = null)
    {
        var label = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TMP_Text>();
        label.transform.SetParent(parent, false);
        label.font = font != null ? font : TMP_Settings.defaultFontAsset;
        label.color = Text;
        label.fontSize = size;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Ellipsis;
        label.alignment = alignment;
        label.raycastTarget = false;
        label.text = value;
        return label;
    }
}
