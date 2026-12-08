using UnityEngine;

// Held weapon tuning comes from its asset. Ammo and cooldowns belong to the item instance.
public class RangedWeapon : MonoBehaviour
{
    public enum HeldDirection { South, North, East, West }

    [SerializeField, Min(0f)] float damage = 5f;
    [SerializeField, Min(0.05f)] float fireCooldown = .65f;
    // Remaining travel distance, consumed per frame by KineticProjectile. For the double-barrel shotgun this
    // is 200 = Frontier's projectileSpeed 20 x TimedDespawn lifetime 10 s (NFBaseWeaponFrameShotgun has no
    // range field; neither GunComponent nor ProjectileComponent has a Range member). Do not "correct" it to
    // the accelerator's 8 - that is a separate, deliberately design-shortened value.
    [SerializeField, Min(.1f)] float range = 8f;
    [SerializeField, Min(.1f)] float projectileSpeed = 12f;
    [SerializeField] Sprite glowSprite;
    [SerializeField] Sprite projectileSprite;
    [SerializeField] bool supportsTwoHandedUse;
    // Frontier's GunRequiresWield (base_shotgun.yml:37). A gun that declares it refuses to fire unless the
    // item is gripped two-handed; the double-barrel shotgun is such a gun, the PKA is not. This used to be
    // inferred from "has a ShotgunAmmo", which conflated the ammo model with the wield rule and gave the
    // caller no way to tell a legitimately empty trigger from an illegitimate one.
    [SerializeField] bool requiresWield;
    [SerializeField, Range(0f, 45f)] float oneHandedSpreadDegrees;
    [SerializeField, Range(0f, 45f)] float wieldedSpreadDegrees;
    [SerializeField] Sprite[] oneHandedLeftSprites;
    [SerializeField] Sprite[] oneHandedRightSprites;
    [SerializeField] Sprite[] wieldedLeftSprites;
    [SerializeField] Sprite[] wieldedRightSprites;
    [SerializeField] Sprite muzzleFlashSprite;
    [SerializeField] AudioClip fireSound;
    [SerializeField] private RangedWeaponSettings settings;

    float nextFireTime;
    public float Damage => settings?.damagePerProjectile ?? damage;
    public float FireCooldown => settings?.fireCooldown ?? fireCooldown;
    public float Range => range;
    public float ProjectileSpeed => settings?.projectileSpeed ?? projectileSpeed;
    public float Knockback => settings?.knockback ?? 0f;
    public int PelletCount => (settings as ShotgunSettings)?.projectileCount ?? ShotgunAmmo.PelletCount;
    public float PelletSpreadDegrees => (settings as ShotgunSettings)?.projectileSpread ?? ShotgunAmmo.PelletSpreadDegrees;
    public Sprite GlowSprite => glowSprite;
    public Sprite ProjectileSprite => projectileSprite;
    public bool SupportsTwoHandedUse => supportsTwoHandedUse;
    public bool RequiresWield => requiresWield;
    public float OneHandedSpreadDegrees => settings?.projectileSpread ?? oneHandedSpreadDegrees;
    public float WieldedSpreadDegrees => settings?.wieldedSpread ?? wieldedSpreadDegrees;
    public Sprite MuzzleFlashSprite => muzzleFlashSprite;
    public AudioClip FireSound => fireSound;
    public int ShotsFired { get; private set; }
    /// <summary>
    /// Trigger pulls refused because the gun requires a two-handed grip and had none. Observable, so the
    /// self-test can prove the refusal happened for the right reason and exactly once per pull.
    /// </summary>
    public int RefusalCount { get; private set; }
    public float LastRefusalTime { get; private set; }
    public Vector2 LastShotDirection { get; private set; }

    public Sprite HeldSprite(bool wielded, HandSystem.HandSlot hand, HeldDirection direction)
    {
        Sprite[] sprites = wielded
            ? hand == HandSystem.HandSlot.Left ? wieldedLeftSprites : wieldedRightSprites
            : hand == HandSystem.HandSlot.Left ? oneHandedLeftSprites : oneHandedRightSprites;
        int index = (int)direction;
        return sprites != null && index >= 0 && index < sprites.Length ? sprites[index] : null;
    }

    public bool HasHeldSprites(bool wielded, HandSystem.HandSlot hand)
    {
        var sprites = wielded
            ? hand == HandSystem.HandSlot.Left ? wieldedLeftSprites : wieldedRightSprites
            : hand == HandSystem.HandSlot.Left ? oneHandedLeftSprites : oneHandedRightSprites;
        return sprites != null && sprites.Length == 4
            && sprites[0] != null && sprites[1] != null && sprites[2] != null && sprites[3] != null;
    }

    public Vector2 ApplySpread(Vector2 direction, bool wielded)
    {
        if (direction.sqrMagnitude < .0001f) return Vector2.zero;
        direction.Normalize();
        float spread = wielded ? WieldedSpreadDegrees : OneHandedSpreadDegrees;
        return Quaternion.Euler(0f, 0f, Random.Range(-spread, spread)) * direction;
    }

    /// <summary>Why a trigger pull did or did not fire. Callers use this to give the right feedback.</summary>
    public enum FireOutcome
    {
        Fired,
        OnCooldown,
        /// <summary>The gun declares GunRequiresWield and is not gripped two-handed: nothing happened.</summary>
        NotWielded,
        /// <summary>Wielded and loaded, but the chamber was empty: the empty click already played.</summary>
        Empty,
        /// <summary>Invalid call (paused time, zero direction).</summary>
        Rejected,
    }

    public bool TryFire(Vector2 origin, Vector2 direction, Rigidbody2D owner, float damageMultiplier)
    {
        return TryFire(origin, direction, owner, damageMultiplier, false);
    }

    public bool TryFire(Vector2 origin, Vector2 direction, Rigidbody2D owner, float damageMultiplier, bool wielded)
    {
        return FireAttempt(origin, direction, owner, damageMultiplier, wielded) == FireOutcome.Fired;
    }

    /// <summary>
    /// The single firing entry point. Order matters and is asserted by the self-test:
    ///   1. pause / direction / cooldown gate - nothing is consumed and no feedback is produced;
    ///   2. the wield gate - a requiresWield gun that is not gripped two-handed is REFUSED before the
    ///      chamber is touched, so an unwielded trigger pull can never spend a shell, spawn a pellet,
    ///      play the gunshot or flash a muzzle. RefusalCount is the observable proof of that refusal
    ///      (Frontier: SharedWieldableSystem.OnShootAttempt cancels ShotAttemptedEvent, :84-99);
    ///   3. the chamber - an empty chamber plays empty.ogg and returns Empty;
    ///   4. the shot.
    /// </summary>
    public FireOutcome FireAttempt(Vector2 origin, Vector2 direction, Rigidbody2D owner, float damageMultiplier,
        bool wielded)
    {
        if (Time.timeScale == 0f || direction.sqrMagnitude < .0001f) return FireOutcome.Rejected;
        if (Time.time < nextFireTime) return FireOutcome.OnCooldown;
        // Active NF shotgun inherits GunRequiresWield, unlike the accelerator.
        if (requiresWield && !wielded)
        {
            RefusalCount++;
            LastRefusalTime = Time.time;
            return FireOutcome.NotWielded;
        }
        var shotgun = GetComponent<ShotgunAmmo>();
        if (shotgun != null && GameplaySettings.Debug?.unlimitedAmmunition != true &&
            !shotgun.TrySpend(origin)) return FireOutcome.Empty;
        direction = ApplySpread(direction, wielded);
        nextFireTime = Time.time + FireCooldown;
        LastShotDirection = direction;
        ShotsFired++;
        // Firing feedback, ported from Frontier's PKA: a 0.4 s muzzle flash at the muzzle plus the
        // kinetic_accel gunshot. Both are one-shot world objects because the held item's own
        // GameObject is inactive while carried.
        MuzzleFlashEffect.Spawn(muzzleFlashSprite, origin, direction);
        FiringSoundEffect.Play(fireSound, origin);
        var shotgunSettings = settings as ShotgunSettings;
        int count = shotgun != null ? Mathf.Max(1, shotgunSettings?.projectileCount ?? ShotgunAmmo.PelletCount) : 1;
        float pelletSpread = shotgunSettings?.projectileSpread ?? ShotgunAmmo.PelletSpreadDegrees;
        for (int i = 0; i < count; i++)
        {
            float angle = count == 1 ? 0f : Mathf.Lerp(-pelletSpread / 2f,
                pelletSpread / 2f, (float)i / (count - 1));
            Vector2 pelletDirection = Quaternion.Euler(0, 0, angle) * direction;
            KineticProjectile.Launch(origin, pelletDirection, owner, Damage * damageMultiplier, ProjectileSpeed, range,
                projectileSprite, knockback: settings?.knockback ?? 0f);
        }
        return FireOutcome.Fired;
    }
}
