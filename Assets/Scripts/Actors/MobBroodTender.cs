using UnityEngine;

[RequireComponent(typeof(MobMovement), typeof(Health), typeof(Rigidbody2D))]
public class MobBroodTender : MonoBehaviour
{
    [SerializeField, Min(0.1f)] private float healRange = 4f;
    [SerializeField, Min(0.1f)] private float followRange = 7f;
    [SerializeField, Min(0.05f)] private float windupDuration = 0.8f;
    [SerializeField, Min(0.05f)] private float healCooldown = 3f;
    [SerializeField, Min(1)] private int healAmount = 20;
    [SerializeField, Min(0.1f)] private float orbSpeed = 5f;
    [SerializeField] private Sprite orbSprite;

    private const float SearchInterval = 0.3f;
    private const float FollowDistance = 1.3f;
    private MobMovement movement;
    private Health health;
    private Rigidbody2D body;
    private MobMovement ally;
    private Health healTarget;
    private float nextSearchAt;
    private float healAt;
    private float nextHealAt;

    void Awake()
    {
        movement = GetComponent<MobMovement>();
        if (movement.Settings is HealerEnemySettings settings)
        {
            healAmount = settings.healingAmount;
            healRange = settings.healingRange;
            healCooldown = settings.healingCooldown;
        }
        health = GetComponent<Health>();
        body = GetComponent<Rigidbody2D>();
    }

    void OnEnable()
    {
        health.Damaged += InterruptHeal;
        health.Died += StopHealing;
        movement.Interrupted += InterruptHeal;
    }

    void OnDisable()
    {
        health.Damaged -= InterruptHeal;
        health.Died -= StopHealing;
        movement.Interrupted -= InterruptHeal;
        InterruptHeal();
        movement.HoldPosition = false;
        movement.SupportDestination = null;
    }

    void Update()
    {
        if (Time.timeScale == 0f) return;
        if (!movement.CanAct || !movement.IsAggroed || movement.Target == null)
        {
            InterruptHeal();
            movement.HoldPosition = true;
            movement.SupportDestination = null;
            return;
        }

        if (healTarget != null && CanHeal(healTarget))
        {
            Vector2 direction = AimPoint(healTarget) - body.position;
            movement.Face(direction);
            if (Time.time >= healAt)
            {
                InterruptHeal();
                KineticProjectile.LaunchHealingOrb(body.position, direction, body,
                    healAmount, orbSpeed, healRange, orbSprite);
            }
            return;
        }
        InterruptHeal();

        if (Time.time >= nextSearchAt)
        {
            FindAlly(out Health wounded);
            nextSearchAt = Time.time + SearchInterval;
            if (wounded != null)
            {
                healTarget = wounded;
                healAt = Time.time + windupDuration;
                movement.AttackVelocity = Vector2.zero;
                movement.Face(AimPoint(wounded) - body.position);
                movement.SetWindup(true);
                return;
            }
        }

        FollowAlly();
    }

    void FindAlly(out Health wounded)
    {
        ally = null;
        wounded = null;
        float nearestAlly = followRange * followRange;
        float nearestWounded = healRange * healRange;
        foreach (var mob in FindObjectsByType<MobMovement>(FindObjectsSortMode.None))
        {
            if (mob == movement || !mob.isActiveAndEnabled || mob.gameObject.scene != gameObject.scene ||
                mob.GetComponent<MobBroodTender>() != null)
                continue;

            float distance = ((Vector2)mob.transform.position - body.position).sqrMagnitude;
            if (distance <= nearestAlly)
            {
                nearestAlly = distance;
                ally = mob;
            }
            if (Time.time >= nextHealAt && distance <= nearestWounded &&
                mob.TryGetComponent(out Health candidate) && CanHeal(candidate))
            {
                nearestWounded = distance;
                wounded = candidate;
            }
        }
    }

    bool CanHeal(Health target)
    {
        Vector2 position = AimPoint(target);
        return target.CurrentHP > 0f && target.CurrentHP < target.MaxHP &&
            (position - body.position).sqrMagnitude <= healRange * healRange &&
            KineticProjectile.HasClearPathToAlly(body.position, position, body);
    }

    static Vector2 AimPoint(Health target) => target.TryGetComponent(out Collider2D collider)
        ? (Vector2)collider.bounds.center : (Vector2)target.transform.position;

    void FollowAlly()
    {
        if (ally == null || !ally.isActiveAndEnabled)
        {
            movement.SupportDestination = null;
            movement.HoldPosition = true;
            return;
        }

        Vector2 position = ally.transform.position;
        Vector2 awayFromPlayer = position - (Vector2)movement.Target.position;
        Vector2 destination = position + awayFromPlayer.normalized * FollowDistance;
        movement.SupportDestination = destination;
        movement.HoldPosition = (destination - body.position).sqrMagnitude < 0.16f;
    }

    void InterruptHeal()
    {
        if (healTarget != null) nextHealAt = Time.time + healCooldown;
        healTarget = null;
        movement.AttackVelocity = null;
        movement.SetWindup(false);
    }

    void StopHealing() => enabled = false;
}
