using System.Collections.Generic;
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
    [Header("Weak Offensive Attack (when no nearby ally needs healing)")]
    [SerializeField] private IntGameEvent onPlayerDamaged;
    [SerializeField, Min(0)] private int weakAttackDamage = 6;
    [SerializeField, Min(0.1f)] private float weakAttackRange = 5.5f;
    [SerializeField, Min(0.1f)] private float weakAttackCooldown = 1.8f;
    [SerializeField, Min(0.05f)] private float weakAttackWindup = 0.25f;
    [SerializeField, Min(0.1f)] private float weakAttackProjectileSpeed = 7f;
    [Header("Audio")]
    [SerializeField] private AudioClip healClip;
    [SerializeField] private AudioClip attackClip;

    private const float SearchInterval = 0.3f;
    private const float PreferredSupportDistance = 2.4f;
    private const float MinComfortDistance = 1.7f;
    private const float MaxComfortDistance = 3.1f;
    private const float SoloMinDistance = 2.6f;
    private const float SoloMaxDistance = 4.2f;
    private static readonly float[] CandidateAngles = { 0f, 45f, -45f, 90f, -90f, 135f, -135f };
    private static readonly List<MobMovement> ScratchAllies = new();

    private MobMovement movement;
    private Health health;
    private Rigidbody2D body;
    private Collider2D bodyCollider;
    private SpriteRenderer mobRenderer;
    private Color restingColor = Color.white;
    private MobMovement ally;
    private Health healTarget;
    private bool anyAllyWounded;
    private bool isWindingWeakAttack;
    private float nextSearchAt;
    private float healAt;
    private float nextHealAt;
    private float weakAttackAt;
    private float nextWeakAttackAt;

    public int HealsCast { get; private set; }
    public int WeakAttacksFired { get; private set; }
    public int HealSoundsPlayed { get; private set; }
    public int AttackSoundsPlayed { get; private set; }

    void Awake()
    {
        movement = GetComponent<MobMovement>();
        if (movement.Settings is HealerEnemySettings settings)
        {
            healAmount = settings.healingAmount;
            healRange = settings.healingRange;
            healCooldown = settings.healingCooldown;
            if (settings.attackDamage > 0) weakAttackDamage = settings.attackDamage;
            if (settings.attackRange > 0f) weakAttackRange = settings.attackRange;
            if (settings.attackCooldown > 0f) weakAttackCooldown = settings.attackCooldown;
        }
        health = GetComponent<Health>();
        body = GetComponent<Rigidbody2D>();
        bodyCollider = GetComponent<Collider2D>();
        mobRenderer = GetComponentInChildren<SpriteRenderer>();
        if (mobRenderer != null) restingColor = mobRenderer.color;
    }

    void OnEnable()
    {
        health.Damaged += InterruptHeal;
        health.Died += StopHealing;
        movement.Interrupted += InterruptAllActions;
    }

    void OnDisable()
    {
        health.Damaged -= InterruptHeal;
        health.Died -= StopHealing;
        movement.Interrupted -= InterruptAllActions;
        InterruptAllActions();
        movement.HoldPosition = false;
        movement.SupportDestination = null;
    }

    void Update()
    {
        if (Time.timeScale == 0f) return;
        if (!movement.CanAct || !movement.IsAggroed || movement.Target == null)
        {
            InterruptAllActions();
            movement.HoldPosition = true;
            movement.SupportDestination = null;
            return;
        }

        if (healTarget != null && CanHeal(healTarget))
        {
            CancelWeakAttack();
            Vector2 direction = AimPoint(healTarget) - body.position;
            movement.Face(direction);
            if (Time.time >= healAt)
            {
                InterruptHeal();
                KineticProjectile.LaunchHealingOrb(body.position, direction, body,
                    healAmount, orbSpeed, healRange, orbSprite);
                HealsCast++;
                if (healClip != null)
                {
                    FiringSoundEffect.Play(healClip, body.position);
                    HealSoundsPlayed++;
                }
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
                CancelWeakAttack();
                healTarget = wounded;
                healAt = Time.time + windupDuration;
                movement.AttackVelocity = Vector2.zero;
                movement.Face(AimPoint(wounded) - body.position);
                movement.SetWindup(true);
                return;
            }
        }

        UpdatePositioning();
        UpdateWeakAttack();
    }

    void FindAlly(out Health wounded)
    {
        wounded = null;
        anyAllyWounded = false;

        ScratchAllies.Clear();
        foreach (var mob in FindObjectsByType<MobMovement>(FindObjectsSortMode.None))
        {
            if (mob == movement || !mob.isActiveAndEnabled || mob.gameObject.scene != gameObject.scene ||
                mob.GetComponent<MobBroodTender>() != null)
                continue;
            ScratchAllies.Add(mob);
        }

        float maxFollowSq = followRange * followRange;
        float maxHealSq = healRange * healRange;
        bool currentAllyValid = ally != null && ally.isActiveAndEnabled &&
            ally.gameObject.scene == gameObject.scene &&
            ((Vector2)ally.transform.position - body.position).sqrMagnitude <= maxFollowSq;

        MobMovement nearest = currentAllyValid ? ally : null;
        float nearestAllySq = currentAllyValid
            ? ((Vector2)ally.transform.position - body.position).sqrMagnitude
            : maxFollowSq;
        float nearestWoundedSq = maxHealSq;

        for (int i = 0; i < ScratchAllies.Count; i++)
        {
            var mob = ScratchAllies[i];
            float distSq = ((Vector2)mob.transform.position - body.position).sqrMagnitude;
            if (!currentAllyValid && distSq <= nearestAllySq)
            {
                nearestAllySq = distSq;
                nearest = mob;
            }

            if (distSq <= maxHealSq && mob.TryGetComponent(out Health candidate) && CanHeal(candidate))
            {
                anyAllyWounded = true;
                if (Time.time >= nextHealAt && distSq <= nearestWoundedSq)
                {
                    nearestWoundedSq = distSq;
                    wounded = candidate;
                    nearest = mob;
                }
            }
        }
        ally = nearest;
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

    void UpdatePositioning()
    {
        Vector2 playerPos = movement.Target.position;
        if (ally != null && ally.isActiveAndEnabled)
        {
            Vector2 allyPos = ally.transform.position;
            float allyDist = Vector2.Distance(body.position, allyPos);
            bool hasLosToAlly = KineticProjectile.HasClearPathToAlly(body.position, allyPos, body);

            // Hysteresis band prevents stop/go oscillation around PreferredSupportDistance.
            if (hasLosToAlly && ((movement.HoldPosition && allyDist >= MinComfortDistance - 0.25f && allyDist <= MaxComfortDistance + 0.35f) ||
                (!movement.HoldPosition && allyDist >= MinComfortDistance && allyDist <= MaxComfortDistance)))
            {
                movement.SupportDestination = allyPos;
                movement.HoldPosition = true;
                return;
            }

            Vector2 awayFromPlayer = allyPos - playerPos;
            Vector2 baseDir = awayFromPlayer.sqrMagnitude > 0.001f ? awayFromPlayer.normalized : Vector2.right;
            Vector2 size = bodyCollider != null ? (Vector2)bodyCollider.bounds.size : new Vector2(0.45f, 0.42f);
            Vector2 bestDest = allyPos;
            for (int i = 0; i < CandidateAngles.Length; i++)
            {
                Vector2 rotated = (Vector2)(Quaternion.Euler(0f, 0f, CandidateAngles[i]) * baseDir);
                Vector2 candidate = allyPos + rotated * PreferredSupportDistance;
                if (movement.CanStandAt(candidate, size))
                {
                    bestDest = candidate;
                    break;
                }
            }

            movement.SupportDestination = bestDest;
            movement.HoldPosition = (bestDest - body.position).sqrMagnitude < 0.25f;
            return;
        }

        // No allies nearby: keep a safe ranged standoff from the player for weak harassment shots.
        float distToPlayer = Vector2.Distance(body.position, playerPos);
        bool clearShot = KineticProjectile.HasClearShot(body.position, playerPos, body);
        if (clearShot && distToPlayer >= SoloMinDistance && distToPlayer <= Mathf.Min(weakAttackRange, SoloMaxDistance))
        {
            movement.SupportDestination = null;
            movement.HoldPosition = true;
            return;
        }

        if (distToPlayer < SoloMinDistance)
        {
            Vector2 retreatDir = (body.position - playerPos).sqrMagnitude > 0.001f
                ? (body.position - playerPos).normalized
                : Vector2.right;
            Vector2 retreatTarget = playerPos + retreatDir * PreferredSupportDistance * 1.4f;
            Vector2 size = bodyCollider != null ? (Vector2)bodyCollider.bounds.size : new Vector2(0.45f, 0.42f);
            movement.SupportDestination = movement.CanStandAt(retreatTarget, size) ? retreatTarget : (Vector2?)null;
            movement.HoldPosition = false;
            return;
        }

        movement.SupportDestination = null;
        movement.HoldPosition = false;
    }

    void UpdateWeakAttack()
    {
        if (anyAllyWounded || weakAttackDamage <= 0 || onPlayerDamaged == null || orbSprite == null)
        {
            CancelWeakAttack();
            return;
        }

        var targetHealth = movement.Target.GetComponent<Health>();
        Vector2 origin = bodyCollider != null ? (Vector2)bodyCollider.bounds.center : body.position;
        Vector2 playerPos = movement.Target.position;
        float dist = Vector2.Distance(origin, playerPos);
        if ((targetHealth != null && targetHealth.CurrentHP <= 0f) || dist > weakAttackRange ||
            !KineticProjectile.HasClearShot(origin, playerPos, body))
        {
            CancelWeakAttack();
            return;
        }

        if (movement.HoldPosition) movement.Face(playerPos - origin);
        if (Time.time < nextWeakAttackAt) return;

        if (!isWindingWeakAttack)
        {
            isWindingWeakAttack = true;
            weakAttackAt = Time.time + weakAttackWindup;
        }

        if (mobRenderer != null)
        {
            float t = 1f - Mathf.Clamp01((weakAttackAt - Time.time) / Mathf.Max(0.01f, weakAttackWindup));
            mobRenderer.color = Color.Lerp(restingColor, new Color(1f, 0.45f, 0.35f, restingColor.a), t);
        }

        if (Time.time < weakAttackAt) return;

        KineticProjectile.Launch(origin, playerPos - origin, body, weakAttackDamage,
            weakAttackProjectileSpeed, weakAttackRange, orbSprite, onPlayerDamaged,
            tint: new Color(1f, 0.35f, 0.2f, 1f));
        WeakAttacksFired++;
        if (attackClip != null)
        {
            FiringSoundEffect.Play(attackClip, origin);
            AttackSoundsPlayed++;
        }
        isWindingWeakAttack = false;
        if (mobRenderer != null) mobRenderer.color = restingColor;
        nextWeakAttackAt = Time.time + weakAttackCooldown;
    }

    void CancelWeakAttack()
    {
        isWindingWeakAttack = false;
        if (mobRenderer != null) mobRenderer.color = restingColor;
    }

    void InterruptAllActions()
    {
        InterruptHeal();
        CancelWeakAttack();
    }

    void InterruptHeal()
    {
        if (healTarget != null) nextHealAt = Time.time + healCooldown;
        healTarget = null;
        movement.AttackVelocity = null;
        movement.SetWindup(false);
    }

    void StopHealing()
    {
        InterruptAllActions();
        enabled = false;
    }
}
