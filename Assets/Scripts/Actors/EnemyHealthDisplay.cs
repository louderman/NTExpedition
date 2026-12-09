using UnityEngine;

[RequireComponent(typeof(Health))]
public sealed class EnemyHealthDisplay : MonoBehaviour
{
    const float BarWidth = 0.92f;
    const float BarHeight = 0.13f;
    const float BorderThickness = 0.03f;
    const float TextOffsetAboveBar = 0.23f;

    static readonly Color FrameColor = new Color(0.05f, 0.05f, 0.06f, 0.95f);
    static readonly Color TrackColor = new Color(0.16f, 0.16f, 0.19f, 0.95f);
    static readonly Color Healthy = new Color(0.35f, 0.72f, 0.30f, 1f);
    static readonly Color Hurt = new Color(0.96f, 0.66f, 0.16f, 1f);
    static readonly Color Critical = new Color(0.86f, 0.26f, 0.22f, 1f);

    static Sprite unitSprite;
    static Material unlitSpriteMaterial;

    private Health health;
    private GameObject root;
    private GameObject barRoot;
    private SpriteRenderer fillRenderer;
    private Transform fillTransform;
    private TextMesh label;
    private float baseY = 0.58f;
    private bool lastShowText;
    private bool lastShowBar;
    private bool initializedVisibility;

    public GameObject BarRoot => barRoot;
    public TextMesh Label => label;

    internal bool OwnsTransform(Transform candidate) =>
        root != null && candidate != null && candidate.IsChildOf(root.transform);

    private void Awake()
    {
        health = GetComponent<Health>();
        var col = GetComponent<Collider2D>();
        if (col != null)
            baseY = Mathf.Max(0.58f, col.bounds.extents.y + 0.24f);

        EnsureRoot();
        SyncVisibility(force: true);
    }

    private void OnEnable()
    {
        if (root == null) EnsureRoot();
        if (root != null) root.SetActive(true);
        health.HealthChanged += Refresh;
        SyncVisibility(force: true);
        Refresh(health.CurrentHP, health.MaxHP);
    }

    private void OnDisable()
    {
        if (health != null) health.HealthChanged -= Refresh;
        if (root != null) root.SetActive(false);
    }

    private void LateUpdate()
    {
        SyncVisibility(force: false);
    }

    private void OnDestroy()
    {
        if (root != null) Destroy(root);
    }

    private void EnsureRoot()
    {
        var existing = transform.Find("Debug health");
        if (existing != null)
        {
            // Clean rebuild if cloned from a runtime enemy so all references stay bound cleanly.
            Destroy(existing.gameObject);
        }

        root = new GameObject("Debug health");
        root.transform.SetParent(transform, false);
        root.transform.localPosition = Vector3.zero;

        // World-space health bar (border -> track -> left-anchored fill)
        barRoot = new GameObject("HealthBar");
        barRoot.transform.SetParent(root.transform, false);
        barRoot.transform.localPosition = new Vector3(0f, baseY, 0f);

        CreateQuad(barRoot.transform, "Frame", Vector3.zero,
            new Vector3(BarWidth + BorderThickness * 2f, BarHeight + BorderThickness * 2f, 1f),
            FrameColor, 48);
        CreateQuad(barRoot.transform, "Track", Vector3.zero,
            new Vector3(BarWidth, BarHeight, 1f),
            TrackColor, 49);

        var fillGo = CreateQuad(barRoot.transform, "Fill", Vector3.zero,
            new Vector3(BarWidth, BarHeight, 1f),
            Healthy, 50);
        fillTransform = fillGo.transform;
        fillRenderer = fillGo.GetComponent<SpriteRenderer>();

        // Numeric HP text readout seated on top of the health bar
        var textGo = new GameObject("HealthText");
        textGo.transform.SetParent(root.transform, false);
        textGo.transform.localPosition = new Vector3(0f, baseY + TextOffsetAboveBar, 0f);
        label = textGo.AddComponent<TextMesh>();
        label.anchor = TextAnchor.MiddleCenter;
        label.alignment = TextAlignment.Center;
        label.fontSize = 32;
        label.characterSize = 0.068f;
        label.color = Color.white;
        textGo.GetComponent<MeshRenderer>().sortingOrder = 51;
    }

    private void SyncVisibility(bool force)
    {
        var debug = GameplaySettings.Debug;
        bool showText = debug != null && debug.showEnemyHealth;
        bool showBar = debug != null && debug.showEnemyHealthBar;

        if (!force && initializedVisibility && showText == lastShowText && showBar == lastShowBar)
            return;

        initializedVisibility = true;
        lastShowText = showText;
        lastShowBar = showBar;

        if (barRoot != null) barRoot.SetActive(showBar);
        if (label != null)
        {
            label.gameObject.SetActive(showText);
            label.transform.localPosition = new Vector3(0f,
                showBar ? baseY + TextOffsetAboveBar : baseY + 0.07f, 0f);
        }
    }

    private void Refresh(float current, int maximum)
    {
        SyncVisibility(force: false);
        float fraction = maximum > 0 ? Mathf.Clamp01(current / maximum) : 0f;

        if (label != null)
            label.text = $"{current:0}/{maximum}";

        if (fillTransform != null && fillRenderer != null)
        {
            float fillWidth = BarWidth * fraction;
            fillTransform.localScale = new Vector3(fillWidth, BarHeight, 1f);
            // Anchor fill to the left edge of the bar so it drains right-to-left cleanly.
            fillTransform.localPosition = new Vector3(-(BarWidth - fillWidth) * 0.5f, 0f, 0f);
            fillRenderer.color = ColourFor(fraction);
        }
    }

    private static GameObject CreateQuad(Transform parent, string name, Vector3 localPos,
        Vector3 localScale, Color color, int sortingOrder)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = localScale;
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = GetUnitSprite();
        sr.sharedMaterial = GetUnlitMaterial();
        sr.color = color;
        sr.sortingOrder = sortingOrder;
        return go;
    }

    private static Sprite GetUnitSprite()
    {
        if (unitSprite == null)
        {
            unitSprite = Sprite.Create(Texture2D.whiteTexture,
                new Rect(0f, 0f, Texture2D.whiteTexture.width, Texture2D.whiteTexture.height),
                new Vector2(0.5f, 0.5f), Texture2D.whiteTexture.width);
        }
        return unitSprite;
    }

    private static Material GetUnlitMaterial()
    {
        if (unlitSpriteMaterial == null)
        {
            var shader = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default")
                      ?? Shader.Find("UI/Default")
                      ?? Shader.Find("Sprites/Default");
            if (shader != null) unlitSpriteMaterial = new Material(shader);
        }
        return unlitSpriteMaterial;
    }

    private static Color ColourFor(float fraction)
    {
        if (fraction > 0.5f) return Healthy;
        if (fraction > 0.25f) return Hurt;
        return Critical;
    }
}
