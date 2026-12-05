using UnityEngine;
using UnityEngine.UI;

// Renders the player's Health into the HUD meter (the UGUI Slider on the MarioLabUI
// canvas). This is the game's only player-health readout: every scene that has a player
// wires its Slider here, and no other script or HUD prefab shows HP.
//
// The meter is also the widget that used to read as a stray green bar: the authored Fill
// was a fixed neon-green (0.239, 1, 0) capsule over an invisible track, so it never
// changed and never looked like a meter. The tinting below is what makes it read as one --
// full green when healthy, amber when hurt, red when critical -- and it is driven from the
// same HealthChanged event, so there is still exactly one source of truth for HP.
public class HealthUi : MonoBehaviour
{
    [SerializeField] Health health;
    [SerializeField] Slider slider;
    // Optional: the Slider's Fill image. Left unassigned it is found under the slider
    // (Slider/Fill Area/Fill), so no extra scene wiring is required.
    [SerializeField] Image fill;

    // Track colour = InventorySandbox.Frame, the flat panel colour the HUD's IMGUI
    // storage panel and the hand-status row backdrops already use.
    static readonly Color Healthy = new Color(0.35f, 0.72f, 0.30f, 1f);
    static readonly Color Hurt = new Color(0.96f, 0.66f, 0.16f, 1f);     // project accent orange
    static readonly Color Critical = new Color(0.86f, 0.26f, 0.22f, 1f);

    RectTransform shiftedSlider;
    Vector2 authoredSliderPosition;

    public RectTransform SliderRect => slider != null ? slider.GetComponent<RectTransform>() : null;

    public void ShiftRight(float pixels)
    {
        if (slider == null) return;
        var rect = slider.GetComponent<RectTransform>();
        if (rect == null) return;
        if (rect != shiftedSlider)
        {
            shiftedSlider = rect;
            authoredSliderPosition = rect.anchoredPosition;
        }
        rect.anchoredPosition = authoredSliderPosition + new Vector2(pixels, 0f);
    }

    void Start()
    {
        if (health != null && slider != null) DisplayHealth(health.CurrentHP, health.MaxHP);
    }

    void OnEnable()
    {
        if (health == null || slider == null) return;
        health.HealthChanged += DisplayHealth;
        DisplayHealth(health.CurrentHP, health.MaxHP);
    }

    void OnDisable()
    {
        if (health == null) return;
        health.HealthChanged -= DisplayHealth;
    }

    private void DisplayHealth(float currentHP, int maxHP)
    {
        slider.maxValue = maxHP;
        slider.value = currentHP;
        if (fill == null) fill = FindFill(slider);
        if (fill != null) fill.color = ColourFor(maxHP > 0 ? currentHP / maxHP : 0f);
    }

    // Three bands, not a gradient: the HUD is flat, and hard bands stay legible at the
    // meter's small size and at every resolution the scaling fix covers.
    static Color ColourFor(float fraction)
    {
        if (fraction > 0.5f) return Healthy;
        if (fraction > 0.25f) return Hurt;
        return Critical;
    }

    static Image FindFill(Slider s)
    {
        if (s == null || s.fillRect == null) return null;
        return s.fillRect.GetComponent<Image>();
    }
}
