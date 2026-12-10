using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public class HandUI : MonoBehaviour
{
    const string DragPrefix = "Dragging ";
    const string WieldPrefix = "Wielding ";
    const string OccupiedLabel = "Dragging crate";
    const float HeldNameSeconds = 2f;
    const float HandCenter = 88f;
    const float HandWidth = 42f;
    const float HandHeight = 40f;
    const float HandBottom = 25f;
    const float StatusWidth = 170f;
    const float StatusHeight = 21f;

    [SerializeField] private Image leftHighlight;
    [SerializeField] private Image rightHighlight;
    [SerializeField] private Image leftSlot;
    [SerializeField] private Image rightSlot;
    [SerializeField] private Image backpackSlot;
    [SerializeField] private HandSystem handSystem;
    [SerializeField] private TMP_FontAsset occupiedLabelFont;
    // Dan's authored hand-status bars (static Images beside each slot, copied verbatim into every HUD). Optional:
    // when left unassigned they are looked up by name next to the hand slots, so no scene edit is required.
    [SerializeField] private RectTransform leftStatusBar;
    [SerializeField] private RectTransform rightStatusBar;
    const string LeftStatusBarName = "LeftHandStatusBar";
    const string RightStatusBarName = "RightHandStatusBar";
    public RectTransform LeftStatusBar => leftStatusBar;
    public RectTransform RightStatusBar => rightStatusBar;
    Image leftItemIcon, rightItemIcon;
    TMP_Text leftLabel, rightLabel;
    Image leftOccupiedIcon, rightOccupiedIcon;
    float leftNameUntil, rightNameUntil;
    // True once ApplyWieldIcons has painted the wielding item into BOTH slots, so the frame the grip ends is
    // the only one that has to hand the slots back to their own held items.
    bool wieldRestorePending;
    public Image LeftItemIcon => leftItemIcon;
    public Image RightItemIcon => rightItemIcon;
    public Image LeftSlot => leftSlot;
    public Image RightSlot => rightSlot;
    public Image BackpackSlot => backpackSlot;
    // Back slot (kanban t_072618ed): the authored slot (HomeShip) keeps its authored rect and empty "back" art; the
    // equipped bag's own icon is drawn inside it. HUDs that never had the slot authored (both exploration maps)
    // get a runtime copy at the identical rect next to the hand slots, so the slot exists on every map.
    const string BackpackEmptySprite = "HandUI/back";
    static readonly Vector2 BackpackSlotPosition = new Vector2(-156f, 21f);
    Image backpackIcon;
    BackpackEquipment backpack;
    public Image BackpackIcon => backpackIcon;
    public BackpackEquipment Backpack => backpack;
    public bool BackpackSlotIsRuntime { get; private set; }
    public Image LeftOccupiedIcon => leftOccupiedIcon;
    public Image RightOccupiedIcon => rightOccupiedIcon;

    bool styled;
    Outline leftFrame;
    Outline rightFrame;
    Outline leftActiveFrame;
    Outline rightActiveFrame;

    void OnEnable()
    {
        if (GetComponent<CombatModeHud>() == null) gameObject.AddComponent<CombatModeHud>();
        if (handSystem == null || leftHighlight == null || rightHighlight == null) return;
        if (leftItemIcon == null) leftItemIcon = MakeIcon(leftHighlight.transform, "Left held item");
        if (rightItemIcon == null) rightItemIcon = MakeIcon(rightHighlight.transform, "Right held item");
        if (leftLabel == null)
            leftLabel = CreateStatus(leftSlot != null ? leftSlot : leftHighlight, -1f, LeftStatusBarName,
                "Left hand status", ref leftStatusBar);
        if (rightLabel == null)
            rightLabel = CreateStatus(rightSlot != null ? rightSlot : rightHighlight, 1f, RightStatusBarName,
                "Right hand status", ref rightStatusBar);
        WieldFeedback.ResetSceneCache();
        if (leftOccupiedIcon == null) leftOccupiedIcon = MakeIcon(leftHighlight.transform, "Left hand drag icon");
        if (rightOccupiedIcon == null) rightOccupiedIcon = MakeIcon(rightHighlight.transform, "Right hand drag icon");
        leftHighlight.raycastTarget = false;
        rightHighlight.raycastTarget = false;
        BindSlot(leftSlot, HandSystem.HandSlot.Left);
        BindSlot(rightSlot, HandSystem.HandSlot.Right);
        BindBackpackSlot();
        if (!styled) StyleSlots();
        handSystem.HandChanged += DisplayHand;
        handSystem.HeldItemChanged += DisplayItem;
        handSystem.WieldChanged += DisplayWield;
        handSystem.DragHandReservedChanged += DisplayOccupied;
        DisplayHand(handSystem.CurrentHandSlot);
        DisplayItem(HandSystem.HandSlot.Left, handSystem.HeldItem(HandSystem.HandSlot.Left));
        DisplayItem(HandSystem.HandSlot.Right, handSystem.HeldItem(HandSystem.HandSlot.Right));
        DisplayOccupied(HandSystem.HandSlot.Left, handSystem.IsDragHandReserved(HandSystem.HandSlot.Left));
        DisplayOccupied(HandSystem.HandSlot.Right, handSystem.IsDragHandReserved(HandSystem.HandSlot.Right));
    }

    void StyleSlots()
    {
        if (leftSlot == null || rightSlot == null || backpackSlot == null) return;
        styled = true;
        StyleHand(leftSlot, leftHighlight, "Left Hand", -HandCenter);
        StyleHand(rightSlot, rightHighlight, "Right Hand", HandCenter);
        leftFrame = leftSlot.GetComponent<Outline>();
        rightFrame = rightSlot.GetComponent<Outline>();
        leftActiveFrame = leftHighlight.GetComponent<Outline>();
        rightActiveFrame = rightHighlight.GetComponent<Outline>();
        var anchor = new Vector2(.5f, 0);
        GameplayUiStyle.Place(backpackSlot.rectTransform, anchor, new Vector2(0, 21), new Vector2(91, 28));
        GameplayUiStyle.Frame(backpackSlot, new Color32(35, 68, 69, 255), GameplayUiStyle.Cyan);
        var label = GameplayUiStyle.Label(backpackSlot.transform, "Backpack label", "Backpack", 13);
        GameplayUiStyle.Place(label.rectTransform, new Vector2(0, .5f), new Vector2(21, 0), new Vector2(65, 24));
        GameplayUiStyle.Place(backpackIcon.rectTransform, new Vector2(0, .5f), new Vector2(7, 0), new Vector2(14, 14));
    }

    static void StyleHand(Image slot, Image highlight, string caption, float x)
    {
        var anchor = new Vector2(.5f, 0);
        var position = new Vector2(x, HandBottom);
        var size = new Vector2(HandWidth, HandHeight);
        GameplayUiStyle.Place(slot.rectTransform, anchor, position, size);
        GameplayUiStyle.Frame(slot, GameplayUiStyle.Panel, GameplayUiStyle.Edge);
        var nestedHighlight = highlight.transform.parent == slot.transform;
        GameplayUiStyle.Place(highlight.rectTransform, anchor, nestedHighlight ? Vector2.zero : position, size);
        GameplayUiStyle.Frame(highlight, new Color32(31, 53, 54, 255), GameplayUiStyle.Cyan);
        var label = GameplayUiStyle.Label(slot.transform, caption, caption, 12);
        GameplayUiStyle.Place(label.rectTransform, anchor, new Vector2(0, -16), new Vector2(81, 16));
    }

    void Update()
    {
        if (handSystem == null) return;
        ApplyStatus(HandSystem.HandSlot.Left);
        ApplyStatus(HandSystem.HandSlot.Right);
        ApplyWieldIcons();
        WieldFeedback.Tick();
        UpdateDropTarget();
    }

    void OnGUI() => InventorySandbox.DrawWorldDragPreview();

    void UpdateDropTarget()
    {
        if (!styled) return;
        var target = InventorySandbox.HasActiveDrag && Mouse.current != null &&
            TryGetHandAt(Mouse.current.position.ReadValue(), out var hand) &&
            InventorySandbox.CanDropInHand(handSystem, hand) ? hand : (HandSystem.HandSlot?)null;
        leftFrame.effectColor = target == HandSystem.HandSlot.Left ? GameplayUiStyle.Amber : GameplayUiStyle.Edge;
        rightFrame.effectColor = target == HandSystem.HandSlot.Right ? GameplayUiStyle.Amber : GameplayUiStyle.Edge;
        leftActiveFrame.effectColor = target == HandSystem.HandSlot.Left ? GameplayUiStyle.Amber : GameplayUiStyle.Cyan;
        rightActiveFrame.effectColor = target == HandSystem.HandSlot.Right ? GameplayUiStyle.Amber : GameplayUiStyle.Cyan;
    }

    /// <summary>True while that hand's status row is on screen - a held item's name or a drag (used by tests).</summary>
    public bool IsStatusShown(HandSystem.HandSlot hand)
    {
        var label = hand == HandSystem.HandSlot.Left ? leftLabel : rightLabel;
        return label != null && label.enabled;
    }

    /// <summary>True while the status row of that hand is the drag state ("Dragging ...", used by the drag observer).</summary>
    public bool IsOccupiedShown(HandSystem.HandSlot hand) =>
        StatusText(hand)?.StartsWith(DragPrefix, System.StringComparison.Ordinal) == true;

    /// <summary>
    /// True while that hand's status row is the two-handed wield line ("Wielding ...", the same text in both
    /// bars). Exposed so the executable self-test can assert the rule through the real HUD, not a re-derivation.
    /// </summary>
    public bool IsWieldShown(HandSystem.HandSlot hand)
    {
        var label = hand == HandSystem.HandSlot.Left ? leftLabel : rightLabel;
        return label != null && label.enabled &&
               label.text.StartsWith(WieldPrefix, System.StringComparison.Ordinal);
    }

    /// <summary>True while the drag icon for that hand is on screen (used by the drag observer).</summary>
    public bool IsOccupiedIconShown(HandSystem.HandSlot hand)
    {
        var icon = hand == HandSystem.HandSlot.Left ? leftOccupiedIcon : rightOccupiedIcon;
        return icon != null && icon.enabled && icon.sprite != null;
    }

    /// <summary>The sprite a hand's drag icon is showing, or null when it is not showing one.</summary>
    public Sprite OccupiedIconSprite(HandSystem.HandSlot hand)
    {
        var icon = hand == HandSystem.HandSlot.Left ? leftOccupiedIcon : rightOccupiedIcon;
        return icon != null && icon.enabled ? icon.sprite : null;
    }

    /// <summary>The status row's current text for that hand, or null when the row is hidden.</summary>
    public string StatusText(HandSystem.HandSlot hand)
    {
        var label = hand == HandSystem.HandSlot.Left ? leftLabel : rightLabel;
        return label != null && label.enabled ? label.text : null;
    }

    /// <summary>The sprite the status row is showing for that hand, or null (slot icon / nothing).</summary>
    public Sprite StatusIconSprite(HandSystem.HandSlot hand)
    {
        var icon = hand == HandSystem.HandSlot.Left ? leftOccupiedIcon : rightOccupiedIcon;
        return icon != null && icon.enabled ? icon.sprite : null;
    }

    public string OccupiedText => OccupiedLabel;
    internal bool TryGetHandAt(Vector2 point, out HandSystem.HandSlot hand)
    {
        hand = HandSystem.HandSlot.Left;
        if (Contains(leftSlot, point)) return true;
        hand = HandSystem.HandSlot.Right;
        return Contains(rightSlot, point);
    }

    static bool Contains(Image slot, Vector2 point)
    {
        if (slot == null || !slot.isActiveAndEnabled) return false;
        var canvas = slot.canvas;
        var camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        return RectTransformUtility.RectangleContainsScreenPoint(slot.rectTransform, point, camera);
    }

    void BindSlot(Image slot, HandSystem.HandSlot hand)
    {
        if (slot == null) return;
        slot.raycastTarget = true;
        var target = slot.GetComponent<HandSlotClickTarget>();
        if (target == null) target = slot.gameObject.AddComponent<HandSlotClickTarget>();
        target.Configure(handSystem, hand, this);
    }
    void OnDisable()
    {
        if (handSystem == null) return;
        handSystem.HandChanged -= DisplayHand;
        handSystem.HeldItemChanged -= DisplayItem;
        handSystem.WieldChanged -= DisplayWield;
        handSystem.DragHandReservedChanged -= DisplayOccupied;
        if (backpack != null) backpack.Changed -= DisplayBackpack;
    }

    void BindBackpackSlot()
    {
        if (backpackSlot == null && leftSlot != null)
        {
            var go = new GameObject("BackpackSlot", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            var rect = (RectTransform)go.transform;
            var template = leftSlot.rectTransform;
            rect.SetParent(template.parent, false);
            rect.anchorMin = template.anchorMin; rect.anchorMax = template.anchorMax; rect.pivot = template.pivot;
            rect.sizeDelta = template.sizeDelta; rect.localScale = template.localScale;
            rect.anchoredPosition = BackpackSlotPosition;
            backpackSlot = go.GetComponent<Image>();
            var art = Resources.LoadAll<Sprite>(BackpackEmptySprite);   // the authored art is a Multiple-mode sheet
            backpackSlot.sprite = art != null && art.Length > 0 ? art[0] : null;
            BackpackSlotIsRuntime = true;
        }
        if (backpackSlot == null) return;
        backpack = BackpackEquipment.For(handSystem);
        backpackSlot.raycastTarget = true;
        var target = backpackSlot.GetComponent<BackpackSlotClickTarget>();
        if (target == null) target = backpackSlot.gameObject.AddComponent<BackpackSlotClickTarget>();
        target.Configure(backpack);
        if (backpackIcon == null) backpackIcon = MakeIcon(backpackSlot.transform, "Equipped bag icon");
        backpack.Changed -= DisplayBackpack;
        backpack.Changed += DisplayBackpack;
        DisplayBackpack();
    }

    void DisplayBackpack()
    {
        if (backpackIcon == null) return;
        var bag = backpack != null ? backpack.Equipped : null;
        backpackIcon.sprite = bag != null && bag.Definition != null ? bag.Definition.ItemIcon : null;
        backpackIcon.enabled = backpackIcon.sprite != null;
    }

    // What one hand should say right now, read from the authoritative state:
    //   a two-handed wield -> "Wielding <short name>" in BOTH bars (kanban t_e3f9cbfe: the item occupies both
    //                         hands, so both bars show the same line and no offhand item can be shown there)
    //   a drag (fixture booking, or a loose item taken hold of) -> "Dragging <display name>" + its own icon
    //   a held item                                             -> the item's bare authored display name
    //   empty                                                   -> nothing
    void Resolve(HandSystem.HandSlot hand, out string text, out Sprite icon)
    {
        text = null;
        icon = null;
        if (handSystem == null) return;
        // The wield line wins over everything: while an item is gripped two-handed it physically owns both
        // hands, and the offhand is reserved by the wield itself, so there is nothing else to report there.
        var wielded = handSystem.TwoHandWieldedItem;
        if (wielded != null && wielded.Definition != null)
        {
            text = WieldPrefix + wielded.Definition.ShortName;
            return;
        }
        if (handSystem.IsDragHandReserved(hand))
        {
            var name = handSystem.DragReservedName;
            text = DragPrefix + (string.IsNullOrEmpty(name) ? "crate" : name);
            icon = handSystem.DragIconFor(hand);
            return;
        }
        // A loose-item drag books no hand (hand eligibility is deliberately unchanged), so its presentation is
        // read straight off the drag system, anchored to the hand the grab was started from.
        var drag = handSystem.DragSystem;
        if (drag != null && drag.IsDragging && drag.DraggedItem != null && drag.DragHand == hand)
        {
            text = DragPrefix + ItemDragSystem.ItemDisplayName(drag.DraggedItem);
            icon = drag.DraggedItem.Definition != null ? drag.DraggedItem.Definition.ItemIcon : null;
            return;
        }
        float until = hand == HandSystem.HandSlot.Left ? leftNameUntil : rightNameUntil;
        if (Time.unscaledTime >= until) return;
        var held = handSystem.HeldItem(hand);
        if (held != null) text = ItemDragSystem.ItemDisplayName(held);
    }

    void ApplyStatus(HandSystem.HandSlot hand)
    {
        var label = hand == HandSystem.HandSlot.Left ? leftLabel : rightLabel;
        var icon = hand == HandSystem.HandSlot.Left ? leftOccupiedIcon : rightOccupiedIcon;
        if (label == null || icon == null) return;
        Resolve(hand, out string text, out Sprite sprite);
        bool show = !string.IsNullOrEmpty(text);
        if (label.text != (text ?? string.Empty)) label.text = text ?? string.Empty;
        label.enabled = show;
        if (icon.sprite != sprite) icon.sprite = sprite;
        icon.enabled = sprite != null;
        var itemIcon = hand == HandSystem.HandSlot.Left ? leftItemIcon : rightItemIcon;
        if (itemIcon != null) itemIcon.enabled = itemIcon.sprite != null && !icon.enabled;
    }

    // The two slots still show the item's own icon while it is wielded two-handed: the wield line is the
    // LABEL, and a slot with no icon would read as an empty hand next to it. The owning hand's icon is already
    // correct from DisplayItem; this copies it to the reserved offhand so both slots agree.
    //
    // It deliberately does NOTHING while nothing is wielded: the per-hand icons are DisplayItem's business, and
    // writing to them every frame regardless would fight that (it would re-enable a slot the release path had
    // just cleared, and mask a genuinely empty hand).
    void ApplyWieldIcons()
    {
        var wielded = handSystem != null ? handSystem.TwoHandWieldedItem : null;
        bool wielding = wielded != null && wielded.Definition != null && wielded.Definition.ItemIcon != null;
        if (!wielding)
        {
            if (wieldRestorePending)
            {
                // The grip just ended: hand each slot back to its own held item, once.
                RestoreItemIcon(HandSystem.HandSlot.Left, leftItemIcon);
                RestoreItemIcon(HandSystem.HandSlot.Right, rightItemIcon);
                wieldRestorePending = false;
            }
            return;
        }
        wieldRestorePending = true;
        var icon = wielded.Definition.ItemIcon;
        if (leftItemIcon != null) { leftItemIcon.sprite = icon; leftItemIcon.enabled = true; }
        if (rightItemIcon != null) { rightItemIcon.sprite = icon; rightItemIcon.enabled = true; }
    }

    void RestoreItemIcon(HandSystem.HandSlot hand, Image icon)
    {
        if (icon == null) return;
        var held = handSystem != null ? handSystem.HeldItem(hand) : null;
        icon.sprite = held != null && held.Definition != null ? held.Definition.ItemIcon : null;
        icon.enabled = icon.sprite != null;
    }

    void DisplayOccupied(HandSystem.HandSlot hand, bool reserved) { ApplyStatus(hand); }

    void DisplayWield(ItemComponent item, bool wielding)
    {
        if (wielding) return;
        if (handSystem.HeldItem(HandSystem.HandSlot.Left) == item)
            RevealHeldName(HandSystem.HandSlot.Left);
        else if (handSystem.HeldItem(HandSystem.HandSlot.Right) == item)
            RevealHeldName(HandSystem.HandSlot.Right);
    }

    /// <summary>Screen-space rect of a hand's status label, so a run can prove where the HUD put it.</summary>
    public Rect OccupiedLabelScreenRect(HandSystem.HandSlot hand)
    {
        var label = hand == HandSystem.HandSlot.Left ? leftLabel : rightLabel;
        return label == null ? new Rect() : ScreenRectOf(label.rectTransform);
    }
    /// <summary>Screen-space rect of a hand's drag icon, mirroring OccupiedLabelScreenRect.</summary>
    public Rect OccupiedIconScreenRect(HandSystem.HandSlot hand)
    {
        var icon = hand == HandSystem.HandSlot.Left ? leftOccupiedIcon : rightOccupiedIcon;
        return icon == null ? new Rect() : ScreenRectOf(icon.rectTransform);
    }
    /// <summary>Screen-space rect of the authored status bar of that hand (empty when the HUD has none).</summary>
    public Rect StatusBarScreenRect(HandSystem.HandSlot hand)
    {
        var bar = hand == HandSystem.HandSlot.Left ? leftStatusBar : rightStatusBar;
        return bar == null ? new Rect() : ScreenRectOf(bar);
    }
    /// <summary>True when that hand's label is a child of its authored bar and its rect lies inside the bar's.</summary>
    public bool IsLabelOnStatusBar(HandSystem.HandSlot hand)
    {
        var label = hand == HandSystem.HandSlot.Left ? leftLabel : rightLabel;
        var bar = hand == HandSystem.HandSlot.Left ? leftStatusBar : rightStatusBar;
        if (label == null || bar == null || label.transform.parent != bar) return false;
        Rect l = ScreenRectOf(label.rectTransform), b = ScreenRectOf(bar);
        return l.width > 1f && l.xMin >= b.xMin - .5f && l.xMax <= b.xMax + .5f && l.yMin >= b.yMin - .5f && l.yMax <= b.yMax + .5f;
    }

    // Overlay canvas: world space == screen pixels. Corners handle the canvas scale and the right bar's mirror.
    static Rect ScreenRectOf(RectTransform rt)
    {
        var c = new Vector3[4];
        rt.GetWorldCorners(c);
        Vector2 min = RectTransformUtility.WorldToScreenPoint(null, c[0]), max = min;
        for (int i = 1; i < 4; i++)
        {
            var p = RectTransformUtility.WorldToScreenPoint(null, c[i]);
            min = Vector2.Min(min, p); max = Vector2.Max(max, p);
        }
        return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }

    TMP_Text CreateStatus(Image slot, float side, string barName, string labelName,
        ref RectTransform bar)
    {
        var parent = slot.transform.parent;
        if (bar == null) bar = parent.Find(barName) as RectTransform;
        if (bar == null)
        {
            bar = new GameObject(barName, typeof(RectTransform)).GetComponent<RectTransform>();
            bar.SetParent(parent, false);
        }

        foreach (var legacyGraphic in bar.GetComponentsInChildren<Graphic>(true))
            legacyGraphic.enabled = false;

        const float gap = 8f;
        GameplayUiStyle.Place(bar, new Vector2(.5f, 0),
            new Vector2(side * HandCenter, HandBottom + HandHeight + gap),
            new Vector2(StatusWidth, StatusHeight));
        bar.SetAsLastSibling();
        var label = GameplayUiStyle.Label(bar, labelName, string.Empty, 13f, font: occupiedLabelFont);
        label.rectTransform.anchorMin = Vector2.zero;
        label.rectTransform.anchorMax = Vector2.one;
        label.rectTransform.offsetMin = new Vector2(6f, 0);
        label.rectTransform.offsetMax = new Vector2(-6f, 0);
        label.enableAutoSizing = true;
        label.fontSizeMin = 12f;
        label.fontSizeMax = 13f;
        label.outlineColor = new Color32(6, 10, 13, 255);
        label.outlineWidth = .26f;
        label.fontMaterial.EnableKeyword(ShaderUtilities.Keyword_Outline);
        label.enabled = false;
        return label;
    }

    static Image MakeIcon(Transform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        var rect = (RectTransform)go.transform; rect.SetParent(parent, false);
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(2, 2); rect.offsetMax = new Vector2(-2, -2);
        var image = go.GetComponent<Image>(); image.raycastTarget = false; image.preserveAspect = true; image.enabled = false;
        return image;
    }
    void DisplayItem(HandSystem.HandSlot hand, ItemComponent item)
    {
        var icon = hand == HandSystem.HandSlot.Left ? leftItemIcon : rightItemIcon;
        if (icon == null) return;
        icon.sprite = item != null && item.Definition != null ? item.Definition.ItemIcon : null;
        icon.enabled = icon.sprite != null;
        if (item != null) RevealHeldName(hand);
        else
        {
            SetHeldNameExpiry(hand, 0);
            ApplyStatus(hand);
        }
    }

    internal void RevealHeldName(HandSystem.HandSlot hand)
    {
        if (!isActiveAndEnabled || handSystem.HeldItem(hand) == null) return;
        SetHeldNameExpiry(hand, Time.unscaledTime + HeldNameSeconds);
        ApplyStatus(hand);
    }

    void SetHeldNameExpiry(HandSystem.HandSlot hand, float until)
    {
        if (hand == HandSystem.HandSlot.Left) leftNameUntil = until;
        else rightNameUntil = until;
    }

    public void DisplayHand(HandSystem.HandSlot slot)
    {
        if (leftHighlight != null) leftHighlight.enabled = slot == HandSystem.HandSlot.Left;
        if (rightHighlight != null) rightHighlight.enabled = slot == HandSystem.HandSlot.Right;
        if (handSystem != null) RevealHeldName(slot);
    }
}

public class BackpackSlotClickTarget : MonoBehaviour, IPointerClickHandler
{
    BackpackEquipment backpack;
    public void Configure(BackpackEquipment equipment) { backpack = equipment; }
    public void OnPointerClick(PointerEventData eventData)
    {
        if (backpack == null) return;
        if (eventData.button == PointerEventData.InputButton.Left) backpack.ToggleWindow();
    }
}

public class HandSlotClickTarget : MonoBehaviour, IPointerClickHandler, IBeginDragHandler, IDragHandler, IEndDragHandler, IPointerEnterHandler
{
    HandSystem handSystem;
    HandUI ui;
    HandSystem.HandSlot hand;
    public void Configure(HandSystem system, HandSystem.HandSlot slot, HandUI handUi)
    {
        handSystem = system;
        hand = slot;
        ui = handUi;
    }

    public void OnPointerEnter(PointerEventData eventData) => ui.RevealHeldName(hand);

    public void OnBeginDrag(PointerEventData eventData)
    {
        if (eventData.button == PointerEventData.InputButton.Left)
            InventorySandbox.BeginHandDrag(handSystem, hand);
    }

    public void OnDrag(PointerEventData eventData) { }

    public void OnEndDrag(PointerEventData eventData)
    {
        if (eventData.button == PointerEventData.InputButton.Left)
            InventorySandbox.DropHandDrag(eventData.position);
    }

    void OnDisable() => InventorySandbox.CancelHandDrag(handSystem, hand);

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button == PointerEventData.InputButton.Left && handSystem != null)
        {
            if (hand != handSystem.CurrentHandSlot &&
                handSystem.TryLoadActiveShellInto(handSystem.HeldItem(hand)))
                return;
            handSystem.SelectHand(hand);
        }
    }
}
