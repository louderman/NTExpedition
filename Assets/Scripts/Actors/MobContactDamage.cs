using UnityEngine;

// Mob contact damage. The mob no longer reaches into the player's components: it raises the shared
// OnPlayerDamaged channel with the damage amount, and whatever listens (the player's actor state
// machine) decides what that damage means.
//
// Kanban t_87ffd067: this remains the SINGLE owner of mob damage - same value, same channel, same
// interval - but it no longer fires on its own schedule. MobAttackFeedback calls ApplyBurst() exactly
// once on its strike frame, so the damage the player takes is the one they watched come in.
//
// Preserved behaviour: while NO MobAttackFeedback is present the component still damages on collision
// exactly as before. That keeps every mob that has not been given the new animation identical to the
// build the previous cards approved, and leaves MobContactDamage a working, independently testable
// script.
public class MobContactDamage : MonoBehaviour
{
    [SerializeField] private int damage = 10;
    [SerializeField] private float interval = 1f;
    [SerializeField] private IntGameEvent onPlayerDamaged;

    private float nextHit;
    private MobAttackFeedback feedback;
    private bool feedbackResolved;

    private EnemySettings Settings => GetComponent<MobMovement>()?.Settings;
    public int Damage => Settings?.attackDamage ?? damage;
    public float Interval => Settings?.attackCooldown ?? interval;
    public float AttackRange => Settings?.attackRange ?? 0f;
    /// <summary>Hits this component actually raised. Diagnostic for the self-test.</summary>
    public int BurstsRaised { get; private set; }
    public bool CanHit => Time.time >= nextHit;

    // Resolved lazily so a component added at runtime (the self-test builds its fixture that way) is
    // still found; GetComponentInChildren also finds an animation attached to the sprite child.
    MobAttackFeedback Feedback
    {
        get
        {
            if (!feedbackResolved)
            {
                feedback = GetComponentInChildren<MobAttackFeedback>(true);
                feedbackResolved = true;
            }
            return feedback;
        }
    }

    void OnCollisionStay2D(Collision2D collision)
    {
        if (Time.timeScale == 0f) return;
        if (Feedback != null)
        {
            // The strike is the only damage moment; collision merely proves the mob is in reach.
            if (PassesGuard(collision)) Feedback.NotifyContact(collision);
            return;
        }
        if (!PassesGuard(collision) || Time.time < nextHit) return;
        RaiseBurst();
    }

    void OnCollisionEnter2D(Collision2D collision)
    {
        if (Feedback != null && Time.timeScale != 0f && PassesGuard(collision))
            Feedback.NotifyContact(collision);
    }

    bool PassesGuard(Collision2D collision)
    {
        var movement = GetComponent<MobMovement>();
        var ownHealth = GetComponent<Health>();
        if (movement == null || movement.isStunned || (ownHealth != null && ownHealth.CurrentHP <= 0f)) return false;
        return collision.gameObject.GetComponentInParent<ExpeditionerStateController>() != null;
    }

    /// <summary>
    /// One damage application for a strike that has already been authorised by MobAttackFeedback.
    /// Returns false when the beat has not elapsed or the target cannot be damaged, so the caller can
    /// treat the strike as a miss instead of silently double-hitting.
    /// </summary>
    public bool ApplyBurst()
    {
        if (Time.timeScale == 0f || !CanHit) return false;
        RaiseBurst();
        return true;
    }

    void RaiseBurst()
    {
        nextHit = Time.time + Interval;
        BurstsRaised++;
        if (onPlayerDamaged != null) onPlayerDamaged.Raise(Damage);
    }
}
