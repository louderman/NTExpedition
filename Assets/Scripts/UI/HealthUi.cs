using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class HealthUi : MonoBehaviour
{
    [SerializeField] Health health;
    [SerializeField] Slider slider;
    // Optional: the Slider's Fill image. Left unassigned it is found under the slider
    // (Slider/Fill Area/Fill), so no extra scene wiring is required.
    [SerializeField] Image fill;

    static readonly Color Healthy = new Color32(92, 169, 75, 255);
    static readonly Color Hurt = new Color(0.96f, 0.66f, 0.16f, 1f);     // project accent orange
    static readonly Color Critical = new Color(0.86f, 0.26f, 0.22f, 1f);

    RectTransform healthHudRect;
    Vector2 authoredHealthHudPos;
    float pendingShiftRight;
    TMP_Text valueLabel;
    Image meter;

    public RectTransform SliderRect => healthHudRect != null
        ? healthHudRect
        : (slider != null ? slider.GetComponent<RectTransform>() : null);

    public void ShiftRight(float pixels)
    {
        pendingShiftRight = pixels;
        ApplyShiftRight();
    }

    void ApplyShiftRight()
    {
        if (healthHudRect == null) return;
        healthHudRect.anchoredPosition = authoredHealthHudPos + new Vector2(pendingShiftRight, 0f);
    }

    void Start()
    {
        if (health == null || slider == null) return;
        var panel = GameplayUiStyle.Block(slider.transform.parent, "Health HUD", GameplayUiStyle.Panel);
        GameplayUiStyle.Frame(panel, GameplayUiStyle.Panel, GameplayUiStyle.Edge);
        GameplayUiStyle.Place(panel.rectTransform, Vector2.zero, new Vector2(12, 14), new Vector2(185, 40));
        healthHudRect = panel.rectTransform;
        authoredHealthHudPos = healthHudRect.anchoredPosition;
        ApplyShiftRight();
        var title = GameplayUiStyle.Label(panel.transform, "Health label", "+  HEALTH", 13, TextAlignmentOptions.MidlineLeft);
        GameplayUiStyle.Place(title.rectTransform, new Vector2(0, 1), new Vector2(9, -2), new Vector2(88, 22));
        valueLabel = GameplayUiStyle.Label(panel.transform, "Health value", "", 13, TextAlignmentOptions.MidlineRight);
        GameplayUiStyle.Place(valueLabel.rectTransform, Vector2.one, new Vector2(-9, -2), new Vector2(78, 22));
        var track = GameplayUiStyle.Block(panel.transform, "Health track", GameplayUiStyle.Track);
        GameplayUiStyle.Place(track.rectTransform, Vector2.zero, new Vector2(9, 8), new Vector2(167, 8));
        meter = GameplayUiStyle.Block(track.transform, "Health fill", Healthy);
        GameplayUiStyle.Place(meter.rectTransform, Vector2.zero, Vector2.zero, track.rectTransform.sizeDelta);
        foreach (var image in slider.GetComponentsInChildren<Image>(true)) image.enabled = false;
        slider.interactable = false;
        DisplayHealth(health.CurrentHP, health.MaxHP);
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
        float fraction = maxHP > 0 ? Mathf.Clamp01(currentHP / maxHP) : 0f;
        if (fill != null) fill.color = ColourFor(fraction);
        if (meter == null) return;
        meter.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 167 * fraction);
        meter.color = ColourFor(fraction);
        valueLabel.text = $"{Mathf.CeilToInt(currentHP)} / {maxHP}";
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
