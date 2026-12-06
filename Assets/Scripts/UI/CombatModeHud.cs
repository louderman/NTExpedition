using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Compact combat-mode control attached to the persistent gameplay HUD.</summary>
public sealed class CombatModeHud : MonoBehaviour
{
    const string HarmSprite = "ThirdParty/SS14CombatMode/harm";
    const string HarmOffSprite = "ThirdParty/SS14CombatMode/harmOff";
    // Aligned to GameplayUiStyle's 40px-tall Health HUD at bottom-left on MarioLabUI (854x480):
    // Button spans x=12..52, y=14..54; Health HUD shifts +48px to x=60..245 (8px gap).
    static readonly Vector2 ButtonPosition = new(12f, 14f);
    static readonly Vector2 ButtonSize = new(40f, 40f);
    static readonly Vector2 IconSize = new(22f, 22f);
    const float IconCenterY = 4.5f;
    const float HealthShiftRight = 48f;
    const float LabelFontSize = 8f;

    Image icon;
    TMP_Text stateLabel;
    Button button;
    PlayerMovement movement;
    ActionManager actions;
    GameObject root;
    bool? lastShownHarm;

    public RectTransform FrameRect => root != null ? root.GetComponent<RectTransform>() : null;
    public RectTransform IconRect => icon != null ? icon.rectTransform : null;
    public RectTransform LabelRect => stateLabel != null ? stateLabel.rectTransform : null;
    public Button ToggleButton => button;

    void OnEnable()
    {
        movement = FindFirstObjectByType<PlayerMovement>();
        BindMovement(movement);
        actions = movement != null ? movement.GetComponent<ActionManager>() : null;
        Build();
        lastShownHarm = null;
        Refresh();
    }

    void OnDisable()
    {
        BindMovement(null);
        if (button != null) button.onClick.RemoveListener(ClickToggle);
        if (root != null) Destroy(root);
        root = null;
        icon = null;
        stateLabel = null;
        button = null;
        lastShownHarm = null;
    }

    void Update()
    {
        if (movement == null || !movement.isActiveAndEnabled)
        {
            var replacement = FindFirstObjectByType<PlayerMovement>();
            if (replacement != movement)
            {
                BindMovement(replacement);
                movement = replacement;
                actions = movement != null ? movement.GetComponent<ActionManager>() : null;
                lastShownHarm = null;
                Refresh();
            }
        }
        if (root != null)
        {
            bool gameplayVisible = Time.timeScale > 0f && movement != null && movement.isActiveAndEnabled &&
                                   !ExpeditionMenu.IsModalOpen;
            if (root.activeSelf != gameplayVisible) root.SetActive(gameplayVisible);
            if (gameplayVisible && movement != null && lastShownHarm != movement.combatMode)
            {
                Refresh();
            }
        }
    }

    void BindMovement(PlayerMovement target)
    {
        if (movement != null) movement.CombatModeChanged -= OnCombatModeChanged;
        movement = target;
        if (movement != null) movement.CombatModeChanged += OnCombatModeChanged;
    }

    void OnCombatModeChanged(bool _) => Refresh();

    void Build()
    {
        var health = FindFirstObjectByType<HealthUi>();
        var canvas = health != null && health.SliderRect != null
            ? health.SliderRect.GetComponentInParent<Canvas>()
            : GetComponentInParent<Canvas>();
        if (canvas == null) return;

        root = new GameObject("Combat mode control", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        var rect = (RectTransform)root.transform;
        rect.SetParent(canvas.transform, false);
        rect.anchorMin = rect.anchorMax = Vector2.zero;
        rect.pivot = Vector2.zero;
        rect.anchoredPosition = ButtonPosition;
        rect.sizeDelta = ButtonSize;
        if (health != null) health.ShiftRight(HealthShiftRight);

        var background = root.GetComponent<Image>();
        GameplayUiStyle.Frame(background, GameplayUiStyle.Panel, GameplayUiStyle.Edge);
        background.raycastTarget = true;
        button = root.GetComponent<Button>();
        button.targetGraphic = background;
        button.onClick.AddListener(ClickToggle);
        button.transition = Selectable.Transition.ColorTint;

        var iconObject = new GameObject("Combat mode icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        iconObject.transform.SetParent(root.transform, false);
        var iconRect = (RectTransform)iconObject.transform;
        iconRect.anchorMin = iconRect.anchorMax = new Vector2(0.5f, 0.5f);
        iconRect.pivot = new Vector2(0.5f, 0.5f);
        iconRect.anchoredPosition = new Vector2(0f, IconCenterY);
        iconRect.sizeDelta = IconSize;
        icon = iconObject.GetComponent<Image>();
        icon.raycastTarget = false;
        icon.preserveAspect = true;
        icon.sprite = Resources.Load<Sprite>(HarmOffSprite);

        var textObject = new GameObject("Combat mode state", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        textObject.transform.SetParent(root.transform, false);
        var textRect = (RectTransform)textObject.transform;
        textRect.anchorMin = textRect.anchorMax = new Vector2(0.5f, 0f);
        textRect.pivot = new Vector2(0.5f, 0f);
        textRect.anchoredPosition = new Vector2(0f, 3.5f);
        textRect.sizeDelta = new Vector2(ButtonSize.x - 8f, 10f);
        stateLabel = textObject.GetComponent<TextMeshProUGUI>();
        stateLabel.fontSize = LabelFontSize;
        stateLabel.alignment = TextAlignmentOptions.Center;
        stateLabel.color = GameplayUiStyle.Text;
        stateLabel.raycastTarget = false;
        stateLabel.text = "Safe";
    }

    void Refresh()
    {
        if (movement == null || icon == null || stateLabel == null || button == null) return;
        bool harm = movement.combatMode;
        lastShownHarm = harm;
        icon.sprite = Resources.Load<Sprite>(harm ? HarmSprite : HarmOffSprite);
        stateLabel.text = harm ? "Harm" : "Safe";
        stateLabel.color = harm ? GameplayUiStyle.Danger : GameplayUiStyle.Text;
        var bg = button.GetComponent<Image>();
        if (bg != null) GameplayUiStyle.Frame(bg, GameplayUiStyle.Panel, harm ? GameplayUiStyle.Danger : GameplayUiStyle.Edge);
        button.gameObject.name = harm ? "Combat mode: harm (key 1)" : "Combat mode: safe (key 1)";
    }

    void ClickToggle()
    {
        if (Time.timeScale == 0f || actions == null || ExpeditionMenu.IsModalOpen) return;
        actions.ToggleCombatMode();
        Refresh();
    }
}
