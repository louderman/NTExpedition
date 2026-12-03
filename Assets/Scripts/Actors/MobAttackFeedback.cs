using System.Collections;
using UnityEngine;

// Mob melee attack feedback (kanban t_87ffd067).
//
// Dan's report: mobs "touch the player and HP just drops" - no telegraph, no lunge, no beat between
// hits. This component gives a mob the same three-part attack read the player's unarmed punch already
// has (UnarmedCombat.Punch -> PlayShoveAnimation -> AnimateMoveSprite):
//
//   wind-up   the sprite squashes and pulls back for `windupDuration` (telegraph, no damage)
//   strike    the sprite translates toward the target exactly like the punch lunge; damage lands
//             ONCE on the frame the lunge reaches the target, and the impact clip plays only if that
//             damage actually went through
//   recovery  the sprite returns to its exact captured resting transform, then the beat runs out
//
// WHAT TRIGGERS DAMAGE (decided and documented per the card)
// MobContactDamage stays the single owner of mob damage: same 10 damage, same 1 s interval, same
// OnPlayerDamaged channel, same stats. It no longer fires by itself while this component is enabled;
// it exposes ApplyBurst() and this component calls it exactly once, on the strike frame. The strike is
// only legal while the mob is genuinely touching the player, so:
//   * a whiff (contact broken before the strike frame) deals nothing;
//   * a bonk against a crate or wall deals nothing;
//   * reach does not grow - the ~0.3 u sprite lunge happens inside the overlap that already existed;
//   * damage and animation share one cadence, instead of HP draining silently.
// The only behavioural change is a `windupDuration` delay before a touch turns into damage, which is
// exactly the telegraph the card asks for. Damage values, pathing, spawns and mob stats are untouched.
//
// The lunge only writes the child sprite's localPosition/localScale and always restores the captured
// baseline, so MobMovement pathing, shove recoil rotation and the Animator (which drives only
// m_Sprite) are unaffected.
//
// Health is optional for contact attackers. Where present, it cancels the attack on death.
public class MobAttackFeedback : MonoBehaviour
{
    public enum AttackPhase { Idle, Windup, Strike, Recovery }

    [Header("Telegraph")]
    [SerializeField, Min(0f)] float windupDuration = 0.22f;
    [SerializeField, Min(0f)] float windupPullBack = 0.09f;
    [SerializeField, Min(1f)] float windupStretch = 1.1f;

    [Header("Lunge (same shape as the player's unarmed punch)")]
    [SerializeField, Min(0f)] float lungeDistance = 0.3f;
    // UnarmedCombat.AnimateMoveSprite hard-codes 0.1 s per leg; the mob keeps that same beat.
    [SerializeField, Min(.01f)] float lungeLegDuration = 0.1f;

    [Header("Audio (existing Frontier melee clips, CC-BY-SA-3.0)")]
    [SerializeField] AudioClip swingClip;
    [SerializeField] AudioClip[] impactClips;
    [SerializeField, Range(0f, 1f)] float swingVolume = 0.45f;
    [SerializeField, Range(0f, 1f)] float impactVolume = 0.8f;

    // ---------------------------------------------------------------- diagnostics for the self-test
    public AttackPhase Phase { get; private set; }
    public int StrikesStarted { get; private set; }
    /// <summary>Strikes whose burst actually damaged the target.</summary>
    public int HitsLanded { get; private set; }
    /// <summary>Strikes that reached the target with nothing left to damage (a miss).</summary>
    public int Misses { get; private set; }
    /// <summary>Windups cancelled by knockback, shove, death or lost contact.</summary>
    public int WindupsAborted { get; private set; }
    public int ImpactSoundsPlayed { get; private set; }
    public int SwingSoundsPlayed { get; private set; }
    /// <summary>Furthest the sprite travelled from its resting local position during the last strike.</summary>
    public float LastLungeTravel { get; private set; }
    /// <summary>How many collision reports from the player have been received.</summary>
    public int ContactReports { get; private set; }
    public bool TelegraphVisible => Phase == AttackPhase.Windup;
    public Vector3 RestingLocalPosition => restingLocalPosition;
    public Vector3 RestingLocalScale => restingLocalScale;
    public Transform SpriteRoot => spriteRoot;
    public float WindupDuration => windupDuration;
    public float LungeDistance => lungeDistance;

    MobMovement movement;
    Health health;
    MobContactDamage contactDamage;
    SpriteRenderer mobRenderer;
    Transform spriteRoot;
    AudioSource audioSource;

    Vector3 restingLocalPosition;
    Vector3 restingLocalScale;
    bool baselineCaptured;
    Vector2 strikeDirection = Vector2.right;
    float contactRefreshedAt = -9999f;
    Coroutine attack;
    int impactCursor;

    void Awake()
    {
        movement = GetComponent<MobMovement>();
        health = GetComponent<Health>();
        contactDamage = GetComponent<MobContactDamage>();
        mobRenderer = GetComponentInChildren<SpriteRenderer>();
        if (mobRenderer != null) spriteRoot = mobRenderer.transform;
        audioSource = GetComponent<AudioSource>();
        if (audioSource == null) audioSource = gameObject.AddComponent<AudioSource>();
        audioSource.playOnAwake = false;
        audioSource.loop = false;
        audioSource.spatialBlend = 0f;
        CaptureBaseline();
    }

    void OnEnable()
    {
        if (health != null) health.Died += OnDied;
        if (movement != null) movement.Interrupted += OnInterrupted;
        CaptureBaseline();
    }

    void OnDisable()
    {
        if (health != null) health.Died -= OnDied;
        if (movement != null) movement.Interrupted -= OnInterrupted;
        AbortAttack(false);
    }

    void CaptureBaseline()
    {
        if (spriteRoot == null) { baselineCaptured = false; return; }
        restingLocalPosition = spriteRoot.localPosition;
        restingLocalScale = spriteRoot.localScale;
        baselineCaptured = true;
    }

    void OnDied()
    {
        AbortAttack(false);
        enabled = false;
    }

    // A punch shove or knockback grants the mob breathing room: the wind-up is discarded and the
    // cooldown is left to run, so the interrupted attack can never land retroactively.
    void OnInterrupted() => AbortAttack(true);

    /// <summary>
    /// Called by MobContactDamage for a player collision. Kept public so the collision gate is one
    /// authoritative entry point and the self-test can prove the gate rejects non-contact strikes.
    /// </summary>
    public void NotifyContact(Collision2D collision)
    {
        if (collision == null) return;
        var player = collision.gameObject.GetComponentInParent<ExpeditionerStateController>();
        if (player == null) return;
        ContactReports++;
        contactRefreshedAt = Time.time;
        Vector2 direction = (Vector2)collision.transform.position - (Vector2)transform.position;
        strikeDirection = direction.sqrMagnitude < .0001f ? Vector2.down : direction.normalized;
    }

    /// <summary>
    /// True while the mob is genuinely overlapping the player. The collision callback is the cheap fast
    /// path, but a body at rest inside the player (Rigidbody2D sleeping) stops receiving
    /// OnCollisionStay2D, and then a mob would stand in the player's face doing nothing. The overlap
    /// query asks the same question directly, and it still cannot reach through a wall because it
    /// requires a real overlap.
    /// </summary>
    public bool IsTouchingPlayer
    {
        get
        {
            if (contactDamage.AttackRange > 0f && movement.Target != null)
            {
                Vector2 target = movement.Target.position;
                Vector2 delta = target - (Vector2)transform.position;
                if (delta.sqrMagnitude > contactDamage.AttackRange * contactDamage.AttackRange ||
                    !KineticProjectile.HasClearShot(transform.position, target, GetComponent<Rigidbody2D>()))
                    return false;
                if (delta.sqrMagnitude > .0001f) strikeDirection = delta.normalized;
                return true;
            }
            if (Time.time - contactRefreshedAt <= Mathf.Max(.02f, Time.deltaTime * 2f)) return true;
            var self = GetComponent<Collider2D>();
            if (self == null) return false;
            Bounds bounds = self.bounds;
            var hits = Physics2D.OverlapBoxAll(bounds.center, bounds.size, 0f);
            foreach (var hit in hits)
            {
                if (hit == null) continue;
                var player = hit.GetComponentInParent<ExpeditionerStateController>();
                if (player == null) continue;
                contactRefreshedAt = Time.time;
                Vector2 direction = (Vector2)player.transform.position - (Vector2)transform.position;
                if (direction.sqrMagnitude > .0001f) strikeDirection = direction.normalized;
                return true;
            }
            return false;
        }
    }

    void Update()
    {
        if (Time.timeScale == 0f) return;
        if (!CanAct)
        {
            if (Phase != AttackPhase.Idle) AbortAttack(true);
            return;
        }
        if (Phase != AttackPhase.Idle) return;

        // No contact, no attack: this is the fairness gate. It also means the 1 s beat of a mob
        // sitting inside the player is spent wound up, striking and recovering rather than idling.
        if (!IsTouchingPlayer || !contactDamage.CanHit) return;
        attack = StartCoroutine(AttackRoutine());
    }

    IEnumerator AttackRoutine()
    {
        if (!baselineCaptured || spriteRoot == null) yield break;
        StrikesStarted++;
        LastLungeTravel = 0f;
        Vector2 direction = strikeDirection;
        Vector3 lungePoint = restingLocalPosition + (Vector3)(direction * lungeDistance);
        Vector3 pulledBack = restingLocalPosition - (Vector3)(direction * windupPullBack);
        Vector3 stretched = new(restingLocalScale.x / windupStretch, restingLocalScale.y * windupStretch,
            restingLocalScale.z);

        // ---------------------------------------------------------------- wind-up (telegraph)
        Phase = AttackPhase.Windup;
        float elapsed = 0f;
        while (elapsed < windupDuration)
        {
            if (!CanAct) { AbortAttack(true); yield break; }
            // Contact broken during the wind-up: cancel, so an enemy that walks off does not hit.
            if (!IsTouchingPlayer) { AbortAttack(true); yield break; }
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / Mathf.Max(.0001f, windupDuration));
            spriteRoot.localPosition = Vector3.Lerp(restingLocalPosition, pulledBack, t);
            spriteRoot.localScale = Vector3.Lerp(restingLocalScale, stretched, t);
            yield return null;
        }

        // ---------------------------------------------------------------- strike
        Phase = AttackPhase.Strike;
        if (!CanAct) { AbortAttack(true); yield break; }
        PlayClip(swingClip, swingVolume, false);
        yield return StartCoroutine(MoveSprite(restingLocalPosition, lungePoint, direction));
        // The single damage application, on the frame the lunge arrives.
        ResolveStrike();
        if (!CanAct) { AbortAttack(true); yield break; }

        // ---------------------------------------------------------------- recovery
        Phase = AttackPhase.Recovery;
        yield return StartCoroutine(MoveSprite(spriteRoot.localPosition, restingLocalPosition, direction));
        spriteRoot.localPosition = restingLocalPosition;
        spriteRoot.localScale = restingLocalScale;
        // The contact interval is the beat: nothing can strike again until MobContactDamage is ready.
        while (!contactDamage.CanHit)
        {
            if (!CanAct) { AbortAttack(true); yield break; }
            yield return null;
        }
        Phase = AttackPhase.Idle;
        attack = null;
    }

    bool CanAct
    {
        get
        {
            bool alive = health == null || health.CurrentHP > 0f;
            return alive && (movement == null || movement.CanAct);
        }
    }

    IEnumerator MoveSprite(Vector3 from, Vector3 to, Vector2 direction)
    {
        if (spriteRoot == null) yield break;
        Vector3 scaleFrom = spriteRoot.localScale;
        Vector3 scaleTo = restingLocalScale;
        float elapsed = 0f;
        float duration = Mathf.Max(.01f, lungeLegDuration);
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            spriteRoot.localPosition = Vector3.Lerp(from, to, t);
            // The forward leg releases the squash; the return leg keeps the resting scale.
            spriteRoot.localScale = Vector3.Lerp(scaleFrom, scaleTo, t);
            LastLungeTravel = Mathf.Max(LastLungeTravel, Vector3.Distance(restingLocalPosition, spriteRoot.localPosition));
            yield return null;
        }
        spriteRoot.localPosition = to;
        spriteRoot.localScale = scaleTo;
        LastLungeTravel = Mathf.Max(LastLungeTravel, Vector3.Distance(restingLocalPosition, to));
    }

    void ResolveStrike()
    {
        // A target that left during the lunge is a miss, and a miss deals nothing.
        if (!IsTouchingPlayer) { Misses++; return; }
        if (!contactDamage.ApplyBurst())
        {
            Misses++;
            // Frontier plays swing sound for a whiff and hit sound only for a connect; a bat that
            // touches nothing must not thud.
            return;
        }
        HitsLanded++;
        PlayClip(NextImpactClip(), impactVolume, true);
    }

    AudioClip NextImpactClip()
    {
        if (impactClips == null || impactClips.Length == 0) return null;
        return impactClips[impactCursor++ % impactClips.Length];
    }

    void PlayClip(AudioClip clip, float volume, bool impact)
    {
        // Counters record the REQUEST, so the executable self-test can prove the cue was asked for
        // exactly once per connecting strike even on a fixture that carries no clips. Whether every mob
        // actually has the clips assigned is asserted separately by the asset gate.
        if (impact) ImpactSoundsPlayed++;
        else SwingSoundsPlayed++;
        if (clip == null || audioSource == null) return;
        audioSource.PlayOneShot(clip, volume);
    }

    void AbortAttack(bool countAbort)
    {
        if (attack != null) { StopCoroutine(attack); attack = null; }
        if (countAbort && Phase == AttackPhase.Windup) WindupsAborted++;
        Phase = AttackPhase.Idle;
        if (baselineCaptured && spriteRoot != null)
        {
            spriteRoot.localPosition = restingLocalPosition;
            spriteRoot.localScale = restingLocalScale;
        }
    }
}
