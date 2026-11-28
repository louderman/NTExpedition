using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Kanban t_e3f9cbfe (two-handed wield). One place for the player-visible feedback of a refused two-handed
// action, so every refusal path (an unwielded trigger pull on the shotgun, the wield key pressed with an
// occupied offhand, a two-handed melee item that cannot get its grip) says the same thing the same way.
//
// Model (Frontier -> Unity adaptation):
//   * Frontier's GunRequiresWield cancels the shot and popups "THIS ITEM must be wielded!"
//     (Content.Shared/Wieldable/SharedWieldableSystem.cs:84-99, LocId wieldable-component-requires,
//     popup cooldown 1 s from GunRequiresWieldComponent.PopupCooldown).
//   * The Unity port has no server-side popup system, so the message is drawn as a small text line next to
//     the hand status bars - the surface that already exists for hand state, not a new HUD framework. It is
//     created at runtime exactly like the hand labels, so no scene edit is needed.
//   * The clip is Frontier's own UI click (Resources/Audio/UserInterface/click.ogg, CC0-1.0). "No audio fire
//     cue" is a hard requirement for a refused trigger pull, so the refusal cannot reuse the gunshot clip;
//     a neutral click keeps the failure audible without ever sounding like a shot.
public static class WieldFeedback
{
    public const string RefusalSoundName = "Wield refusal click";
    public const float PopupSeconds = 1f;      // Frontier GunRequiresWieldComponent.PopupCooldown default
    public const float PopupCooldownSeconds = 1f;

    const string LabelName = "Wield status";
    const string SoundResource = "WieldFeedback/wield-refusal";
    const float LabelHeight = 18f;
    const float LabelWidth = 232f;
    const float LabelGap = 6f;

    static TextMeshProUGUI label;
    static float hiddenAt;
    static float nextSoundTime;
    static AudioClip refusalClip;
    static bool clipResolved;

    /// <summary>Raised for the last refusal, so an executable self-test can assert the reason without OCR.</summary>
    public static string LastMessage { get; private set; }
    public static int RefusalCount { get; private set; }

    /// <summary>"The shotgun must be wielded." - the same sentence Frontier builds from its LocId.</summary>
    public static string WieldedMessage(string displayName)
    {
        return (string.IsNullOrEmpty(displayName) ? "This item" : displayName) + " must be wielded";
    }

    /// <summary>A refused trigger pull or wield attempt on <paramref name="item"/>.</summary>
    public static void ShowWieldRefusal(ItemComponent item)
    {
        Show(WieldedMessage(DisplayName(item)));
    }

    /// <summary>The offhand is occupied, so the grip cannot be taken at all.</summary>
    public static void ShowOffhandBusy(ItemComponent item)
    {
        Show("Offhand is occupied: " + DisplayName(item) + " needs both hands");
    }

    public static void Show(string message)
    {
        LastMessage = message;
        RefusalCount++;
        ShowLabel(message);
        PlayRefusalSound();
    }

    public static void Hide()
    {
        if (label != null && label.enabled) label.enabled = false;
        hiddenAt = 0f;
    }

    static string DisplayName(ItemComponent item)
    {
        if (item == null) return null;
        var definition = item.Definition;
        if (definition != null && !string.IsNullOrEmpty(definition.ShortName)) return definition.ShortName;
        return ItemDragSystem.ItemDisplayName(item);
    }

    static void ShowLabel(string message)
    {
        EnsureLabel();
        if (label == null) return;
        // Sentence case, no non-breaking spaces needed: the box is wide enough for the longest refusals and
        // wraps nothing, so a long item name cannot push the line into the hand slots.
        label.text = message;
        label.enabled = true;
        hiddenAt = Time.unscaledTime + PopupSeconds;
    }

    // The label is parented to whichever status bar exists, so it moves with the hand HUD and disappears with
    // it on a scene change (it is a child, not a DontDestroyOnLoad overlay).
    static void EnsureLabel()
    {
        if (label != null) return;
        var bar = FindStatusBar();
        if (bar == null) return;
        var go = new GameObject(LabelName, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        var rect = (RectTransform)go.transform;
        rect.SetParent(bar.parent, false);
        rect.anchorMin = new Vector2(.5f, 0f);
        rect.anchorMax = new Vector2(.5f, 0f);
        rect.pivot = new Vector2(.5f, 0f);
        // Sits directly above the status bar's own line, centred between the two hands.
        rect.anchoredPosition = new Vector2(0f, bar.anchoredPosition.y + bar.sizeDelta.y + LabelGap);
        rect.sizeDelta = new Vector2(LabelWidth, LabelHeight);
        var text = go.GetComponent<TextMeshProUGUI>();
        text.enableAutoSizing = true;
        text.fontSizeMin = 7f;
        text.fontSizeMax = 11f;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.alignment = TextAlignmentOptions.Center;
        text.color = new Color(.96f, .66f, .16f);   // the same accent orange as the bar labels
        text.raycastTarget = false;
        text.enabled = false;
        label = text;
    }

    static RectTransform FindStatusBar()
    {
        var handUi = Object.FindFirstObjectByType<HandUI>();
        if (handUi == null) return null;
        if (handUi.LeftStatusBar != null) return handUi.LeftStatusBar;
        return handUi.RightStatusBar;
    }

    static void PlayRefusalSound()
    {
        if (Time.unscaledTime < nextSoundTime) return;
        nextSoundTime = Time.unscaledTime + .25f;
        if (!clipResolved)
        {
            clipResolved = true;
            refusalClip = Resources.Load<AudioClip>(SoundResource);
        }
        if (refusalClip == null) return;
        var source = new GameObject(RefusalSoundName);
        var audio = source.AddComponent<AudioSource>();
        audio.clip = refusalClip;
        audio.spatialBlend = 0f;      // UI feedback, not a world sound
        audio.playOnAwake = false;
        audio.volume = .6f;
        audio.Play();
        Object.Destroy(source, refusalClip.length + .25f);
    }

    /// <summary>Called once per frame by the HUD so the line expires on its own, like a popup.</summary>
    public static void Tick()
    {
        if (label == null || !label.enabled) return;
        if (hiddenAt > 0f && Time.unscaledTime >= hiddenAt) label.enabled = false;
    }

    /// <summary>For tests/diagnostics: the visible text, or null when the line is not shown.</summary>
    public static string VisibleText => label != null && label.enabled ? label.text : null;

    /// <summary>Drops cached statics so a new scene starts clean (called from HandUI.OnEnable).</summary>
    public static void ResetSceneCache()
    {
        label = null;
        hiddenAt = 0f;
        LastMessage = null;
    }
}
