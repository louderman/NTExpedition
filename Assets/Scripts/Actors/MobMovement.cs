using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

public class MobMovement : MonoBehaviour
{
    public float moveSpeed;
    [SerializeField] private EnemySettings settings;
    public EnemySettings Settings => settings;
    private float DetectionRange => settings?.detectionRange ?? aggroRadius;
    private float KnockbackScale => 1f - Mathf.Clamp01(settings?.knockbackResistance ?? 0f);
    public Boolean isStunned;
    private Coroutine recoveryCoroutine;
    private bool isRecoiling;
    private Coroutine recoilCoroutine;
    private Quaternion uprightRotation;
    [SerializeField] private SpriteRenderer mobRenderer;                                                                                                                                          
    [SerializeField] private Sprite[] mobSprites;
    [SerializeField] private Sprite[] windupSprites;
    [SerializeField] private GameObject protagObject;
    [SerializeField] private Animator mobAnimator;
    [SerializeField] private Rigidbody2D mobBody;
    [SerializeField] private bool lethal;
    [SerializeField] private bool directionless;
    [SerializeField, Min(0.1f)] private float aggroRadius = 6f;
    [SerializeField, Min(0.1f)] private float deaggroRadius = 10f;
    [SerializeField, Min(0.1f)] private float repathInterval = 0.3f;
    [SerializeField] private Tilemap navigationFloor;
    [SerializeField, Min(0.05f)] private float waypointReachDistance = 0.18f;
    [SerializeField, Min(0.1f)] private float stuckRepathDelay = 0.4f;
    public bool IsAggroed { get; private set; }
    public bool IsLethal => lethal && !isStunned;
    public bool CanAct => isActiveAndEnabled && !isStunned && !isRecoiling;
    public Transform Target => protagObject != null ? protagObject.transform : null;
    public bool HoldPosition { get; set; }
    // A zero attack velocity holds the current facing as well as the position.
    internal Vector2? AttackVelocity { get; set; }
    internal Vector2? SupportDestination { get; set; }
    public event Action Interrupted;
    private static readonly List<MobMovement> ActiveMobs = new();
    private GridPathfinder pathfinder;
    private Collider2D bodyCollider;
    private readonly List<Vector2> path = new();
    private int waypoint;
    private float nextPathTime;
    private Vector2 lastProgressPosition;
    private float stuckTimer;
    private float avoidBoostUntil;
    private float forcePathUntil;
    private Vector2 lastRequestedTarget;
    [SerializeField] private AudioClip allyThrowClip;
    private float baseMass = 1f;
    private float nextAllyThrowAt;
    private float blockerOverlapTimer;
    public float BaseMass => baseMass;
    public int AlliesThrown { get; private set; }
    private enum Facing { South, North, East, West };
    private Facing facing;
    private bool windingUp;

    internal Vector2 FacingDirection => facing switch
    {
        Facing.North => Vector2.up,
        Facing.East => Vector2.right,
        Facing.West => Vector2.left,
        _ => Vector2.down
    };
    void Awake()
    {
        bodyCollider = GetComponent<Collider2D>();
        if (mobBody != null)
        {
            mobBody.useAutoMass = false;
            baseMass = settings != null ? Mathf.Max(0.01f, settings.mass) : Mathf.Max(0.01f, mobBody.mass);
            ApplyMassForState();
        }
        EnsurePathfinder();
    }

    void ApplyMassForState()
    {
        if (mobBody == null) return;
        mobBody.mass = isStunned ? 0.5f : baseMass;
    }

    void OnEnable()
    {
        if (!ActiveMobs.Contains(this)) ActiveMobs.Add(this);
        ApplyMassForState();
        ResetRoute();
    }

    void OnDisable()
    {
        ActiveMobs.Remove(this);
    }

    void OnValidate()
    {
        aggroRadius = Mathf.Max(0.1f, aggroRadius);
        deaggroRadius = Mathf.Max(aggroRadius + 0.1f, deaggroRadius);
        repathInterval = Mathf.Max(0.1f, repathInterval);
        waypointReachDistance = Mathf.Max(0.05f, waypointReachDistance);
        stuckRepathDelay = Mathf.Max(0.1f, stuckRepathDelay);
    }
    void Start()
    {
        if (protagObject == null)
            SetTarget(FindAnyObjectByType<ExpeditionerStateController>()?.gameObject);
        recoveryCoroutine = null;
        uprightRotation = mobRenderer.transform.localRotation;
        lastProgressPosition = mobBody != null ? mobBody.position : (Vector2)transform.position;
        stuckTimer = 0f;
    }

    void ResetRoute()
    {
        path.Clear();
        waypoint = 0;
        nextPathTime = 0f;
        stuckTimer = 0f;
        lastProgressPosition = mobBody != null ? mobBody.position : (Vector2)transform.position;
    }

    public void SetTarget(GameObject target)
    {
        protagObject = target;
        IsAggroed = false;
        HoldPosition = false;
        AttackVelocity = null;
        SupportDestination = null;
        ResetRoute();
    }

    public void SetNavigationFloor(Tilemap floor)
    {
        if (floor == null || floor.gameObject.scene != gameObject.scene) return;
        navigationFloor = floor;
        pathfinder = new GridPathfinder(navigationFloor);
        ResetRoute();
    }

    internal bool CanStandAt(Vector2 position, Vector2 size)
    {
        return EnsurePathfinder() && pathfinder.CanTravel(position, position, size, bodyCollider);
    }

    bool EnsurePathfinder()
    {
        if (navigationFloor != null && pathfinder != null) return true;
        SetNavigationFloor(GridPathfinder.FindSceneFloor(gameObject.scene));
        return navigationFloor != null && pathfinder != null;
    }

    public void FaceTarget()
    {
        if (Target != null) Face(Target.position - transform.position);
    }

    internal void Face(Vector2 direction)
    {
        facing = Mathf.Abs(direction.x) > Mathf.Abs(direction.y)
            ? (direction.x >= 0f ? Facing.East : Facing.West)
            : (direction.y >= 0f ? Facing.North : Facing.South);
        DisplayFacing();
    }

    internal void SetWindup(bool active)
    {
        if (windingUp == active) return;
        windingUp = active;
        if (enabled) DisplayFacing();
    }

    void DisplayFacing()
    {
        if (directionless) return;
        int index = (int)facing;
        if (mobAnimator != null) mobAnimator.SetInteger("Facing", index);
        else mobRenderer.sprite = windingUp ? windupSprites[index] : mobSprites[index];
    }

    void FixedUpdate()
    {
        float distance = protagObject == null ? float.PositiveInfinity :
            Vector2.Distance(transform.position, protagObject.transform.position);
        bool wasAggroed = IsAggroed;
        IsAggroed = protagObject != null && (IsAggroed
            ? distance <= Mathf.Max(deaggroRadius + DetectionRange - aggroRadius, DetectionRange + 0.1f)
            : distance <= DetectionRange);
        if (!IsAggroed || !wasAggroed)
            ResetRoute();

        // Chase and idle must both leave shove and recoil velocity alone.
        if (isStunned || isRecoiling) return;
        if (!IsAggroed || bodyCollider == null)
        {
            mobBody.linearVelocity = Vector2.zero;
            return;
        }
        if (AttackVelocity is Vector2 attackVelocity)
        {
            Vector2 center = bodyCollider.bounds.center;
            Vector2 stepEnd = center + attackVelocity * Time.fixedDeltaTime;
            mobBody.linearVelocity = attackVelocity != Vector2.zero && EnsurePathfinder() &&
                pathfinder.CanTravel(center, stepEnd, bodyCollider.bounds.size, bodyCollider)
                ? attackVelocity : Vector2.zero;
            return;
        }
        if (HoldPosition)
        {
            mobBody.linearVelocity = Vector2.zero;
            FaceTarget();
            return;
        }
        if (!EnsurePathfinder())
        {
            mobBody.linearVelocity = Vector2.zero;
            return;
        }

        Vector2 position = bodyCollider.bounds.center;
        Vector2 size = bodyCollider.bounds.size;
        Vector2 target = (SupportDestination ?? (Vector2)protagObject.transform.position) +
            (position - (Vector2)transform.position);

        if ((target - lastRequestedTarget).sqrMagnitude > 0.35f * 0.35f)
        {
            path.Clear();
            waypoint = 0;
            nextPathTime = 0f;
            lastRequestedTarget = target;
        }

        Vector2 progressPosition = mobBody.position;
        if (Vector2.Distance(progressPosition, lastProgressPosition) >= 0.08f)
        {
            lastProgressPosition = progressPosition;
            stuckTimer = 0f;
        }
        else
        {
            stuckTimer += Time.fixedDeltaTime;
            if (stuckTimer >= stuckRepathDelay)
            {
                path.Clear();
                waypoint = 0;
                nextPathTime = 0f;
                stuckTimer = 0f;
                avoidBoostUntil = Time.time + 0.8f;
                if (Vector2.Distance(position, target) > 0.9f)
                    forcePathUntil = Time.time + 1.0f;
            }
        }

        Vector2 destination = target;
        bool useDirect = Time.time >= forcePathUntil &&
            pathfinder.CanTravelDirect(position, target, size, bodyCollider);
        if (!useDirect)
        {
            if (Time.time >= nextPathTime)
            {
                pathfinder.FindPath(position, target, size, path, bodyCollider);
                // Skip the start cell only when the next cell has full corner clearance and lies ahead.
                waypoint = path.Count > 1 &&
                    pathfinder.CanTravelDirect(position, path[1], size, bodyCollider) &&
                    Vector2.Dot(path[1] - position, path[1] - path[0]) > 0f ? 1 : 0;
                nextPathTime = Time.time + repathInterval;
            }
            float clearanceMargin = Mathf.Min(0.5f - size.x * 0.5f, 0.5f - size.y * 0.5f);
            float effectiveReach = Mathf.Clamp(clearanceMargin * 0.75f, 0.04f, waypointReachDistance);
            while (waypoint < path.Count &&
                Vector2.Distance(position, path[waypoint]) <= effectiveReach) waypoint++;
            if (waypoint >= path.Count)
            {
                mobBody.linearVelocity = Vector2.zero;
                return;
            }
            destination = path[waypoint];
        }
        else
        {
            path.Clear();
            waypoint = 0;
            nextPathTime = 0f;
        }

        Vector2 toDestination = destination - position;
        float distToDest = toDestination.magnitude;
        if (distToDest <= 0.001f)
        {
            mobBody.linearVelocity = Vector2.zero;
            return;
        }

        float speed = settings?.movementSpeed ?? moveSpeed;
        Vector2 desiredDir = toDestination / distToDest;
        if (settings != null && settings.throwsBlockingAllies)
            TryThrowBlockingAlly(position, desiredDir, size);
        Vector2 crowdSteer = ComputeCrowdSteering(position, desiredDir, size);
        Vector2 steeredDir = desiredDir + crowdSteer;
        if (steeredDir.sqrMagnitude > 0.001f) steeredDir.Normalize();
        else steeredDir = desiredDir;

        float maxStep = Mathf.Min(distToDest, speed * Time.fixedDeltaTime);
        Vector2 chosenStep = ResolveTravelStep(position, size, desiredDir, steeredDir, crowdSteer, maxStep);
        if (chosenStep.sqrMagnitude <= 1e-8f)
        {
            path.Clear();
            nextPathTime = 0f;
            mobBody.linearVelocity = Vector2.zero;
            return;
        }
        mobBody.linearVelocity = chosenStep / Time.fixedDeltaTime;
        if (toDestination.sqrMagnitude > 0.001f) Face(toDestination);
    }

    Vector2 ComputeCrowdSteering(Vector2 position, Vector2 desiredDir, Vector2 size)
    {
        float myRadius = Mathf.Max(size.x, size.y) * 0.5f;
        Vector2 steer = Vector2.zero;
        float stuckBoost = (stuckTimer >= 0.15f || Time.time < avoidBoostUntil) ? 1.8f : 1f;
        Vector2 rightPerp = new Vector2(desiredDir.y, -desiredDir.x);

        for (int i = 0; i < ActiveMobs.Count; i++)
        {
            MobMovement other = ActiveMobs[i];
            if (other == null || other == this || !other.isActiveAndEnabled ||
                other.gameObject.scene != gameObject.scene || other.bodyCollider == null)
                continue;

            Vector2 otherPos = other.bodyCollider.bounds.center;
            Vector2 otherSize = other.bodyCollider.bounds.size;
            float otherRadius = Mathf.Max(otherSize.x, otherSize.y) * 0.5f;
            float combined = myRadius + otherRadius;

            Vector2 toOther = otherPos - position;
            float dist = toOther.magnitude;
            float avoidRange = combined * 2.5f;
            if (dist >= avoidRange) continue;

            if (dist <= 0.0001f)
            {
                float tie = GetEntityId().CompareTo(other.GetEntityId()) < 0 ? 1f : -1f;
                steer += rightPerp * (1.8f * tie);
                continue;
            }

            Vector2 dirToOther = toOther / dist;
            // Separation keeps crowding mobs from jamming into one point.
            float sepRange = combined * 1.25f;
            if (dist < sepRange)
            {
                float weight = (sepRange - dist) / sepRange;
                steer -= dirToOther * (weight * 1.1f);
            }

            // Sidestep mobs ahead of us; right-hand rule sends opposing mobs to opposite sides.
            float ahead = Vector2.Dot(dirToOther, desiredDir);
            float lateralOffset = Mathf.Abs(Vector2.Dot(toOther, rightPerp));
            if (ahead > 0.15f && lateralOffset < combined * 1.15f)
            {
                Vector2 otherVel = other.mobBody != null ? other.mobBody.linearVelocity : Vector2.zero;
                bool opposing = Vector2.Dot(otherVel, desiredDir) < 0.25f || otherVel.sqrMagnitude < 0.25f;
                float proximity = (avoidRange - dist) / avoidRange;
                float sideSign;
                if (opposing)
                {
                    // Consistent right-hand rule: East steps South, West steps North -> zero head-on deadlock.
                    sideSign = 1f;
                }
                else
                {
                    float cross = desiredDir.x * toOther.y - desiredDir.y * toOther.x;
                    sideSign = Mathf.Abs(cross) > 0.05f ? (cross > 0f ? 1f : -1f)
                        : (GetEntityId().CompareTo(other.GetEntityId()) < 0 ? 1f : -1f);
                }

                // When directly blocked face-to-face, cancel forward push into the blocker so lateral sidestep wins cleanly.
                if (ahead > 0.55f && dist < combined * 1.5f)
                    steer -= desiredDir * (0.95f * Mathf.Clamp01(proximity * 2f));

                steer += rightPerp * (sideSign * (0.9f + proximity * 1.8f) * (opposing ? 1.5f : 1.0f) * stuckBoost);
            }
        }
        return Vector2.ClampMagnitude(steer, 3.2f);
    }

    Vector2 ResolveTravelStep(Vector2 position, Vector2 size, Vector2 desiredDir,
        Vector2 steeredDir, Vector2 crowdSteer, float maxStep)
    {
        Vector2 step = steeredDir * maxStep;
        if (pathfinder.CanTravel(position, position + step, size, bodyCollider))
            return step;

        // If right-hand crowd steering ran into a wall, try mirroring the lateral avoidance.
        if (crowdSteer.sqrMagnitude > 0.01f)
        {
            Vector2 mirrored = desiredDir - crowdSteer;
            if (mirrored.sqrMagnitude > 0.001f)
            {
                step = mirrored.normalized * maxStep;
                if (pathfinder.CanTravel(position, position + step, size, bodyCollider))
                    return step;
            }
        }

        // Try direct unsteered step.
        step = desiredDir * maxStep;
        if (pathfinder.CanTravel(position, position + step, size, bodyCollider))
        {
            // If physics contact stalled us along the primary axis (e.g. a BoxCollider2D corner),
            // nudge along the secondary axis to finish aligning with the waypoint/corridor.
            if (stuckTimer >= 0.18f && Mathf.Abs(desiredDir.x) > 0.05f && Mathf.Abs(desiredDir.y) > 0.05f)
            {
                Vector2 alignAxis = Mathf.Abs(desiredDir.x) >= Mathf.Abs(desiredDir.y)
                    ? new Vector2(0f, Mathf.Sign(desiredDir.y))
                    : new Vector2(Mathf.Sign(desiredDir.x), 0f);
                Vector2 alignStep = alignAxis * maxStep;
                if (pathfinder.CanTravel(position, position + alignStep, size, bodyCollider))
                    return alignStep;
            }
            return step;
        }

        // Axis-aligned wall slide: keeps enemies gliding smoothly around corners instead of halting.
        Vector2 primaryAxis = Mathf.Abs(desiredDir.x) >= Mathf.Abs(desiredDir.y)
            ? new Vector2(Mathf.Sign(desiredDir.x), 0f)
            : new Vector2(0f, Mathf.Sign(desiredDir.y));
        Vector2 secondaryAxis = Mathf.Abs(desiredDir.x) >= Mathf.Abs(desiredDir.y)
            ? new Vector2(0f, Mathf.Sign(desiredDir.y))
            : new Vector2(Mathf.Sign(desiredDir.x), 0f);

        if (primaryAxis != Vector2.zero)
        {
            step = primaryAxis * maxStep;
            if (pathfinder.CanTravel(position, position + step, size, bodyCollider))
                return step;
        }
        if (secondaryAxis != Vector2.zero)
        {
            step = secondaryAxis * maxStep;
            if (pathfinder.CanTravel(position, position + step, size, bodyCollider))
                return step;
        }

        return Vector2.zero;
    }

    void TryThrowBlockingAlly(Vector2 position, Vector2 desiredDir, Vector2 size)
    {
        if (Time.time < nextAllyThrowAt || mobBody == null || bodyCollider == null)
        {
            blockerOverlapTimer = 0f;
            return;
        }

        MobMovement blocker = null;
        Vector2 blockerToPos = Vector2.zero;
        float bestDist = float.MaxValue;
        float myRadius = Mathf.Max(size.x, size.y) * 0.5f;

        for (int i = 0; i < ActiveMobs.Count; i++)
        {
            MobMovement other = ActiveMobs[i];
            if (other == null || other == this || !other.isActiveAndEnabled ||
                other.gameObject.scene != gameObject.scene || other.bodyCollider == null || other.mobBody == null)
                continue;
            if (other.baseMass >= baseMass * 0.5f) continue;

            Vector2 toOther = (Vector2)other.bodyCollider.bounds.center - position;
            float dist = toOther.magnitude;
            float otherRadius = Mathf.Max(other.bodyCollider.bounds.size.x, other.bodyCollider.bounds.size.y) * 0.5f;
            float threshold = Mathf.Max(1.15f, (myRadius + otherRadius) * 1.4f);
            if (dist > threshold || dist <= 0.0001f) continue;
            if (Vector2.Dot(toOther / dist, desiredDir) <= 0.35f) continue;

            if (dist < bestDist)
            {
                bestDist = dist;
                blocker = other;
                blockerToPos = toOther;
            }
        }

        if (blocker == null)
        {
            blockerOverlapTimer = 0f;
            return;
        }

        blockerOverlapTimer += Time.fixedDeltaTime;
        if (blockerOverlapTimer < 0.2f) return;

        Vector2 rightPerp = new Vector2(desiredDir.y, -desiredDir.x);
        float sideSign = Vector2.Dot(blockerToPos, rightPerp) >= 0f ? 1f : -1f;
        Vector2 tossDir = (desiredDir * 0.6f + rightPerp * sideSign).normalized;
        Vector2 altDir = (desiredDir * 0.6f - rightPerp * sideSign).normalized;
        if (EnsurePathfinder())
        {
            Vector2 otherPos = blocker.bodyCollider.bounds.center;
            Vector2 otherSize = blocker.bodyCollider.bounds.size;
            if (!pathfinder.CanTravel(otherPos, otherPos + tossDir * 0.9f, otherSize, blocker.bodyCollider) &&
                pathfinder.CanTravel(otherPos, otherPos + altDir * 0.9f, otherSize, blocker.bodyCollider))
                tossDir = altDir;
        }

        blocker.OnKnockback(tossDir * settings.allyThrowImpulse, 0.25f, interrupt: false);
        AlliesThrown++;
        nextAllyThrowAt = Time.time + settings.allyThrowCooldown;
        blockerOverlapTimer = 0f;
        if (allyThrowClip != null) FiringSoundEffect.Play(allyThrowClip, mobBody.position);
    }

    public void OnKnockback(Vector2 impulse, float duration, bool interrupt = true)
    {
        if (impulse.sqrMagnitude <= 0f) return;
        if (interrupt && duration > 0f) Interrupted?.Invoke();
        float recoilDuration = duration > 0f ? duration : 0.1f;
        if (recoilCoroutine != null) StopCoroutine(recoilCoroutine); // cancel the old expiry.
        isRecoiling = true; // prevent chase from erasing the impulse.
        if (duration > 0f) mobBody.linearVelocity = Vector2.zero; // remove forward momentum before the small kick.
        float massScale = mobBody != null ? Mathf.Max(0.01f, mobBody.mass) : 1f;
        mobBody.AddForce(impulse * (KnockbackScale * massScale), ForceMode2D.Impulse);
        recoilCoroutine = StartCoroutine(RecoverFromKnockback(recoilDuration));
    }

    IEnumerator RecoverFromKnockback(float duration)
    {
        yield return new WaitForSeconds(duration);
        isRecoiling = false;
        recoilCoroutine = null;
    }

    public void OnShove(Vector2 impulseVector, float shoveDuration)
    {
        Interrupted?.Invoke();
        // probably will be expanded to include other things.
        // for now, only shove matters.
        float massScale = mobBody != null ? Mathf.Max(0.01f, mobBody.mass) : 1f;
        mobBody.AddForce(impulseVector * (KnockbackScale * massScale), ForceMode2D.Impulse);
        if (shoveDuration <= 0f)
        {
            // Keep the applied impulse from being erased by FixedUpdate's idle/chase branch.
            // Recoil is movement ownership, not a stun: isStunned and the stun animation remain untouched.
            isRecoiling = true;
            if (recoilCoroutine != null) StopCoroutine(recoilCoroutine);
            recoilCoroutine = StartCoroutine(RecoverFromKnockback(0.12f));
            return;
        }
        Quaternion startingRotation = mobRenderer.transform.localRotation;
        Quaternion finalRotation;
        if(isStunned == true)
        {
            if(recoveryCoroutine != null)
            {
                StopCoroutine(recoveryCoroutine);
                recoveryCoroutine = StartCoroutine(RecoverFromShove(shoveDuration));
            }
        }
        else
        {
            isStunned = true;
            ApplyMassForState();
            if(Mathf.Abs(impulseVector.x) > Mathf.Abs(impulseVector.y))
            {
                if(impulseVector.x >= 0)
                {
                    finalRotation = Quaternion.Euler(0f, 0f, -90f);
                }
                else
                {
                    finalRotation = Quaternion.Euler(0f, 0f, 90f);
                }
            }
            else
            {
                if(impulseVector.y >= 0)
                {
                    finalRotation = Quaternion.Euler(0f, 0f, -90f);
                }
                else
                {
                    finalRotation = Quaternion.Euler(0f, 0f, 90f);
                }
            }
            recoveryCoroutine = StartCoroutine(RecoverFromShove(shoveDuration));
            StartCoroutine(AnimateRotateSprite(startingRotation, finalRotation, 0.3f));
        }
        
    }
    IEnumerator RecoverFromShove(float stunDuration)
    {
        yield return new WaitForSeconds(stunDuration);

        Quaternion currentRotation = mobRenderer.transform.localRotation;
        yield return StartCoroutine(AnimateRotateSprite(currentRotation, uprightRotation, 0.3f));

        isStunned = false;
        ApplyMassForState();
        recoveryCoroutine = null;
    }
    IEnumerator AnimateRotateSprite(Quaternion start, Quaternion target, float duration)
    {
        float elapsed = 0f; // state survives between Coroutine resumes

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float progress = elapsed / duration;

            mobRenderer.transform.localRotation = Quaternion.Slerp(start, target, progress);

            yield return null; // resume loop on the next frame
        }

        mobRenderer.transform.localRotation = target;
    }
}
