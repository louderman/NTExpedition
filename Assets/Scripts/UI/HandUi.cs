using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public class HandUI : MonoBehaviour
{
    // Slot icons show the held item or current world drag. Status text sits alongside each slot.
    const string DragPrefix = "Dragging ";
    const string WieldPrefix = "Wielding ";
    const float StatusIconSize = 16f;
    const float StatusIconGap = 3f;
    const float StatusLabelWidth = 110f;
    const float StatusLabelHeight = 16f;
    const float StatusRowWidth = StatusIconSize + StatusIconGap + StatusLabelWidth;   // 129
    const float StatusRowInnerGap = 2f;                                              // slot centre -> row's inner edge
    static readonly Color StatusBackdropColor = new Color(.07f, .07f, .08f, .95f);    // InventorySandbox.Frame
    // Compatibility label for the incoming drag observer API.
    const string OccupiedLabel = "Dragging crate";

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
    // Text inset inside the bar sprite (9-slice border L4 B4 R7 T6) so glyphs never touch the bar's rim.
    const float BarInsetLeft = 6f, BarInsetRight = 9f, BarInsetBottom = 5f, BarInsetTop = 7f;
    static readonly Color BarLabelColor = new Color(0.96f, 0.66f, 0.16f);   // project accent orange, lifted for the dark bar
    public RectTransform LeftStatusBar => leftStatusBar;
    public RectTransform RightStatusBar => rightStatusBar;
    Image leftItemIcon, rightItemIcon;
    TextMeshProUGUI leftLabel, rightLabel;
    Image leftOccupiedIcon, rightOccupiedIcon;
    Image leftBackdrop, rightBackdrop;
    string leftShownText, rightShownText;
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
        var leftParent = leftSlot != null ? leftSlot.transform : leftHighlight.transform;
        var rightParent = rightSlot != null ? rightSlot.transform : rightHighlight.transform;
        float leftOutward = Outward(HandSystem.HandSlot.Left);
        float rightOutward = Outward(HandSystem.HandSlot.Right);
        if (leftStatusBar == null) leftStatusBar = FindStatusBar(leftParent, LeftStatusBarName);
        if (rightStatusBar == null) rightStatusBar = FindStatusBar(rightParent, RightStatusBarName);
        // Authored bar present: the text goes ON that bar (the bar is its background) and the drag icon goes
        // into the hand's own slot, so no floating backdrop row is created at all. Without a bar (an older or
        // stripped HUD) the original floating row is kept as the fallback.
        if (leftLabel == null)
            leftLabel = leftStatusBar != null ? MakeBarLabel(leftStatusBar, "Left hand status")
                                              : MakeStatusLabel(leftParent, "Left hand status", leftOutward);
        if (rightLabel == null)
            rightLabel = rightStatusBar != null ? MakeBarLabel(rightStatusBar, "Right hand status")
                                                : MakeStatusLabel(rightParent, "Right hand status", rightOutward);
        // A new scene means new HUD objects: drop the cached wield-feedback label (a child of the previous
        // scene's bar) so the next refusal rebuilds it against this scene's bars.
        WieldFeedback.ResetSceneCache();
        if (leftBackdrop == null && leftStatusBar == null)
            leftBackdrop = MakeBackdrop(leftParent, "Left hand status backdrop", leftOutward);
        if (rightBackdrop == null && rightStatusBar == null)
            rightBackdrop = MakeBackdrop(rightParent, "Right hand status backdrop", rightOutward);
        if (leftOccupiedIcon == null)
            leftOccupiedIcon = leftStatusBar != null && leftSlot != null ? MakeSlotDragIcon(leftSlot.transform, "Left hand drag icon")
                                                                           : MakeDragIcon(leftParent, "Left hand drag icon", leftOutward);
        if (rightOccupiedIcon == null)
            rightOccupiedIcon = rightStatusBar != null && rightSlot != null ? MakeSlotDragIcon(rightSlot.transform, "Right hand drag icon")
                                                                             : MakeDragIcon(rightParent, "Right hand drag icon", rightOutward);
        leftHighlight.raycastTarget = false;
        rightHighlight.raycastTarget = false;
        BindSlot(leftSlot, HandSystem.HandSlot.Left);
        BindSlot(rightSlot, HandSystem.HandSlot.Right);
        BindBackpackSlot();
        if (!styled) StyleSlots();
        handSystem.HandChanged += DisplayHand;
        handSystem.HeldItemChanged += DisplayItem;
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
        StyleHand(leftSlot, leftHighlight, leftStatusBar, leftLabel, "Left Hand", -88);
        StyleHand(rightSlot, rightHighlight, rightStatusBar, rightLabel, "Right Hand", 88);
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

    static void StyleHand(Image slot, Image highlight, RectTransform bar, TMP_Text status, string caption, float x)
    {
        var anchor = new Vector2(.5f, 0);
        var position = new Vector2(x, 25);
        var size = new Vector2(42, 40);
        GameplayUiStyle.Place(slot.rectTransform, anchor, position, size);
        GameplayUiStyle.Frame(slot, GameplayUiStyle.Panel, GameplayUiStyle.Edge);
        var nestedHighlight = highlight.transform.parent == slot.transform;
        GameplayUiStyle.Place(highlight.rectTransform, anchor, nestedHighlight ? Vector2.zero : position, size);
        GameplayUiStyle.Frame(highlight, new Color32(31, 53, 54, 255), GameplayUiStyle.Cyan);
        var label = GameplayUiStyle.Label(slot.transform, caption, caption, 12);
        GameplayUiStyle.Place(label.rectTransform, anchor, new Vector2(0, -16), new Vector2(81, 16));
        if (bar == null) return;
        GameplayUiStyle.Place(bar, anchor, new Vector2(x + Mathf.Sign(x) * 75, 36), new Vector2(101, 21));
        foreach (var legacyGraphic in bar.GetComponentsInChildren<Image>(true))
            legacyGraphic.enabled = false;
        status.rectTransform.localScale = Vector3.one;
        status.color = GameplayUiStyle.Text;
        status.font = TMP_Settings.defaultFontAsset;
        status.fontSizeMin = 10;
        status.fontSizeMax = 13;
    }

    // The status row is re-derived from the authoritative systems every frame, so every end path - Ctrl
    // release, combat, a dropped or destroyed drag, a hand swap, a scene unload - clears it or restores the
    // hand's own held-item name with no stale text or icon left behind. The writes below are guarded so the
    // TMP object is only re-laid-out when its value actually changes.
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

    // Which way this hand's row has to grow so it never reaches its sibling's row: away from the other slot.
    float Outward(HandSystem.HandSlot hand)
    {
        var own = hand == HandSystem.HandSlot.Left ? leftSlot : rightSlot;
        var sibling = hand == HandSystem.HandSlot.Left ? rightSlot : leftSlot;
        float fallback = hand == HandSystem.HandSlot.Right ? 1f : -1f;
        if (own == null || sibling == null) return fallback;
        float delta = own.rectTransform.localPosition.x - sibling.rectTransform.localPosition.x;
        return Mathf.Abs(delta) < 1f ? fallback : Mathf.Sign(delta);
    }

    /// <summary>True while that hand's status row is on screen - a held item's name or a drag (used by tests).</summary>
    public bool IsStatusShown(HandSystem.HandSlot hand)
    {
        var label = hand == HandSystem.HandSlot.Left ? leftLabel : rightLabel;
        return label != null && label.enabled;
    }

    /// <summary>True while the status row of that hand is the drag state ("Dragging ...", used by the drag observer).</summary>
    public bool IsOccupiedShown(HandSystem.HandSlot hand)
    {
        var label = hand == HandSystem.HandSlot.Left ? leftLabel : rightLabel;
        return label != null && label.enabled && IsDragLabel(hand);
    }

    /// <summary>
    /// True while that hand's status row is the two-handed wield line ("Wielding ...", the same text in both
    /// bars). Exposed so the executable self-test can assert the rule through the real HUD, not a re-derivation.
    /// </summary>
    public bool IsWieldShown(HandSystem.HandSlot hand)
    {
        var label = hand == HandSystem.HandSlot.Left ? leftLabel : rightLabel;
        return label != null && label.enabled &&
               Normalised(hand).StartsWith(WieldPrefix, System.StringComparison.Ordinal);
    }

    string Normalised(HandSystem.HandSlot hand)
    {
        var label = hand == HandSystem.HandSlot.Left ? leftLabel : rightLabel;
        return label == null || label.text == null ? "" : label.text.Replace('\u00A0', ' ');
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

    bool IsDragLabel(HandSystem.HandSlot hand)
    {
        // The visible text uses non-breaking spaces (so a long name cannot wrap), so compare through the
        // normalised form - otherwise this predicate would never see its own "Dragging " prefix.
        var text = Normalised(hand);
        return text.Length > 0 && text.StartsWith(DragPrefix, System.StringComparison.Ordinal);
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
        target.Configure(handSystem, hand);
    }
    void OnDisable()
    {
        if (handSystem == null) return;
        handSystem.HandChanged -= DisplayHand;
        handSystem.HeldItemChanged -= DisplayItem;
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
        var held = handSystem.HeldItem(hand);
        if (held != null) text = ItemDragSystem.ItemDisplayName(held);
    }

    void ApplyStatus(HandSystem.HandSlot hand)
    {
        var label = hand == HandSystem.HandSlot.Left ? leftLabel : rightLabel;
        var icon = hand == HandSystem.HandSlot.Left ? leftOccupiedIcon : rightOccupiedIcon;
        var backdrop = hand == HandSystem.HandSlot.Left ? leftBackdrop : rightBackdrop;
        if (label == null || icon == null) return;
        Resolve(hand, out string text, out Sprite sprite);
        bool show = !string.IsNullOrEmpty(text);
        // Long authored names ("Proto-kinetic accelerator") still have to fit the 110 px row: a non-breaking
        // space keeps them on one line and auto-sizing shrinks them instead of overflowing into the HUD.
        string fitted = show ? text.Replace(' ', '\u00A0') : null;
        var shown = hand == HandSystem.HandSlot.Left ? leftShownText : rightShownText;
        if (shown != fitted)
        {
            label.text = fitted;
            if (hand == HandSystem.HandSlot.Left) leftShownText = fitted; else rightShownText = fitted;
        }
        label.enabled = show;
        if (backdrop != null) backdrop.enabled = show;
        bool iconShown = show && sprite != null;
        if (iconShown)
        {
            icon.sprite = sprite;
            icon.enabled = true;
        }
        else icon.enabled = false;
        // With the drag icon living in the slot itself, the slot shows the dragged object while the drag lasts
        // and the held item's own icon again the moment it ends (only matters for a loose drag started from a
        // hand that is also holding something; a crate booking needs an empty hand).
        if (icon.transform.parent != null && (icon.transform.parent == (leftSlot != null ? leftSlot.transform : null) ||
                                              icon.transform.parent == (rightSlot != null ? rightSlot.transform : null)))
        {
            var itemIcon = hand == HandSystem.HandSlot.Left ? leftItemIcon : rightItemIcon;
            if (itemIcon != null) itemIcon.enabled = itemIcon.sprite != null && !iconShown;
        }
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

    // A status label beside the hand's own slot, growing outward so the two hands' rows can never meet. Created
    // at runtime like the item icons, so no scene edit was needed for the HUD to gain the status row.
    TextMeshProUGUI MakeStatusLabel(Transform parent, string name, float outward)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        var rect = (RectTransform)go.transform; rect.SetParent(parent, false);
        rect.anchorMin = new Vector2(0.5f, 1f); rect.anchorMax = new Vector2(0.5f, 1f);
        rect.pivot = new Vector2(0.5f, 0f);
        rect.anchoredPosition = new Vector2(outward * (StatusRowInnerGap + StatusIconSize + StatusIconGap +
                                                       StatusLabelWidth * .5f), 4f);
        rect.sizeDelta = new Vector2(StatusLabelWidth, StatusLabelHeight);
        var text = go.GetComponent<TextMeshProUGUI>();
        if (occupiedLabelFont != null) text.font = occupiedLabelFont;
        text.enableAutoSizing = true;
        text.fontSizeMin = 6f;
        text.fontSizeMax = 10f;
        text.text = string.Empty;
        text.alignment = outward > 0f ? TextAlignmentOptions.Left : TextAlignmentOptions.Right;
        text.color = new Color(0.89f, 0.56f, 0.01f);   // the project's accent orange
        text.raycastTarget = false;
        text.enabled = false;
        return text;
    }

    // The icon half of the drag state: the dragged object's own authored sprite, parked on the slot-facing end
    // of the row so it reads as belonging to that hand. Runtime-created like the label, and a SEPARATE image
    // from the held-item icon - the slot itself keeps rendering an equipped item normally.
    Image MakeDragIcon(Transform parent, string name, float outward)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        var rect = (RectTransform)go.transform; rect.SetParent(parent, false);
        rect.anchorMin = new Vector2(0.5f, 1f); rect.anchorMax = new Vector2(0.5f, 1f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(StatusIconSize, StatusIconSize);
        rect.anchoredPosition = new Vector2(outward * (StatusRowInnerGap + StatusIconSize * .5f),
                                            StatusLabelHeight * .5f + 4f);
        var image = go.GetComponent<Image>();
        image.raycastTarget = false; image.preserveAspect = true; image.enabled = false;
        return image;
    }

    // Flat backdrop in the storage-panel frame colour, so the row stays readable over the authored HUD text
    // that occupies the same strip (the pixel check showed the key-prompt line crossing the row's glyphs).
    Image MakeBackdrop(Transform parent, string name, float outward)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        var rect = (RectTransform)go.transform; rect.SetParent(parent, false);
        rect.anchorMin = new Vector2(0.5f, 1f); rect.anchorMax = new Vector2(0.5f, 1f);
        rect.pivot = new Vector2(0.5f, 0f);
        rect.sizeDelta = new Vector2(StatusRowWidth, StatusLabelHeight);
        rect.anchoredPosition = new Vector2(outward * (StatusRowInnerGap + StatusRowWidth * .5f), 4f);
        var image = go.GetComponent<Image>();
        image.color = StatusBackdropColor; image.raycastTarget = false; image.enabled = false;
        return image;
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

    // The bar sits beside the slot under the same HUD parent; look there first so a second loaded HUD can never
    // be picked up, then anywhere by name.
    static RectTransform FindStatusBar(Transform slot, string name)
    {
        var parent = slot != null ? slot.parent : null;
        var local = parent != null ? parent.Find(name) : null;
        if (local == null) { var go = GameObject.Find(name); local = go != null ? go.transform : null; }
        return local as RectTransform;
    }

    // The status text drawn ON the authored bar: a child of the bar (so it renders over the bar's art), stretched
    // over the bar's inner body inside its 9-slice rim. The right bar is authored mirrored (scale x -1), so the
    // label cancels that mirror to keep its glyphs readable. Long names stay on one line, shrink to the minimum
    // size and then end in an ellipsis rather than spilling past the bar or onto the hand slot.
    TextMeshProUGUI MakeBarLabel(RectTransform bar, string name)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        var rect = (RectTransform)go.transform; rect.SetParent(bar, false);
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.pivot = new Vector2(.5f, .5f);
        rect.offsetMin = new Vector2(BarInsetLeft, BarInsetBottom);
        rect.offsetMax = new Vector2(-BarInsetRight, -BarInsetTop);
        rect.localScale = new Vector3(bar.lossyScale.x < 0f ? -1f : 1f, 1f, 1f);
        rect.SetAsLastSibling();
        var text = go.GetComponent<TextMeshProUGUI>();
        if (occupiedLabelFont != null) text.font = occupiedLabelFont;
        text.enableAutoSizing = true;
        text.fontSizeMin = 7f;
        text.fontSizeMax = 11f;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.text = string.Empty;
        text.alignment = TextAlignmentOptions.Center;
        text.color = BarLabelColor;
        text.raycastTarget = false;
        text.enabled = false;
        return text;
    }

    // With the text on the bar, the drag icon belongs to the hand's own slot: same inset as the held-item icon.
    static Image MakeSlotDragIcon(Transform slot, string name)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        var rect = (RectTransform)go.transform; rect.SetParent(slot, false);
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(2, 2); rect.offsetMax = new Vector2(-2, -2);
        var image = go.GetComponent<Image>();
        image.raycastTarget = false; image.preserveAspect = true; image.enabled = false;
        return image;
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
        ApplyStatus(hand);
    }
    public void DisplayHand(HandSystem.HandSlot slot)
    {
        if (leftHighlight != null) leftHighlight.enabled = slot == HandSystem.HandSlot.Left;
        if (rightHighlight != null) rightHighlight.enabled = slot == HandSystem.HandSlot.Right;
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

public class HandSlotClickTarget : MonoBehaviour, IPointerClickHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    HandSystem handSystem;
    HandSystem.HandSlot hand;
    public void Configure(HandSystem system, HandSystem.HandSlot slot) { handSystem = system; hand = slot; }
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
