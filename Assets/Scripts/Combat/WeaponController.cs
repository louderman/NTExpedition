using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class WeaponController : MonoBehaviour
{
    private PlayerMovement playerMovement;
    private UnarmedCombat unarmedFallback;
    private HandSystem handSystem;
    private ActionManager actionManager;
    private Rigidbody2D playerBody;
    private bool weaponAttackDebounce;
    // One authoritative melee gate for primary and secondary actions on this controlled player.
    // It is held from charge start through release, then until the action's recovery expires.
    private float meleeActionReadyAt;
    private bool meleeActionPending;
    private bool canceledChargeUntilRelease;
    private bool weaponCharging;
    private float chargeStartedAt;
    private Coroutine swingCoroutine;
    private Coroutine batShoveCoroutine;
    private Coroutine lungeCoroutine;
    private GameObject activeWeaponVisual;
    private GameObject activeBatShoveVisual;
    private GameObject activeRangedVisual;
    private SpriteRenderer activeRangedPrimaryRenderer;
    private SpriteRenderer activeRangedGlowRenderer;
    private ItemComponent visualizedRangedItem;

    // NTExpedition charged melee (Dan-requested mechanic, not SS14 parity).
    // A held primary attack scales damage and knockback from 1x up to these caps over
    // chargeFullTime seconds; releasing before minimumChargeTime is an ordinary strike.
    //
    // minimumChargeTime must ALSO be declared on the input action, because SlowTapInteraction only reports
    // `performed` after its own required duration has elapsed:
    //   Assets/Settings/Input/InputSystem_Actions.inputactions → Primary Attack → "Tap,SlowTap(duration=0.25)"
    // Without that parameter the interaction falls back to InputSettings.defaultSlowTapTime (0.5 s), so the
    // threshold the code documents and the threshold the input actually enforces disagreed: a hold between
    // 0.25 s and 0.5 s was silently resolved as an ordinary strike. BaseballBatCombatTest asserts the two
    // numbers still match, because a silent mismatch is invisible in play.
    [Header("Charged melee")]
    [SerializeField, Min(0f)] private float minimumChargeTime = .25f;
    [SerializeField, Min(.1f)] private float chargeFullTime = 1f;
    [SerializeField, Min(1f)] private float chargedDamageMultiplier = 2f;
    [SerializeField, Min(1f)] private float chargedKnockbackMultiplier = 2.5f;
    [Tooltip("Player-sprite lunge distance used by melee swings (matches the shove convention).")]
    [SerializeField, Min(0f)] private float meleeLungeDistance = .3f;
    [Tooltip("Extra lunge distance at full charge, so a charged swing visibly reaches further.")]
    [SerializeField, Min(0f)] private float chargedLungeBonus = .25f;
    [Tooltip("Swing arc is scaled by this at full charge, so a charged swing covers more ground.")]
    [SerializeField, Min(0f)] private float chargedArcBonus = .3f;
    [SerializeField] private AudioSource meleeSwingAudio;

    private readonly List<SpriteRenderer> lungeRenderers = new List<SpriteRenderer>();
    private readonly List<Vector3> lungeOrigins = new List<Vector3>();
    private int lastHitSoundIndex;

    /// <summary>True while the melee primary button is being held through the charge window.</summary>
    public bool IsCharging => HasActiveMeleeWeapon ? weaponCharging : unarmedFallback != null && unarmedFallback.IsCharging;

    /// <summary>
    /// 0 = at/below the charge threshold (an ordinary strike), 1 = fully charged. This is the value
    /// every charged effect scales from, and it is what the ActorFlash gauge and the self-test read.
    /// </summary>
    public float ChargeFraction01 =>
        HasActiveMeleeWeapon
            ? (weaponCharging ? ChargeFraction(Time.time - chargeStartedAt) : 0f)
            : unarmedFallback != null ? unarmedFallback.ChargeFraction01 : 0f;

    /// <summary>Serialized charge threshold, exposed so tests and diagnostics can read the real value.</summary>
    public float MinimumChargeTime => minimumChargeTime;
    public float ChargeFullTime => ActiveWeaponDefinition?.MeleeSettings?.chargeTime ?? chargeFullTime;

    /// <summary>Swing clips actually started. Diagnostic counter for the executable self-test.</summary>
    public int SwingSoundsPlayed { get; private set; }
    /// <summary>Impact clips actually started. Diagnostic counter for the executable self-test.</summary>
    public int HitSoundsPlayed { get; private set; }
    /// <summary>How many melee swings have begun since load. Diagnostic counter.</summary>
    public int SwingsStarted { get; private set; }

    public enum AttackType {PrimaryAttack, SecondaryAttack};
    public enum AttackPower {Quick, BeginCharge, Charged, CancelCharge};
    public bool HasActiveMeleeWeapon => ActiveWeaponDefinition != null;
    public bool HasActiveRangedWeapon => ActiveRangedWeapon != null;
    public bool IsSwinging => swingCoroutine != null;
    public bool IsBatShoving => batShoveCoroutine != null;
    public Vector2 LastAttackDirection { get; private set; }
    ItemDefinition ActiveWeaponDefinition
    {
        get
        {
            if (handSystem == null) return null;
            var item = handSystem.HeldItem(handSystem.CurrentHandSlot);
            return item != null && item.Definition != null && item.Definition.IsMeleeWeapon ? item.Definition : null;
        }
    }
    ItemComponent ActiveItem => handSystem != null ? handSystem.HeldItem(handSystem.CurrentHandSlot) : null;
    RangedWeapon ActiveRangedWeapon
    {
        get
        {
            var item = ActiveItem;
            return item != null ? item.GetComponent<RangedWeapon>() : null;
        }
    }

    void Awake()
    {
        playerMovement = GetComponent<PlayerMovement>();
        unarmedFallback = GetComponent<UnarmedCombat>();
        handSystem = GetComponent<HandSystem>();
        actionManager = GetComponent<ActionManager>();
        playerBody = GetComponent<Rigidbody2D>();
        if (meleeSwingAudio == null)
        {
            meleeSwingAudio = GetComponent<AudioSource>();
            if (meleeSwingAudio == null) meleeSwingAudio = gameObject.AddComponent<AudioSource>();
            meleeSwingAudio.playOnAwake = false;
            meleeSwingAudio.spatialBlend = 0f;
        }
    }

    void OnEnable()
    {
        if (handSystem == null) handSystem = GetComponent<HandSystem>();
        if (handSystem != null)
        {
            handSystem.HandChanged += OnHandChanged;
            handSystem.HeldItemChanged += OnHeldItemChanged;
            handSystem.WieldChanged += OnWieldChanged;
        }
    }

    void OnDisable()
    {
        if (handSystem != null)
        {
            handSystem.HandChanged -= OnHandChanged;
            handSystem.HeldItemChanged -= OnHeldItemChanged;
            handSystem.WieldChanged -= OnWieldChanged;
        }
        CancelWeaponState();
        DestroyRangedVisual();
    }

    void LateUpdate()
    {
        RefreshRangedVisual();
        if (activeRangedVisual == null) return;
        var ranged = ActiveRangedWeapon;
        Vector2 direction = AimDirection();
        bool wielded = handSystem.IsTwoHandWielded(ActiveItem);
        var facing = HeldFacing(playerMovement != null && !playerMovement.combatMode
            ? playerMovement.FacingDirection
            : direction);
        bool hasHeldArt = ranged.HasHeldSprites(wielded, handSystem.CurrentHandSlot);
        if (hasHeldArt)
            UpdateHeldRangedVisual(ranged, wielded, facing);
        else
            UpdateFallbackRangedVisual(direction);
    }

    // SS14 parity: two-handing the active item is a hand state, not an attack, so it works outside combat
    // mode too (LateUpdate picks the wielded art either way). Returns true when this input belonged to the
    // wield system, so callers know not to fall through to another action.
    //
    // Kanban t_e3f9cbfe: the wield rule is now the ITEM's (ItemDefinition.TwoHanded), not the gun's, so a
    // two-handed melee item (the baseball bat) toggles through exactly this path. A refusal is reported by
    // HandSystem and turned into the same feedback a refused trigger pull produces.
    public bool TryToggleTwoHandWield()
    {
        var item = ActiveItem;
        if (handSystem == null || item == null || !handSystem.IsTwoHandWieldable(item)) return false;
        if (handSystem.IsTwoHandWielded(item))
        {
            handSystem.TryUnwield(item);
            return true;
        }
        var refusal = handSystem.TryWieldActiveItemWithReason(item);
        if (refusal == HandSystem.WieldRefusal.OffhandBusy) WieldFeedback.ShowOffhandBusy(item);
        return true;
    }

    public void Attack(AttackType attackType, AttackPower attackContext)
    {
        if (attackContext == AttackPower.CancelCharge)
        {
            if (weaponCharging || (unarmedFallback != null && unarmedFallback.IsCharging))
                canceledChargeUntilRelease = true;
            weaponCharging = false;
            meleeActionPending = false;
            unarmedFallback?.ApplyInput(attackType, attackContext);
            return;
        }

        // A cancellation (mode/UI/hand/weapon change) consumes the matching release. It must not
        // reinterpret that release as a fresh Quick attack on whatever weapon is now selected.
        if (attackType == AttackType.PrimaryAttack && canceledChargeUntilRelease)
        {
            // BeginCharge is a new physical press, not the release belonging to the canceled
            // charge. A mode/action-map cancellation can suppress the old release callback;
            // consume that stale guard here so the next press is not swallowed as well.
            if (attackContext == AttackPower.BeginCharge)
                canceledChargeUntilRelease = false;
            else
            {
                if (attackContext == AttackPower.Quick || attackContext == AttackPower.Charged)
                    canceledChargeUntilRelease = false;
                return;
            }
        }
        if (playerMovement == null || !playerMovement.combatMode || playerMovement.IsSwitchingMode) return;
        var ranged = ActiveRangedWeapon;
        if (ranged != null)
        {
            // Preserve gun fire/wield behavior. This gate governs melee and shove, not firearm cadence.
            if (attackType == AttackType.SecondaryAttack)
            {
                if (!TryToggleTwoHandWield()) unarmedFallback?.ApplyInput(attackType, attackContext);
                return;
            }
            if (attackContext == AttackPower.BeginCharge) return;
            Vector2 rangedDirection = AimDirection();
            float multiplier = GetComponent<BuffStateController>()?.DamageMultiplier ?? 1f;
            bool wielded = handSystem.IsTwoHandWielded(ActiveItem);
            var outcome = ranged.FireAttempt((Vector2)transform.position + rangedDirection * .65f,
                rangedDirection, playerBody, multiplier, wielded);
            if (outcome == RangedWeapon.FireOutcome.Fired)
                LastAttackDirection = ranged.LastShotDirection;
            else if (outcome == RangedWeapon.FireOutcome.NotWielded)
                ShowWieldRefusal(ActiveItem);
            return;
        }

        var weapon = ActiveWeaponDefinition;
        bool unarmed = weapon == null;
        if (attackType == AttackType.SecondaryAttack)
        {
            if (weaponCharging || (unarmedFallback != null && unarmedFallback.IsCharging)
                || meleeActionPending || Time.time < meleeActionReadyAt) return;
            // Close the same gate BEFORE invoking shove; callback order cannot let a primary through.
            meleeActionPending = true;
            var batSettings = weapon?.MeleeSettings as BatSettings;
            bool shoved = unarmedFallback != null
                && unarmedFallback.ApplyInput(
                    attackType,
                    attackContext,
                    showShoveFx: unarmed,
                    shoveRangeOverride: batSettings?.shoveRange,
                    shoveKnockbackOverride: batSettings?.shoveKnockback,
                    shoveStunOverride: batSettings?.shoveStunDuration,
                    shoveCooldownOverride: batSettings?.shoveCooldown);
            if (!shoved) { meleeActionPending = false; return; }
            float recovery = batSettings?.shoveCooldown ?? unarmedFallback.CurrentShoveCooldown;
            meleeActionReadyAt = Time.time + recovery;
            meleeActionPending = false;
            if (weapon != null)
            {
                weaponAttackDebounce = true;
                StartCoroutine(Cooldown(recovery));
                batShoveCoroutine = StartCoroutine(BatShove(weapon, AimDirection()));
            }
            return;
        }

        if (attackContext == AttackPower.BeginCharge)
        {
            if (meleeActionPending || Time.time < meleeActionReadyAt || weaponAttackDebounce) return;
            meleeActionPending = true;
            if (unarmed) unarmedFallback?.ApplyInput(attackType, attackContext);
            else { weaponCharging = true; chargeStartedAt = Time.time; }
            return;
        }

        float chargedFraction = 0f;
        if (attackContext == AttackPower.Charged)
        {
            if (!meleeActionPending) return;
            bool wasCharging = unarmed ? unarmedFallback != null && unarmedFallback.IsCharging : weaponCharging;
            weaponCharging = false;
            if (!wasCharging || weaponAttackDebounce) { meleeActionPending = false; return; }
            chargedFraction = unarmed ? unarmedFallback.ChargeFraction01 : ChargeFraction(Time.time - chargeStartedAt);
        }
        else if (attackContext == AttackPower.Quick)
        {
            if (!meleeActionPending) return;
            weaponCharging = false;
        }

        if (!meleeActionPending || Time.time < meleeActionReadyAt || weaponAttackDebounce) return;
        float recoveryTime = unarmed ? unarmedFallback.CurrentAttackCooldown : weapon.MeleeCooldown;
        if (unarmed)
        {
            bool hitAction = unarmedFallback != null && unarmedFallback.ApplyInput(attackType, attackContext);
            meleeActionPending = false;
            if (hitAction) meleeActionReadyAt = Time.time + recoveryTime;
            return;
        }
        Vector2 direction = AimDirection();
        weaponAttackDebounce = true;
        meleeActionReadyAt = Time.time + recoveryTime;
        meleeActionPending = false;
        float damageScale = Mathf.Lerp(1f, weapon.MeleeSettings?.chargedDamageMultiplier ?? chargedDamageMultiplier,
            chargedFraction);
        float knockbackScale = Mathf.Lerp(1f, chargedKnockbackMultiplier, chargedFraction);
        swingCoroutine = StartCoroutine(Swing(weapon, direction, damageScale, knockbackScale, chargedFraction));
        StartCoroutine(Cooldown(recoveryTime));
    }

    // 0 = below the charge threshold (an ordinary strike), 1 = fully charged.
    float ChargeFraction(float heldSeconds)
    {
        if (heldSeconds < minimumChargeTime) return 0f;
        float span = Mathf.Max(.0001f, ChargeFullTime - minimumChargeTime);
        return Mathf.Clamp01((heldSeconds - minimumChargeTime) / span);
    }

    public void SwapHands()
    {
        handSystem?.SwapHands();
    }

    Vector2 AimDirection()
    {
        if (Camera.main == null || actionManager == null) return Vector2.down;
        Vector3 screen = new(actionManager.crosshairPosition.x, actionManager.crosshairPosition.y,
            -Camera.main.transform.position.z);
        Vector2 direction = (Vector2)Camera.main.ScreenToWorldPoint(screen) - (Vector2)transform.position;
        return direction.sqrMagnitude > .0001f ? direction.normalized : Vector2.down;
    }

    RangedWeapon.HeldDirection HeldFacing(Vector2 direction)
    {
        if (Mathf.Abs(direction.x) > Mathf.Abs(direction.y))
            return direction.x >= 0f ? RangedWeapon.HeldDirection.East : RangedWeapon.HeldDirection.West;
        return direction.y >= 0f ? RangedWeapon.HeldDirection.North : RangedWeapon.HeldDirection.South;
    }

    void UpdateHeldRangedVisual(RangedWeapon ranged, bool wielded, RangedWeapon.HeldDirection facing)
    {
        activeRangedVisual.transform.localPosition = Vector3.zero;
        activeRangedVisual.transform.localRotation = Quaternion.identity;
        activeRangedPrimaryRenderer.sprite = ranged.HeldSprite(wielded, handSystem.CurrentHandSlot, facing);
        activeRangedPrimaryRenderer.sortingOrder = facing == RangedWeapon.HeldDirection.South ? 20 : 7;
        if (activeRangedGlowRenderer != null) activeRangedGlowRenderer.enabled = false;
    }

    void UpdateFallbackRangedVisual(Vector2 direction)
    {
        var item = ActiveItem;
        activeRangedPrimaryRenderer.sprite = item != null && item.Definition != null ? item.Definition.ItemIcon : null;
        if (activeRangedGlowRenderer != null) activeRangedGlowRenderer.enabled = true;
        float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        activeRangedVisual.transform.localPosition = direction * .48f;
        activeRangedVisual.transform.localRotation = Quaternion.Euler(0f, 0f, angle);
        foreach (var renderer in activeRangedVisual.GetComponentsInChildren<SpriteRenderer>())
            if (renderer.enabled) renderer.sortingOrder = direction.y < 0f ? 20 : 7;
    }

    IEnumerator Swing(ItemDefinition weapon, Vector2 direction, float damageScale, float knockbackScale,
        float chargeFraction)
    {
        LastAttackDirection = direction;
        CaptureLungeRenderers();
        SwingsStarted++;
        activeWeaponVisual = new GameObject("Active melee swing");
        activeWeaponVisual.transform.SetParent(transform, false);
        var renderer = activeWeaponVisual.AddComponent<SpriteRenderer>();
        renderer.sprite = weapon.ItemIcon;
        renderer.sortingOrder = direction.y < 0f ? 20 : 7;

        // Swing audio fires once, on the swing itself, hit or miss — Frontier plays SwingSound on every
        // melee attack (MeleeSoundSystem.PlaySwingSound), which is why a whiff is still audible. The clip
        // comes from the weapon definition, the same place Frontier keeps MeleeWeaponComponent.SwingSound.
        PlaySwingSound(weapon);
        if (lungeCoroutine != null) StopCoroutine(lungeCoroutine);
        lungeCoroutine = StartCoroutine(AnimatePlayerLunge(direction, weapon.MeleeSwingDuration, chargeFraction));

        // A charged swing is visibly wider: the arc grows with the charge, so the extra reach the damage
        // multiplier promises is actually on screen instead of only in the numbers.
        float arc = weapon.MeleeSwingArc * Mathf.Lerp(1f, 1f + chargedArcBonus, chargeFraction);
        float aimAngle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        float startAngle = aimAngle + arc * .5f;
        float endAngle = aimAngle - arc * .5f;
        float elapsed = 0f;
        bool hitApplied = false;
        while (elapsed < weapon.MeleeSwingDuration)
        {
            if (ActiveWeaponDefinition != weapon) break;
            elapsed += Time.deltaTime;
            float progress = Mathf.Clamp01(elapsed / weapon.MeleeSwingDuration);
            float angle = Mathf.Lerp(startAngle, endAngle, Mathf.SmoothStep(0f, 1f, progress));
            Vector2 radial = new(Mathf.Cos(angle * Mathf.Deg2Rad), Mathf.Sin(angle * Mathf.Deg2Rad));
            activeWeaponVisual.transform.localPosition = radial * .22f;
            activeWeaponVisual.transform.localRotation = Quaternion.Euler(0f, 0f, angle - weapon.MeleeSpriteAngle);
            renderer.sortingOrder = radial.y < 0f ? 20 : 7;
            if (!hitApplied && progress >= .45f)
            {
                // `hitApplied` is the exactly-once gate for the whole swing: the contact frame is crossed
                // exactly one time per swing, so a single swing can never queue a second damage batch.
                hitApplied = true;
                ApplyMeleeHit(weapon, direction, damageScale, knockbackScale);
            }
            yield return null;
        }
        if (activeWeaponVisual != null) Destroy(activeWeaponVisual);
        activeWeaponVisual = null;
        swingCoroutine = null;
    }

    // SwingSound is the weapon's own clip; if a definition has none (the unarmed path never reaches here),
    // fall back to the player's configured source so a silent bat cannot happen again by omission.
    void PlaySwingSound(ItemDefinition weapon)
    {
        var clip = weapon != null ? weapon.MeleeSwingSound : null;
        if (clip == null && meleeSwingAudio != null) clip = meleeSwingAudio.clip;
        if (clip == null) return;
        if (meleeSwingAudio == null) meleeSwingAudio = gameObject.AddComponent<AudioSource>();
        meleeSwingAudio.playOnAwake = false;
        meleeSwingAudio.spatialBlend = 0f;
        meleeSwingAudio.PlayOneShot(clip);
        SwingSoundsPlayed++;
    }

    IEnumerator BatShove(ItemDefinition weapon, Vector2 direction)
    {
        LastAttackDirection = direction;
        activeBatShoveVisual = new GameObject("Active bat shove");
        activeBatShoveVisual.transform.SetParent(transform, false);
        var renderer = activeBatShoveVisual.AddComponent<SpriteRenderer>();
        renderer.sprite = weapon.ItemIcon;
        renderer.sortingOrder = -1;

        float aimAngle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        Vector2 sideways = new(-direction.y, direction.x);
        Vector2 gripOffset = sideways * -.62f;
        activeBatShoveVisual.transform.localRotation = Quaternion.Euler(0f, 0f,
            aimAngle + 90f - weapon.MeleeSpriteAngle);

        float duration = Mathf.Max(.05f, weapon.MeleeSwingDuration);
        float elapsed = 0f;
        while (elapsed < duration)
        {
            if (ActiveWeaponDefinition != weapon) break;
            elapsed += Time.deltaTime;
            float progress = Mathf.Clamp01(elapsed / duration);
            float extension = 1f - Mathf.Abs(progress * 2f - 1f);
            extension = Mathf.SmoothStep(0f, 1f, extension);
            Vector2 position = gripOffset + direction * Mathf.Lerp(.1f, .65f, extension);
            activeBatShoveVisual.transform.localPosition = position;
            yield return null;
        }
        if (activeBatShoveVisual != null) Destroy(activeBatShoveVisual);
        activeBatShoveVisual = null;
        batShoveCoroutine = null;
    }

    // Moves the player's own sprites along the swing direction and back to their exact baseline,
    // mirroring UnarmedCombat's shove/punch lunge so a bat swing reads like a body movement.
    IEnumerator AnimatePlayerLunge(Vector2 direction, float swingDuration, float chargeFraction)
    {
        float leg = Mathf.Max(.04f, swingDuration * .45f);
        float distance = (meleeLungeDistance > 0f ? meleeLungeDistance : .3f)
            + chargedLungeBonus * chargeFraction;
        Vector3 offset = new Vector3(direction.x, direction.y, 0f).normalized * distance;
        yield return AnimateLungeStep(0f, 1f, leg, offset);
        yield return null;
        yield return AnimateLungeStep(1f, 0f, leg, offset);
        RestoreLungeOrigins();
        lungeCoroutine = null;
    }

    IEnumerator AnimateLungeStep(float from, float to, float duration, Vector3 offset)
    {
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / duration));
            float k = Mathf.Lerp(from, to, t);
            for (int i = 0; i < lungeRenderers.Count; i++)
            {
                var sprite = lungeRenderers[i];
                if (sprite != null) sprite.transform.localPosition = lungeOrigins[i] + offset * k;
            }
            yield return null;
        }
    }

    void CaptureLungeRenderers()
    {
        RestoreLungeOrigins();
        lungeRenderers.Clear();
        lungeOrigins.Clear();
        foreach (var sprite in GetComponentsInChildren<SpriteRenderer>())
        {
            if (sprite == null) continue;
            lungeRenderers.Add(sprite);
            lungeOrigins.Add(sprite.transform.localPosition);
        }
    }

    void RestoreLungeOrigins()
    {
        for (int i = 0; i < lungeRenderers.Count; i++)
            if (lungeRenderers[i] != null) lungeRenderers[i].transform.localPosition = lungeOrigins[i];
    }

    void ClearLunge()
    {
        if (lungeCoroutine != null) StopCoroutine(lungeCoroutine);
        lungeCoroutine = null;
        RestoreLungeOrigins();
        lungeRenderers.Clear();
        lungeOrigins.Clear();
    }

    void ApplyMeleeHit(ItemDefinition weapon, Vector2 direction, float damageScale, float knockbackScale)
    {
        float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        // Bat sweep: circular reach plus the authored swing arc. This is intentionally not a
        // narrow oriented box, so a broad swing can connect with several targets at once.
        var hits = Physics2D.OverlapCircleAll(transform.position, weapon.MeleeRange);
        var forward = direction.normalized;
        var candidates = new HashSet<Rigidbody2D>();
        // One body, one damage application. OverlapBoxAll returns EVERY collider on a body, so a target
        // carrying a BoxCollider2D plus a CircleCollider2D arrives twice; this set is what makes a single
        // swing deal exactly one hit to it. A body that took no damage never enters the set, so a shared
        // collider cannot suppress a real hit either.
        float buff = GetComponent<BuffStateController>()?.DamageMultiplier ?? 1f;
        // Frontier's IncreaseDamageOnWield (baseball_bat.yml:19-23) has no Unity hook, so it lives on the
        // definition and is applied HERE, only while this exact item is gripped two-handed. That makes the
        // bat's wield rule worth something in play as well as in the HUD.
        float wieldBonus = handSystem != null && handSystem.IsTwoHandWielded(
            handSystem.HeldItem(handSystem.CurrentHandSlot)) ? weapon.WieldedDamageBonus : 0f;
        float damage = (weapon.MeleeDamage + wieldBonus) * damageScale * buff;
        int damagedCount = 0;
        foreach (var hit in hits)
        {
            var body = hit != null ? hit.attachedRigidbody : null;
            if (body == null || body == playerBody || !candidates.Add(body)) continue;
            var health = body.GetComponent<Health>();
            if (health == null || health.CurrentHP <= 0f) continue;
            Vector2 toTarget = (Vector2)body.worldCenterOfMass - (Vector2)transform.position;
            if (toTarget.sqrMagnitude > weapon.MeleeRange * weapon.MeleeRange
                || Vector2.Angle(forward, toTarget) > weapon.MeleeSwingArc * .5f) continue;
            var movement = body.GetComponent<MobMovement>();
            if (movement != null) movement.OnKnockback(direction * weapon.MeleeKnockback * knockbackScale,
                weapon.MeleeSettings?.stunDuration ?? .12f);
            health.TakeDamage(damage);
            damagedCount++;
        }
        // Impact audio: Frontier plays MeleeWeaponComponent.soundHit once per damaged target (MetalThud for
        // the baseball bat), so a whiff stays silent while a connecting swing thuds exactly once.
        if (damagedCount > 0) PlayHitSound(weapon, damagedCount);
    }

    // One impact per swing, not per collider: overlapping targets would otherwise stack the same clip on
    // itself. The clip is picked from the weapon's own set, matching the MetalThud sound collection.
    void PlayHitSound(ItemDefinition weapon, int targetCount)
    {
        var clips = weapon != null ? weapon.MeleeHitSounds : null;
        if (clips == null || clips.Length == 0) return;
        AudioClip clip = null;
        for (int i = 0; i < clips.Length; i++)
        {
            var candidate = clips[(i + lastHitSoundIndex) % clips.Length];
            if (candidate == null) continue;
            clip = candidate;
            lastHitSoundIndex = (lastHitSoundIndex + 1) % clips.Length;
            break;
        }
        if (clip == null) return;
        if (meleeSwingAudio == null) meleeSwingAudio = gameObject.AddComponent<AudioSource>();
        meleeSwingAudio.playOnAwake = false;
        meleeSwingAudio.spatialBlend = 0f;
        // Quietly louder for a multi-target swing, capped so a crowd cannot spike the mix.
        meleeSwingAudio.PlayOneShot(clip, Mathf.Min(1f, .8f + .1f * (targetCount - 1)));
        HitSoundsPlayed++;
    }

    IEnumerator Cooldown(float duration)
    {
        yield return new WaitForSeconds(duration);
        weaponAttackDebounce = false;
    }

    /// <summary>
    /// The one refusal path: an action that needs a two-handed grip was attempted without it. Frontier
    /// cancels the shot and popups "THIS ITEM must be wielded!" (SharedWieldableSystem.cs:84-99); this is the
    /// Unity adaptation - no damage, no shell spent, no gunshot, and one shared line of feedback.
    /// </summary>
    void ShowWieldRefusal(ItemComponent item) => WieldFeedback.ShowWieldRefusal(item);

    void RefreshRangedVisual()
    {
        var item = ActiveItem;
        var ranged = item != null ? item.GetComponent<RangedWeapon>() : null;
        if (item == visualizedRangedItem && (ranged == null) == (activeRangedVisual == null)) return;
        DestroyRangedVisual();
        if (item == null || ranged == null || item.Definition == null || item.Definition.ItemIcon == null) return;

        visualizedRangedItem = item;
        activeRangedVisual = new GameObject("Held ranged weapon");
        activeRangedVisual.transform.SetParent(transform, false);
        activeRangedPrimaryRenderer = activeRangedVisual.AddComponent<SpriteRenderer>();
        activeRangedPrimaryRenderer.sprite = item.Definition.ItemIcon;
        if (ranged.GlowSprite != null)
        {
            var glow = new GameObject("Unshaded detail");
            glow.transform.SetParent(activeRangedVisual.transform, false);
            activeRangedGlowRenderer = glow.AddComponent<SpriteRenderer>();
            activeRangedGlowRenderer.sprite = ranged.GlowSprite;
        }
    }

    void DestroyRangedVisual()
    {
        if (activeRangedVisual != null) Destroy(activeRangedVisual);
        activeRangedVisual = null;
        activeRangedPrimaryRenderer = null;
        activeRangedGlowRenderer = null;
        visualizedRangedItem = null;
    }

    void OnHandChanged(HandSystem.HandSlot hand) { CancelWeaponState(); RefreshRangedVisual(); }
    void OnHeldItemChanged(HandSystem.HandSlot hand, ItemComponent item)
    {
        if (hand == handSystem.CurrentHandSlot) { CancelWeaponState(); RefreshRangedVisual(); }
    }
    void OnWieldChanged(ItemComponent item, bool wielded)
    {
        if (item == ActiveItem) RefreshRangedVisual();
    }

    void CancelWeaponState()
    {
        bool wasCharging = weaponCharging || (unarmedFallback != null && unarmedFallback.IsCharging);
        if (wasCharging)
        {
            canceledChargeUntilRelease = true;
            unarmedFallback?.ApplyInput(AttackType.PrimaryAttack, AttackPower.CancelCharge);
        }
        weaponCharging = false;
        meleeActionPending = false;
        if (swingCoroutine != null) StopCoroutine(swingCoroutine);
        if (batShoveCoroutine != null) StopCoroutine(batShoveCoroutine);
        swingCoroutine = null;
        batShoveCoroutine = null;
        if (activeWeaponVisual != null) Destroy(activeWeaponVisual);
        activeWeaponVisual = null;
        if (activeBatShoveVisual != null) Destroy(activeBatShoveVisual);
        activeBatShoveVisual = null;
        ClearLunge();
    }
}
