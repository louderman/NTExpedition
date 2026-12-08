using UnityEngine;

public class KineticProjectile : MonoBehaviour
{
    Rigidbody2D owner;
    Vector2 direction;
    float damage;
    float healAmount;
    float knockback;
    float speed;
    float remainingRange;
    IntGameEvent onPlayerDamaged;

    // Enemy shots supply the player damage channel; ordinary weapon shots damage Health directly.
    public static void Launch(Vector2 origin, Vector2 direction, Rigidbody2D ownerBody,
        float shotDamage, float shotSpeed, float shotRange, Sprite projectileSprite,
        IntGameEvent onPlayerDamaged = null, float knockback = 0f, Color? tint = null)
    {
        var projectile = Spawn("Kinetic bolt", origin, direction, ownerBody, shotSpeed, shotRange, projectileSprite);
        if (projectile == null) return;
        projectile.damage = shotDamage;
        projectile.knockback = knockback;
        projectile.onPlayerDamaged = onPlayerDamaged;
        if (tint.HasValue)
        {
            var renderer = projectile.GetComponent<SpriteRenderer>();
            if (renderer != null) renderer.color = tint.Value;
        }
    }

    internal static void LaunchHealingOrb(Vector2 origin, Vector2 direction, Rigidbody2D ownerBody,
        float amount, float speed, float range, Sprite sprite)
    {
        if (amount <= 0f || direction == Vector2.zero) return;
        var projectile = Spawn("Healing orb", origin, direction, ownerBody, speed, range, sprite);
        if (projectile != null) projectile.healAmount = amount;
    }

    static KineticProjectile Spawn(string name, Vector2 origin, Vector2 direction, Rigidbody2D ownerBody,
        float speed, float range, Sprite sprite)
    {
        if (sprite == null)
        {
            Debug.LogError($"{name} sprite is not configured.");
            return null;
        }
        var bolt = new GameObject(name);
        bolt.transform.position = origin;
        // Space Station 14's world angle is south-based (Angle.ToWorldVec: 0 = south) while Unity's
        // Atan2 is east-based, so +90 degrees converts travel direction into Frontier's rotation.
        // BulletKinetic uses noRot:false and its one-direction chronobolt state resolves to the
        // South RSI row, which Frontier draws with no extra direction matrix, so the authored art
        // (pointing south) ends up pointing along the shot exactly as it does upstream.
        bolt.transform.rotation = Quaternion.Euler(0f, 0f,
            Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg + 90f);
        var renderer = bolt.AddComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        renderer.sortingOrder = 18;
        var projectile = bolt.AddComponent<KineticProjectile>();
        projectile.direction = direction.normalized;
        projectile.owner = ownerBody;
        projectile.speed = speed;
        projectile.remainingRange = range;
        return projectile;
    }

    void Update()
    {
        if (Time.timeScale == 0f) return;
        float distance = Mathf.Min(speed * Time.deltaTime, remainingRange);
        if (distance <= 0f) { Destroy(gameObject); return; }
        Vector2 start = transform.position;
        var hit = FirstHit(start, direction, distance, owner, onPlayerDamaged != null);
        if (hit.collider != null)
        {
            var health = hit.collider.attachedRigidbody != null
                ? hit.collider.attachedRigidbody.GetComponent<Health>()
                : hit.collider.GetComponentInParent<Health>();
            if (healAmount > 0f)
            {
                if (health != null && health.TryGetComponent<MobMovement>(out _))
                    health.Heal(healAmount);
            }
            else if (onPlayerDamaged != null)
            {
                if (hit.collider.GetComponentInParent<ExpeditionerStateController>() != null)
                    onPlayerDamaged.Raise(Mathf.RoundToInt(damage));
            }
            else if (health != null && health.CurrentHP > 0f &&
                (!health.TryGetComponent(out MobShellback shellback) || !shellback.BlocksProjectile(direction)))
            {
                health.TakeDamage(damage);
                if (knockback > 0f && health.CurrentHP > 0f && health.TryGetComponent<MobMovement>(out var mob))
                    mob.OnKnockback(direction * knockback, .12f);
            }
            transform.position = hit.point;
            Destroy(gameObject);
            return;
        }
        transform.position = start + direction * distance;
        remainingRange -= distance;
        if (remainingRange <= 0f) Destroy(gameObject);
    }

    // Enemy sight and projectile travel use the same blockers, so mobs cannot see through cover.
    public static bool HasClearShot(Vector2 origin, Vector2 target, Rigidbody2D owner)
    {
        Vector2 delta = target - origin;
        var hit = FirstHit(origin, delta.normalized, delta.magnitude, owner, true);
        return hit.collider == null ||
            hit.collider.GetComponentInParent<ExpeditionerStateController>() != null;
    }

    internal static bool HasClearPathToAlly(Vector2 origin, Vector2 target, Rigidbody2D owner)
    {
        Vector2 delta = target - origin;
        return FirstHit(origin, delta.normalized, delta.magnitude, owner, true).collider == null;
    }

    static RaycastHit2D FirstHit(Vector2 origin, Vector2 direction, float distance,
        Rigidbody2D owner, bool playerOnly)
    {
        foreach (var hit in Physics2D.RaycastAll(origin, direction, distance))
        {
            if (hit.collider == null || (owner != null && hit.collider.attachedRigidbody == owner)) continue;
            if (playerOnly && hit.collider.GetComponentInParent<MobMovement>() != null) continue;
            if (hit.collider.isTrigger && hit.collider.GetComponentInParent<Health>() == null) continue;
            return hit;
        }
        return default;
    }
}
