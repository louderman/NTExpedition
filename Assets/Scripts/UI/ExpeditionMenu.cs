using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// Shared, Inspector-authored presentation. ExpeditionFlow owns the run and pause state.
public class ExpeditionMenu : MonoBehaviour
{
    [Serializable]
    public class Page
    {
        public CanvasGroup group;
        public Selectable firstSelection;
        public void Show(bool visible) => group.gameObject.SetActive(visible);
        public void EnableInput(bool enabled)
        {
            group.interactable = enabled;
            group.blocksRaycasts = enabled;
        }
    }

    [Header("Screens")]
    [SerializeField] private Page mainMenu;
    [SerializeField] private Page briefing;
    [SerializeField] private Page gameplay;
    [SerializeField] private Page pause;
    [SerializeField] private Page gameOver;
    [Header("Modals")]
    [SerializeField] private Page instructions;
    [SerializeField] private Page credits;
    [SerializeField] private Page records;
    [SerializeField] private Page confirmation;
    [SerializeField] private Page loading;
    [Header("Live content")]
    [SerializeField] private TMP_Text statusText;
    [SerializeField] private TMP_Text resultText;
    [SerializeField] private TMP_Text confirmationTitle;
    [SerializeField] private TMP_Text confirmationText;
    [SerializeField] private TMP_Text confirmationAction;
    [SerializeField] private ScrollRect instructionsScroll;
    [SerializeField] private ScrollRect creditsScroll;
    [SerializeField] private RectTransform loadingIndicator;

    private readonly Stack<(Page page, GameObject selection)> modals = new();
    private static readonly List<RaycastResult> pointerHits = new();
    private ExpeditionFlow flow;
    private Page current;
    private Action confirmedAction;
    private bool isLoading;
    private static ExpeditionMenu activeMenu;
    public static bool IsModalOpen => activeMenu != null &&
        (activeMenu.modals.Count > 0 || activeMenu.current != activeMenu.gameplay || activeMenu.isLoading);

    private Image oxygenFill;
    private TMP_Text oxygenTime;
    private TMP_Text oxygenState;
    private TMP_Text modeLabel;
    private TMP_Text supplyFoodLabel;
    private TMP_Text supplyWaterLabel;

    void OnEnable() => activeMenu = this;
    void OnDisable() { if (activeMenu == this) activeMenu = null; }

    public void Initialize(ExpeditionFlow owner)
    {
        flow = owner;
        if (owner.screen == ExpeditionFlow.Screen.World)
        {
            CreateOxygenHud();
            StyleGameplayToolbar();
            CreateDemoOptions();
        }
        foreach (var page in new[] { mainMenu, briefing, gameplay, pause, gameOver,
                     instructions, credits, records, confirmation, loading })
            page.Show(false);
        current = flow.screen == ExpeditionFlow.Screen.Menu ? mainMenu :
            flow.screen == ExpeditionFlow.Screen.Loading ? briefing : gameplay;
        current.Show(true);
        current.EnableInput(true);
        Select(current == gameplay ? null : current.firstSelection);
    }

    void CreateDemoOptions()
    {
        var panel = GameplayUiStyle.Block(pause.group.transform, "Demo options", GameplayUiStyle.Panel);
        GameplayUiStyle.Frame(panel, GameplayUiStyle.Panel, GameplayUiStyle.Edge);
        GameplayUiStyle.Place(panel.rectTransform, new Vector2(0f, .5f), new Vector2(28f, 0f), new Vector2(355f, 178f));
        var title = GameplayUiStyle.Label(panel.transform, "Demo options title", "DEMO OPTIONS  (this session only)", 18f, TextAlignmentOptions.Left);
        GameplayUiStyle.Place((RectTransform)title.transform, new Vector2(0, 1), new Vector2(16, -18), new Vector2(325, 24));

        AddDemoToggle(panel.transform, "Invulnerable player", new Vector2(16, -54), DemoOptions.Invincible, DemoOptions.SetInvincible, 310f);
        AddDemoToggle(panel.transform, "High enemy spawns (next room)", new Vector2(16, -86), DemoOptions.HighEnemySpawns, DemoOptions.SetHighEnemySpawns, 310f);
        AddDemoToggle(panel.transform, "High loot spawns (next room)", new Vector2(16, -118), DemoOptions.HighLootSpawns, DemoOptions.SetHighLootSpawns, 310f);
        AddDemoToggle(panel.transform, "Full bright", new Vector2(16, -150), DemoOptions.FullBright, DemoOptions.SetFullBright, 310f);
    }

    static void AddDemoToggle(Transform parent, string label, Vector2 position, bool initial, UnityEngine.Events.UnityAction<bool> changed, float labelWidth)
    {
        var root = new GameObject(label + " Toggle", typeof(RectTransform), typeof(Toggle)).GetComponent<Toggle>();
        root.transform.SetParent(parent, false);
        GameplayUiStyle.Place((RectTransform)root.transform, new Vector2(0, 1), position, new Vector2(24, 24));
        var background = GameplayUiStyle.Block(root.transform, "Checkbox", GameplayUiStyle.Track);
        background.raycastTarget = true;
        GameplayUiStyle.Place(background.rectTransform, Vector2.zero, Vector2.zero, new Vector2(22, 22));
        var check = GameplayUiStyle.Block(background.transform, "Checked", GameplayUiStyle.Cyan);
        GameplayUiStyle.Place(check.rectTransform, Vector2.one * .5f, Vector2.zero, new Vector2(13, 13));
        root.targetGraphic = background;
        root.graphic = check;
        root.transition = Selectable.Transition.None;
        root.isOn = initial;
        root.onValueChanged.AddListener(changed);
        var text = GameplayUiStyle.Label(parent, label + " Label", label, 17f, TextAlignmentOptions.Left);
        GameplayUiStyle.Place((RectTransform)text.transform, new Vector2(0, 1), position + new Vector2(30, 0), new Vector2(labelWidth - 30f, 26));
    }

    void Update()
    {
        RefreshSupplyHud();
        if (isLoading)
            loadingIndicator.anchoredPosition = new Vector2(
                Mathf.PingPong(Time.unscaledTime * 180f, 360f) - 180f, 0f);

        var keyboard = Keyboard.current;
        if (keyboard == null || isLoading) return;
        var scroll = modals.Count > 0 ? ScrollFor(modals.Peek().page) : null;
        if (scroll != null)
        {
            // Dialog text cannot be cut off: Page Up/Down and the arrows page a scrollable modal.
            float step = 0f;
            if (keyboard.pageDownKey.wasPressedThisFrame || keyboard.downArrowKey.wasPressedThisFrame) step = -0.4f;
            if (keyboard.pageUpKey.wasPressedThisFrame || keyboard.upArrowKey.wasPressedThisFrame) step = 0.4f;
            if (step != 0f)
                scroll.verticalNormalizedPosition = Mathf.Clamp01(scroll.verticalNormalizedPosition + step);
        }
        // uGUI handles arrows and submit. Tab also cycles within the active screen/modal.
        if (keyboard.tabKey.wasPressedThisFrame)
            CycleSelection(keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed);
        var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        var active = modals.Count > 0 ? modals.Peek().page : current;
        if ((selected == null && active != gameplay) ||
            (selected != null && !selected.transform.IsChildOf(active.group.transform)))
            Select(active.firstSelection);
    }

    void CycleSelection(bool backwards)
    {
        var page = modals.Count > 0 ? modals.Peek().page : current;
        var choices = page.group.GetComponentsInChildren<Selectable>();
        var available = Array.FindAll(choices, item => item.IsActive() && item.IsInteractable());
        if (available.Length == 0) return;
        var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        int index = Array.FindIndex(available, item => item.gameObject == selected);
        index = index < 0 ? (backwards ? available.Length - 1 : 0) :
            (index + (backwards ? available.Length - 1 : 1)) % available.Length;
        Select(available[index]);
    }

    // Only the Instructions and Credits dialogs scroll; every other page has no ScrollRect.
    ScrollRect ScrollFor(Page page) =>
        page == instructions ? instructionsScroll : page == credits ? creditsScroll : null;

    static void Select(Selectable target)
    {
        if (EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(target != null ? target.gameObject : null);
    }

    void Open(Page page)
    {
        if (isLoading || (modals.Count > 0 && modals.Peek().page == page)) return;
        var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        (modals.Count > 0 ? modals.Peek().page : current).EnableInput(false);
        modals.Push((page, selected));
        page.Show(true);
        page.EnableInput(true);
        flow.SetModalOpen(true);
        Select(page.firstSelection);
    }

    public void CloseModal()
    {
        if (isLoading || modals.Count == 0) return;
        var closed = modals.Pop();
        if (closed.page == confirmation) confirmedAction = null;
        closed.page.Show(false);
        var active = modals.Count > 0 ? modals.Peek().page : current;
        active.EnableInput(true);
        flow.SetModalOpen(modals.Count > 0);
        if (closed.selection != null && closed.selection.activeInHierarchy && EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(closed.selection);
        else Select(active.firstSelection);
    }

    public bool HandleEscape()
    {
        if (isLoading) return true;
        if (modals.Count == 0) return false;
        CloseModal();
        return true;
    }

    public void ShowInstructions()
    {
        Open(instructions);
        Canvas.ForceUpdateCanvases();
        instructionsScroll.verticalNormalizedPosition = 1f;
    }

    public void ShowCredits()
    {
        Open(credits);
        Canvas.ForceUpdateCanvases();
        if (creditsScroll != null) creditsScroll.verticalNormalizedPosition = 1f;
    }
    public void ShowRecords() => Open(records);
    public void Play() => flow.Play();
    public void Continue() => flow.ContinueToWorld();
    public void BackToMenu() => flow.ReturnToMenu();
    public void TogglePause() => flow.TogglePause();
    void StyleGameplayToolbar()
    {
        var toolbar = gameplay.group.transform;
        float right = 20;
        var controls = toolbar.GetComponentsInChildren<Button>(true);
        for (int i = controls.Length - 1; i >= 0; i--)
        {
            var button = controls[i];
            float width = button.name == "Instructions" ? 126 : 82;
            GameplayUiStyle.Place((RectTransform)button.transform, Vector2.one,
                new Vector2(-right, -18), new Vector2(width, GameplayUiStyle.ToolbarHeight));
            GameplayUiStyle.Frame(button.image, GameplayUiStyle.Panel, GameplayUiStyle.Edge);
            var colors = button.colors;
            // Tint multiplies the panel colour, so use white at rest to match the score.
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color32(202, 237, 234, 255);
            colors.pressedColor = new Color32(160, 193, 193, 255);
            colors.disabledColor = new Color32(145, 154, 154, 255);
            colors.selectedColor = colors.highlightedColor;
            button.colors = colors;
            var label = button.GetComponentInChildren<TMP_Text>(true);
            label.font = TMP_Settings.defaultFontAsset;
            label.fontSize = GameplayUiStyle.ToolbarFontSize;
            label.enableAutoSizing = false;
            label.color = GameplayUiStyle.Text;
            right += width + 8;
        }
        foreach (var readout in FindObjectsByType<IntVariableText>(FindObjectsInactive.Include))
            if (readout.gameObject.scene == gameObject.scene &&
                readout.AttachScoreToToolbar(toolbar, new Vector2(-right, -18))) break;
        var supplyPanel = GameplayUiStyle.Block(toolbar, "Supply Requirements", GameplayUiStyle.Panel);
        GameplayUiStyle.Frame(supplyPanel, GameplayUiStyle.Panel, GameplayUiStyle.Edge);
        GameplayUiStyle.Place(supplyPanel.rectTransform, Vector2.one, new Vector2(-right + 42, -65), new Vector2(150, 58));
        supplyFoodLabel = GameplayUiStyle.Label(supplyPanel.transform, "Food Requirement", "Food: 0/3", GameplayUiStyle.ToolbarFontSize, TextAlignmentOptions.Left);
        supplyWaterLabel = GameplayUiStyle.Label(supplyPanel.transform, "Water Requirement", "Water: 0/3", GameplayUiStyle.ToolbarFontSize, TextAlignmentOptions.Left);
        GameplayUiStyle.Place((RectTransform)supplyFoodLabel.transform, new Vector2(0, 1), new Vector2(10, -4), new Vector2(194, 24));
        GameplayUiStyle.Place((RectTransform)supplyWaterLabel.transform, new Vector2(0, 1), new Vector2(10, -28), new Vector2(194, 24));
        RefreshSupplyHud();
    }

    void RefreshSupplyHud()
    {
        if (supplyFoodLabel == null || supplyWaterLabel == null) return;
        var settings = GameplaySettings.Expedition;
        int foodNeed = settings == null ? 3 : settings.RequiredSupplies(settings.requiredFood, RoomRunState.RoomsVisited);
        int waterNeed = settings == null ? 3 : settings.RequiredSupplies(settings.requiredWater, RoomRunState.RoomsVisited);
        if (RoomRunState.RoomsVisited == 0)
        {
            supplyFoodLabel.text = "Food: —";
            supplyWaterLabel.text = "Water: —";
            supplyFoodLabel.color = GameplayUiStyle.Text;
            supplyWaterLabel.color = GameplayUiStyle.Text;
            return;
        }
        var food = SupplyBin.Find(SupplyBin.Kind.Food); var water = SupplyBin.Find(SupplyBin.Kind.Water);
        int f = food == null ? 0 : food.Count, w = water == null ? 0 : water.Count;
        supplyFoodLabel.text = $"Food: {f}/{foodNeed}";
        supplyWaterLabel.text = $"Water: {w}/{waterNeed}";
        supplyFoodLabel.color = f >= foodNeed ? GameplayUiStyle.Cyan : GameplayUiStyle.Text;
        supplyWaterLabel.color = w >= waterNeed ? GameplayUiStyle.Cyan : GameplayUiStyle.Text;
    }

    void CreateOxygenHud()
    {
        var parent = statusText.transform.parent;
        var panel = GameplayUiStyle.Block(parent, "Oxygen HUD", GameplayUiStyle.Panel);
        GameplayUiStyle.Frame(panel, GameplayUiStyle.Panel, GameplayUiStyle.Edge);
        GameplayUiStyle.Place(panel.rectTransform, new Vector2(0, 1), new Vector2(20, -18), new Vector2(300, 38));
        var title = GameplayUiStyle.Label(panel.transform, "Oxygen label", "O2", 19, font: statusText.font);
        GameplayUiStyle.Place(title.rectTransform, new Vector2(0, .5f), new Vector2(12, 0), new Vector2(28, 26));
        var track = GameplayUiStyle.Block(panel.transform, "Oxygen track", GameplayUiStyle.Track);
        GameplayUiStyle.Place(track.rectTransform, new Vector2(0, .5f), new Vector2(52, 0), new Vector2(107, 10));
        oxygenFill = GameplayUiStyle.Block(track.transform, "Oxygen fill", GameplayUiStyle.Cyan);
        GameplayUiStyle.Place(oxygenFill.rectTransform, new Vector2(0, .5f), Vector2.zero, track.rectTransform.sizeDelta);
        oxygenTime = GameplayUiStyle.Label(panel.transform, "Oxygen time", "", 19, font: statusText.font);
        GameplayUiStyle.Place(oxygenTime.rectTransform, new Vector2(0, .5f), new Vector2(167, 0), new Vector2(52, 26));
        oxygenState = GameplayUiStyle.Label(panel.transform, "Oxygen state", "", 13, font: statusText.font);
        GameplayUiStyle.Place(oxygenState.rectTransform, new Vector2(1, .5f), new Vector2(-9, 0), new Vector2(66, 26));
        // Keep the mode beside oxygen so both readouts fit above the storage panels.
        var mode = GameplayUiStyle.Block(parent, "Mode HUD", GameplayUiStyle.Panel);
        GameplayUiStyle.Frame(mode, GameplayUiStyle.Panel, GameplayUiStyle.Edge);
        GameplayUiStyle.Place(mode.rectTransform, new Vector2(0, 1), new Vector2(328, -18), new Vector2(115, 38));
        modeLabel = GameplayUiStyle.Label(mode.transform, "Expedition mode", "", 17, font: statusText.font);
        GameplayUiStyle.Place(modeLabel.rectTransform, Vector2.one * .5f, Vector2.zero, mode.rectTransform.sizeDelta);
        GameplayUiStyle.Place(statusText.rectTransform, new Vector2(0, 1), new Vector2(20, -63), new Vector2(300, 28));
        statusText.fontSize = 17;
    }

    public void SetMode(bool combat)
    {
        if (modeLabel == null) return;
        modeLabel.text = combat ? "COMBAT" : "ADVENTURE";
        modeLabel.color = combat ? new Color32(255, 157, 71, 255) : new Color32(113, 183, 255, 255);
    }

    public void SetStatus(string text) => statusText.text = text;

    public void SetOxygen(float remaining, float duration, bool paused, bool disabled)
    {
        if (oxygenFill == null) return;
        var fraction = duration > 0 ? Mathf.Clamp01(remaining / duration) : 0f;
        var low = !disabled && fraction <= .2f;
        int seconds = Mathf.CeilToInt(remaining);
        oxygenTime.text = disabled ? "--:--" : $"{seconds / 60:00}:{seconds % 60:00}";
        oxygenState.text = disabled ? "OFF" : paused ? "PAUSED" : low ? "LOW O2" : "";
        oxygenState.color = low ? GameplayUiStyle.Danger : GameplayUiStyle.Text;
        oxygenFill.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, disabled ? 0 : 107 * fraction);
        oxygenFill.color = low ? GameplayUiStyle.Danger : GameplayUiStyle.Cyan;
    }

    public void ShowPause(bool paused)
    {
        gameplay.Show(!paused);
        pause.Show(paused);
        current = paused ? pause : gameplay;
        current.EnableInput(true);
        Select(paused ? pause.firstSelection : null);
    }

    public void ShowGameOver(int score, int best, string deathCause)
    {
        ClearModals();
        current.Show(false);
        gameplay.Show(false);
        pause.Show(false);
        current = gameOver;
        resultText.text = $"Score  {score}\nBest score  {best}\nCause  {deathCause}";
        gameOver.Show(true);
        gameOver.EnableInput(true);
        Select(gameOver.firstSelection);
    }

    public void ShowLoading()
    {
        isLoading = true;
        ClearModals();
        current.EnableInput(false);
        loading.Show(true);
        loading.EnableInput(true);
        Select(null);
        // Present at least one layout pass before the asynchronous operation begins.
        Canvas.ForceUpdateCanvases();
    }

    void ClearModals()
    {
        while (modals.Count > 0) modals.Pop().page.Show(false);
        flow.SetModalOpen(false);
        confirmedAction = null;
    }

    void Confirm(string title, string message, string actionLabel, Action action)
    {
        if (isLoading) return;
        confirmationTitle.text = title;
        confirmationText.text = message;
        confirmationAction.text = actionLabel;
        confirmedAction = action;
        Open(confirmation); // Cancel is the prefab's initial selection.
    }

    public void ConfirmAction()
    {
        var action = confirmedAction;
        confirmedAction = null;
        CloseModal();
        action?.Invoke();
    }

    public void RequestQuit()
    {
        if (flow.screen == ExpeditionFlow.Screen.World)
        {
            Confirm("END EXPEDITION?", "Your current expedition will be lost.",
                "Main menu", flow.ReturnToMenu);
            return;
        }
        Confirm("QUIT GAME?", "Close Wreckbound?", "Quit", flow.Quit);
    }

    public void RequestRestart()
    {
        if (flow.IsGameOver) { flow.RestartRun(); return; }
        Confirm("RESTART EXPEDITION?", "Your current expedition will be lost.", "Restart", flow.RestartRun);
    }

    public void RequestMainMenu()
    {
        if (flow.IsGameOver) { flow.ReturnToMenu(); return; }
        Confirm("LEAVE EXPEDITION?", "Your current expedition will be lost.", "Main menu", flow.ReturnToMenu);
    }

    public void RequestResetBest() => Confirm("RESET BEST SCORE?",
        "This erases your saved best score. It cannot be undone.", "Reset", flow.ResetBestScore);

    // Raycast now: Input System callbacks can run before uGUI updates its pointer cache.
    public static bool PointerOverInterface()
    {
        if (Mouse.current == null) return false;
        var position = Mouse.current.position.ReadValue();
        if (InventorySandbox.PointerOverStorage(position)) return true;
        if (EventSystem.current == null) return false;
        var pointer = new PointerEventData(EventSystem.current) { position = position };
        pointerHits.Clear();
        EventSystem.current.RaycastAll(pointer, pointerHits);
        return pointerHits.Exists(hit => hit.module is GraphicRaycaster);
    }
}
