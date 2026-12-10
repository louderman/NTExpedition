using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

// Scene flow for one screen. This is a scene object, not a singleton and not DontDestroyOnLoad:
// every persistent value now lives in a ScriptableObject variable, so a fresh flow object in the
// next scene picks the values up instead of carrying an object across scenes.
public class ExpeditionFlow : MonoBehaviour
{
    public enum Screen { Menu, Loading, World }
    public Screen screen;
    public ExpeditionConfig config;
    public AudioSource musicSource;
    public AudioSource effectsSource;
    [SerializeField] private ExpeditionMenu menu;
    [SerializeField] private bool practiceMode;
    public PlayerMovement player;

    [Header("Lab 5 ScriptableObject runtime data")]
    [SerializeField] private IntVariable runScore;
    [SerializeField] private IntVariable bestScore;
    [SerializeField] private SimpleGameEvent onGameRestart;

    public bool IsPaused { get; private set; }
    public bool IsGameOver { get; private set; }

    private string worldNotice;
    private float worldNoticeEndsAt;
    private bool navigating;

    public void ShowWorldNotice(string notice)
    {
        worldNotice = notice;
        worldNoticeEndsAt = Time.unscaledTime + 4f;
    }
    private bool modalOpen;
    private PlayerInput playerInput;
    private BuffStateController buffs;

    private string SaveKey => config != null ? config.highscoreKey : "NTExpedition.BestScore.v1";

    void Start()
    {
        if (screen == Screen.World && GameplaySettings.Debug?.fullBright == true)
        {
            foreach (var light in FindObjectsByType<UnityEngine.Rendering.Universal.Light2D>(FindObjectsSortMode.None))
                if (light.gameObject.scene == gameObject.scene &&
                    light.lightType == UnityEngine.Rendering.Universal.Light2D.LightType.Global)
                    light.intensity = 1f;
        }
        Time.timeScale = 1f;
        if (player != null)
        {
            playerInput = player.GetComponent<PlayerInput>();
            buffs = player.GetComponent<BuffStateController>();
        }
        if (musicSource != null && config != null && config.music != null) musicSource.Play();
        if (!practiceMode && bestScore != null) bestScore.SetValue(PlayerPrefs.GetInt(SaveKey, 0));
        if (runScore != null) runScore.ValueChanged += OnRunScoreChanged;
        if (menu != null) menu.Initialize(this);
        if (screen == Screen.World && !practiceMode) EnsureAwayTimerStarted();
    }

    void OnDestroy()
    {
        if (runScore != null) runScore.ValueChanged -= OnRunScoreChanged;
    }

    void Update()
    {
        if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            if (menu != null && menu.HandleEscape()) return;
            if (!IsGameOver) TogglePause();
        }
        if (screen != Screen.World || IsGameOver) return;

        if (!practiceMode) EnsureAwayTimerStarted();
        bool aboardShip = player != null && HomeShipStaging.Instance != null &&
            HomeShipStaging.Instance.ContainsPoint(player.transform.position);
        bool timerDisabled = practiceMode || GameplaySettings.Debug?.disableExpeditionTimer == true;
        bool timerPaused = timerDisabled || aboardShip || IsPaused || modalOpen || navigating;
        RoomRunState.TickAwayTimer(Time.deltaTime, timerPaused);
        if (!timerDisabled && RoomRunState.AwayTimerStarted && RoomRunState.AwayTimeRemaining <= 0f)
        {
            EndRun("Life support ran out");
            return;
        }

        if (menu != null && player != null)
        {
            menu.SetMode(player.combatMode);
            menu.SetOxygen(RoomRunState.AwayTimeRemaining, OxygenDuration, timerPaused, timerDisabled);
            string status = string.Empty;
            if (Time.unscaledTime < worldNoticeEndsAt) status = worldNotice;
            else if (player.IsSwitchingMode) status = $"Switching mode: {player.ModeSwitchRemaining:0.0}s";
            else if (buffs != null && buffs.IsInvincible) status = $"Shield: {buffs.RemainingSeconds:0.0}s";
            else if (buffs != null && buffs.IsOvercharged) status = $"Suit overcharge: {buffs.RemainingSeconds:0.0}s";
            menu.SetStatus(status);
        }
    }

    float OxygenDuration => GameplaySettings.Game?.roundDurationSeconds ??
        (config != null ? config.awayFromShipTimeSeconds : 300f);

    void EnsureAwayTimerStarted() => RoomRunState.StartAwayTimer(OxygenDuration);

    // Real disk persistence for the best score only; the current run score is ScriptableObject data.
    void OnRunScoreChanged(int value)
    {
        if (practiceMode || bestScore == null || value <= bestScore.Value) return;
        bestScore.SetValue(value); // raises the OnBestScoreChanged channel through the variable
        PlayerPrefs.SetInt(SaveKey, value);
        PlayerPrefs.Save();
    }

    public void Play()
    {
        if (navigating) return;
        RoomRunState.Reset();
        if (runScore != null) runScore.ResetToDefault();
        Navigate(config.loadingScene);
    }

    public void ContinueToWorld() { Navigate(config.firstWorld); }
    public void ReturnToMenu()
    {
        if (navigating) return;
        RoomRunState.Reset();
        if (runScore != null) runScore.ResetToDefault();
        IsPaused = false;
        IsGameOver = false;
        modalOpen = false;
        Time.timeScale = 1f;
        PlayerLoadoutCarry.AbandonExpedition();
        HomeShipStaging.EndExpedition();
        Navigate(config.menuScene);
    }

    public void ResetBestScore()
    {
        if (practiceMode) return;
        if (bestScore != null) bestScore.SetValue(0);
        PlayerPrefs.DeleteKey(SaveKey); // never deletes unrelated preferences
        PlayerPrefs.Save();
        EventSystem.current?.SetSelectedGameObject(null);
    }

    public void Quit() { Application.Quit(); }

    public void RestartRun()
    {
        if (navigating) return;
        RoomRunState.Reset();
        // Every listener of OnGameRestart resets its own component (actor FSM, buff FSM, camera,
        // run score, audio), so restarting the game returns the whole level to its authored start
        // state without any manager object holding the values.
        if (onGameRestart != null) onGameRestart.Raise();
#if UNITY_EDITOR
        if (practiceMode)
        {
            navigating = true;
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(gameObject.scene.path,
                new LoadSceneParameters(LoadSceneMode.Single));
            return;
        }
#endif
        Navigate(config.firstWorld);
    }

    // Response for the OnGameRestart SimpleGameEventListener on this object: the run score is
    // ScriptableObject runtime data, so it is reset by the same shared channel that resets the
    // actor, the buffs and the camera (a scene reload alone would leave it carrying the old run).
    public void ResetRunScore()
    {
        if (runScore != null) runScore.ResetToDefault();
    }

    // Response for the OnPlayerDied SimpleGameEventListener.
    public void HandlePlayerDied() { EndRun("Killed by a mob"); }

    public void TogglePause()
    {
        if (screen != Screen.World || IsGameOver || navigating || modalOpen) return;
        IsPaused = !IsPaused;
        ApplyInputState();
        if (menu != null) menu.ShowPause(IsPaused);
    }

    public void SetModalOpen(bool open)
    {
        modalOpen = open;
        ApplyInputState();
    }

    void ApplyInputState()
    {
        bool blocked = IsPaused || IsGameOver || modalOpen || navigating;
        Time.timeScale = screen == Screen.World && blocked ? 0f : 1f;
        if (musicSource != null && !IsGameOver)
        {
            if (screen == Screen.World && blocked) musicSource.Pause();
            else musicSource.UnPause();
        }
        SetPlayerInput(!blocked);
    }

    public void EndRun(string deathCause = "Killed by a mob")
    {
        if (IsGameOver) return;
        SupplyBin.ClearAllContents();
        IsGameOver = true;
        IsPaused = false;
        if (musicSource != null) musicSource.Stop();
        PlayEffect(config != null ? config.gameOverSound : null);
        int score = runScore != null ? runScore.Value : 0;
        int best = !practiceMode && bestScore != null ? bestScore.Value : 0;
        if (menu != null) menu.ShowGameOver(score, best, deathCause);
        SetPlayerInput(false);
        Time.timeScale = 0f;
    }

    void SetPlayerInput(bool enabled)
    {
        if (player != null) player.moveVelocity = Vector2.zero;
        if (playerInput != null) { if (enabled) playerInput.ActivateInput(); else playerInput.DeactivateInput(); }
        if (player != null)
            player.GetComponent<WeaponController>()?.Attack(WeaponController.AttackType.PrimaryAttack, WeaponController.AttackPower.CancelCharge);
    }

    public void PlayEffect(AudioClip clip)
    {
        if (effectsSource != null && clip != null) effectsSource.PlayOneShot(clip);
    }

    public void Navigate(string scene)
    {
        if (navigating) return;
        if (!Application.CanStreamedLevelBeLoaded(scene)) { Debug.LogError("Missing build scene: " + scene); return; }
        navigating = true;
        ApplyInputState();
        if (menu != null) menu.ShowLoading();
        StartCoroutine(Load(scene));
    }

    IEnumerator Load(string scene)
    {
        // Yield to show the button response before the asynchronous scene load starts.
        yield return null;
        yield return SceneManager.LoadSceneAsync(scene, LoadSceneMode.Single);
    }
}
