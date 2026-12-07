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

    private enum Phase { Chase, Windup, Lunge, Recovery }
    private Phase phase;
    private float phaseEndsAt;
    private float flashEndsAt;
    private bool hitPlayer;
    private Vector2 lungeDirection;
    private MobMovement movement;
    private Health health;
    private Rigidbody2D body;
    private SpriteRenderer mobRenderer;
    private Color restingColor;

    void Awake()
    {
        movement = GetComponent<MobMovement>();
        if (movement.Settings is LungerEnemySettings settings)
        {
            lungeRange = settings.attackRange;
            windupDuration = settings.chargeWindupTime;
            lungeSpeed = Mathf.Max(0.1f, settings.chargeSpeed);
            lungeDuration = settings.chargeDistance / lungeSpeed;
            recoveryDuration = settings.attackCooldown;
            damage = settings.attackDamage;
        }
        health = GetComponent<Health>();
        body = GetComponent<Rigidbody2D>();
        mobRenderer = GetComponentInChildren<SpriteRenderer>();
        restingColor = mobRenderer.color;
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
        mobRenderer.color = restingColor;
    }

    internal bool BlocksProjectile(Vector2 travelDirection)
    {
        // The armor covers a 90-degree arc in the direction shown by the sprite.
        if (!isActiveAndEnabled || !movement.CanAct ||
            Vector2.Dot(movement.FacingDirection, -travelDirection) < 0.707f)
            return false;

        mobRenderer.color = new Color(1f, 0.75f, 0.4f, restingColor.a);
        flashEndsAt = Time.time + 0.12f;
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
            }
            return;
        }

        if (Time.time < phaseEndsAt) return;
        switch (phase)
        {
            case Phase.Windup:
                movement.SetWindup(false);
                movement.AttackVelocity = lungeDirection * lungeSpeed;
                EnterPhase(Phase.Lunge, lungeDuration);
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

    void OnCollisionEnter2D(Collision2D collision) => TryStrike(collision);
    void OnCollisionStay2D(Collision2D collision) => TryStrike(collision);

    void TryStrike(Collision2D collision)
    {
        if (phase != Phase.Lunge || hitPlayer || !movement.CanAct ||
            collision.collider.GetComponentInParent<ExpeditionerStateController>() == null)
            return;

        hitPlayer = true;
        onPlayerDamaged?.Raise(damage);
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
    }

    void StopAttacking() => enabled = false;
}
