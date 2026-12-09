using UnityEngine;

[RequireComponent(typeof(MobMovement), typeof(Health), typeof(Rigidbody2D))]
public class MobShellback : MonoBehaviour
{
    [SerializeField, Min(0.1f)] private float lungeRange = 1.65f;
    [SerializeField, Min(0.05f)] private float windupDuration = 0.55f;
    [SerializeField, Min(0.05f)] private float lungeDuration = 0.26f;
    [SerializeField, Min(0.1f)] private float lungeSpeed = 6f;
    [SerializeField, Min(0.05f)] private float recoveryDuration = 0.7f;
    [SerializeField, Min(1)] private int damage = 15;
    [SerializeField] private IntGameEvent onPlayerDamaged;
    [Header("Audio & Telegraph")]
    [SerializeField] private AudioClip chargeWarningClip;
    [SerializeField] private AudioClip chargeLaunchClip;
    [SerializeField] private AudioClip impactClip;
    [SerializeField] private AudioClip armorBlockClip;

    private enum Phase { Chase, Windup, Lunge, Recovery }
    private Phase phase;
    private float phaseEndsAt;
    private float flashEndsAt;
    private float lungeDistance = 4.6f;
    private bool hitPlayer;
    private Vector2 lungeDirection;
    private MobMovement movement;
    private Health health;
    private Rigidbody2D body;
    private SpriteRenderer mobRenderer;
    private Color restingColor;
    private Vector3 restingScale = Vector3.one;
    private GameObject chargeIndicator;
    private SpriteRenderer indicatorLineRenderer;
    private SpriteRenderer indicatorTipRenderer;
    private static Sprite unitSquareSprite;

    public bool IsWindingUp => phase == Phase.Windup;
    public bool IsLunging => phase == Phase.Lunge;
    public bool ChargeIndicatorVisible => chargeIndicator != null && chargeIndicator.activeInHierarchy;
    public int WarningSoundsPlayed { get; private set; }
    public int LaunchSoundsPlayed { get; private set; }
    public int ImpactSoundsPlayed { get; private set; }
    public int ArmorBlockSoundsPlayed { get; private set; }

    void Awake()
    {
        movement = GetComponent<MobMovement>();
        if (movement.Settings is LungerEnemySettings settings)
        {
            lungeRange = settings.attackRange;
            windupDuration = settings.chargeWindupTime;
            lungeSpeed = Mathf.Max(0.1f, settings.chargeSpeed);
            lungeDistance = Mathf.Max(0.2f, settings.chargeDistance);
            lungeDuration = lungeDistance / lungeSpeed;
            recoveryDuration = settings.attackCooldown;
            damage = settings.attackDamage;
        }
        else
        {
            lungeDistance = Mathf.Max(0.2f, lungeSpeed * lungeDuration);
        }
        health = GetComponent<Health>();
        body = GetComponent<Rigidbody2D>();
        mobRenderer = GetComponentInChildren<SpriteRenderer>();
        restingColor = mobRenderer.color;
        restingScale = mobRenderer.transform.localScale;
    }

    void OnEnable()
    {
        movement.Interrupted += CancelAttack;
        health.Died += StopAttacking;
    }

    void OnDisable()
    {
        movement.Interrupted -= CancelAttack;
        health.Died -= StopAttacking;
        CancelAttack();
        if (mobRenderer != null)
        {
            mobRenderer.color = restingColor;
            mobRenderer.transform.localScale = restingScale;
        }
    }

    internal bool BlocksProjectile(Vector2 travelDirection)
    {
        // The armor covers a 90-degree arc in the direction shown by the sprite.
        if (!isActiveAndEnabled || !movement.CanAct ||
            Vector2.Dot(movement.FacingDirection, -travelDirection) < 0.707f)
            return false;

        mobRenderer.color = new Color(1f, 0.75f, 0.4f, restingColor.a);
        flashEndsAt = Time.time + 0.12f;
        if (armorBlockClip != null)
        {
            FiringSoundEffect.Play(armorBlockClip, body.position);
            ArmorBlockSoundsPlayed++;
        }
        return true;
    }

    void Update()
    {
        if (Time.timeScale == 0f) return;
        if (flashEndsAt > 0f && Time.time >= flashEndsAt)
        {
            flashEndsAt = 0f;
            mobRenderer.color = restingColor;
        }

        if (!movement.CanAct || !movement.IsAggroed || movement.Target == null)
        {
            CancelAttack();
            return;
        }

        if (phase == Phase.Chase)
        {
            Vector2 target = movement.Target.position;
            Vector2 delta = target - body.position;
            if (delta.sqrMagnitude <= lungeRange * lungeRange &&
                KineticProjectile.HasClearShot(body.position, target, body))
            {
                lungeDirection = delta.sqrMagnitude > 0.001f ? delta.normalized : movement.FacingDirection;
                movement.Face(lungeDirection);
                movement.SetWindup(true);
                movement.AttackVelocity = Vector2.zero;
                hitPlayer = false;
                EnterPhase(Phase.Windup, windupDuration);
                ShowChargeIndicator(lungeDirection);
                if (chargeWarningClip != null)
                {
                    FiringSoundEffect.Play(chargeWarningClip, body.position);
                    WarningSoundsPlayed++;
                }
            }
            return;
        }

        if (phase == Phase.Windup)
            UpdateWindupTelegraph();

        if (Time.time < phaseEndsAt) return;
        switch (phase)
        {
            case Phase.Windup:
                HideChargeIndicator();
                RestoreVisuals();
                movement.SetWindup(false);
                movement.AttackVelocity = lungeDirection * lungeSpeed;
                EnterPhase(Phase.Lunge, lungeDuration);
                if (chargeLaunchClip != null)
                {
                    FiringSoundEffect.Play(chargeLaunchClip, body.position);
                    LaunchSoundsPlayed++;
                }
                break;
            case Phase.Lunge:
                movement.AttackVelocity = Vector2.zero;
                EnterPhase(Phase.Recovery, recoveryDuration);
                break;
            case Phase.Recovery:
                CancelAttack();
                break;
        }
    }

    void UpdateWindupTelegraph()
    {
        float remaining = Mathf.Max(0f, phaseEndsAt - Time.time);
        float progress = 1f - Mathf.Clamp01(remaining / Mathf.Max(0.01f, windupDuration));
        float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 24f);
        if (mobRenderer != null)
        {
            mobRenderer.color = Color.Lerp(restingColor, new Color(1f, 0.3f, 0.15f, restingColor.a),
                Mathf.Lerp(0.45f, 1f, progress * 0.7f + pulse * 0.3f));
            float sx = restingScale.x * Mathf.Lerp(1f, 1.14f, progress);
            float sy = restingScale.y * Mathf.Lerp(1f, 0.86f, progress);
            mobRenderer.transform.localScale = new Vector3(sx, sy, restingScale.z);
        }
        if (indicatorLineRenderer != null)
        {
            float alpha = Mathf.Lerp(0.28f, 0.62f, pulse);
            indicatorLineRenderer.color = new Color(1f, 0.25f, 0.12f, alpha);
        }
        if (indicatorTipRenderer != null)
        {
            float alpha = Mathf.Lerp(0.45f, 0.85f, pulse);
            indicatorTipRenderer.color = new Color(1f, 0.5f, 0.15f, alpha);
        }
    }

    void ShowChargeIndicator(Vector2 direction)
    {
        if (chargeIndicator == null)
        {
            chargeIndicator = new GameObject("ShellbackChargeIndicator");
            chargeIndicator.transform.SetParent(transform, false);

            var lineObj = new GameObject("Lane");
            lineObj.transform.SetParent(chargeIndicator.transform, false);
            indicatorLineRenderer = lineObj.AddComponent<SpriteRenderer>();
            indicatorLineRenderer.sprite = GetUnitSquareSprite();
            indicatorLineRenderer.sortingOrder = 1;

            var tipObj = new GameObject("Tip");
            tipObj.transform.SetParent(chargeIndicator.transform, false);
            indicatorTipRenderer = tipObj.AddComponent<SpriteRenderer>();
            indicatorTipRenderer.sprite = GetUnitSquareSprite();
            indicatorTipRenderer.sortingOrder = 2;
        }

        float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        chargeIndicator.transform.localPosition = Vector3.zero;
        chargeIndicator.transform.localRotation = Quaternion.Euler(0f, 0f, angle);

        float length = Mathf.Clamp(lungeDistance, 0.6f, 6f);
        indicatorLineRenderer.transform.localPosition = new Vector3(length * 0.5f, 0f, 0f);
        indicatorLineRenderer.transform.localRotation = Quaternion.identity;
        indicatorLineRenderer.transform.localScale = new Vector3(length, 0.26f, 1f);

        indicatorTipRenderer.transform.localPosition = new Vector3(length, 0f, 0f);
        indicatorTipRenderer.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);
        indicatorTipRenderer.transform.localScale = new Vector3(0.32f, 0.32f, 1f);

        chargeIndicator.SetActive(true);
        UpdateWindupTelegraph();
    }

    void HideChargeIndicator()
    {
        if (chargeIndicator != null) chargeIndicator.SetActive(false);
    }

    void RestoreVisuals()
    {
        if (mobRenderer == null) return;
        if (flashEndsAt <= 0f) mobRenderer.color = restingColor;
        mobRenderer.transform.localScale = restingScale;
    }

    static Sprite GetUnitSquareSprite()
    {
        if (unitSquareSprite != null) return unitSquareSprite;
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        var white = new Color32(255, 255, 255, 255);
        tex.SetPixels32(new[] { white, white, white, white });
        tex.Apply();
        unitSquareSprite = Sprite.Create(tex, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f), 2f);
        return unitSquareSprite;
    }

    void OnCollisionEnter2D(Collision2D collision) => TryStrike(collision);
    void OnCollisionStay2D(Collision2D collision) => TryStrike(collision);

    void TryStrike(Collision2D collision)
    {
        if (phase != Phase.Lunge || hitPlayer || !movement.CanAct ||
            collision.collider.GetComponentInParent<ExpeditionerStateController>() == null)
            return;

        hitPlayer = true;
        onPlayerDamaged?.Raise(damage);
        if (impactClip != null)
        {
            FiringSoundEffect.Play(impactClip, body.position);
            ImpactSoundsPlayed++;
        }
    }

    void EnterPhase(Phase nextPhase, float duration)
    {
        phase = nextPhase;
        phaseEndsAt = Time.time + duration;
    }

    void CancelAttack()
    {
        phase = Phase.Chase;
        movement.AttackVelocity = null;
        movement.SetWindup(false);
        HideChargeIndicator();
        RestoreVisuals();
    }

    void StopAttacking()
    {
        CancelAttack();
        enabled = false;
    }
}
