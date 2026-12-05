using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Unity.VisualScripting;
using UnityEngine;
using UnityEngine.InputSystem;

public class UnarmedCombat : MonoBehaviour
{
    private Boolean attackDebounce = false;
    private UnarmedSettings Settings => GameplaySettings.Unarmed;
    private float AttackRange => Settings?.attackRange ?? attackRange;
    private float AttackDamage => Settings?.damage ?? attackDamage;
    private float AttackCooldown => Settings?.attackCooldown ?? attackCooldown;
    private float PunchKnockback => Settings?.knockback ?? punchKnockbackStrength;
    private float PunchStun => Settings?.stunDuration ?? punchKnockbackDuration;
    private float FullChargeTime => Settings?.chargeTime ?? chargeFullTime;
    private float ChargedMultiplier => Settings?.chargedDamageMultiplier ?? chargedDamageMultiplier;
    private float ShoveKnockback => Settings?.shoveKnockback ?? shoveStrength;
    private float ShoveStun => Settings?.shoveStunDuration ?? shoveDuration;
    private float ShoveRange => Settings?.shoveRange ?? AttackRange;

    [SerializeField] float attackRange;
    [SerializeField] float attackDamage;
    [SerializeField, Min(0f)] float punchKnockbackStrength = 0.5f;
    [SerializeField, Min(0f)] float punchKnockbackDuration = 0.12f;
    // NTExpedition charged punch (Dan-requested mechanic, not SS14 parity). Holding primary winds
    // up; releasing after minimumChargeTime scales damage and knockback up to the caps below.
    [Header("Charged punch")]
    [SerializeField, Min(0f)] float minimumChargeTime = 0.25f;
    [SerializeField, Min(.1f)] float chargeFullTime = 1f;
    [SerializeField, Min(1f)] float chargedDamageMultiplier = 2f;
    [SerializeField, Min(1f)] float chargedKnockbackMultiplier = 2.5f;
    // A charged punch is visibly a lunge, not just a bigger number: the sprite travels further and the
    // punch FX grows. Both scale from 0 (ordinary jab) to 1 (fully charged).
    [SerializeField, Min(0f)] float chargedLungeBonus = 0.18f;
    [SerializeField, Min(1f)] float chargedEffectScale = 1.6f;
    float chargeStartedAt;
    [SerializeField] float attackCooldown;
    [SerializeField] float shoveStrength;
    [SerializeField] float shoveDuration;
    [SerializeField] private AudioSource shoveAudio;
    [SerializeField] private AudioSource punchAudio;
    [SerializeField] private GameObject shoveFX;
    private Rigidbody2D protagBody;
    private PlayerMovement playerMovement;
    private ActionManager actionManager;
    private bool _isCharging = false;
    public bool IsCharging {get { return _isCharging;}}

    /// <summary>0 below the charge threshold, ramping to 1 at FullChargeTime.</summary>
    public float ChargeFraction01 => _isCharging ? ChargeFraction(Time.time - chargeStartedAt) : 0f;
    public float MinimumChargeTime => minimumChargeTime;
    public float ChargedDamageMultiplier => ChargedMultiplier;
    public float ChargedKnockbackMultiplier => chargedKnockbackMultiplier;
    public float CurrentAttackDamage => AttackDamage;
    public float CurrentPunchStun => PunchStun;
    public float CurrentAttackCooldown => AttackCooldown;
    public float CurrentShoveCooldown => Settings?.shoveCooldown ?? AttackCooldown;
    public float CurrentShoveRange => ShoveRange;
    public float CurrentShoveKnockback => ShoveKnockback;


    // AI-generated debug visualization only; mirrors the shove query.
    private Vector2 debugBoxCenter;
    private float debugBoxAngle;
    private Vector2 debugBoxSize;
    private float debugBoxUntil;

    void Start()
    {
        protagBody = GetComponent<Rigidbody2D>();
        playerMovement = GetComponent<PlayerMovement>();
        actionManager = GetComponent<ActionManager>();
    }

    // Update is called once per frame
    void Update()
    {
    }
    
    public bool ApplyInput(WeaponController.AttackType attackType, WeaponController.AttackPower attackContext,
        bool showShoveFx = true, float? shoveRangeOverride = null, float? shoveKnockbackOverride = null,
        float? shoveStunOverride = null, float? shoveCooldownOverride = null)
    {
        if(attackContext == WeaponController.AttackPower.CancelCharge)
            {
                _isCharging = false;
                Debug.Log("Charge canceled.");
                return false;
            }
        
        if(attackType == WeaponController.AttackType.PrimaryAttack)
        {
            if(attackContext == WeaponController.AttackPower.Quick)
            {
                _isCharging = false;
                if(attackDebounce) return false;
                Debug.Log("Quick Punch!");
                Punch();
                attackDebounce = true;
                StartCoroutine(Cooldown(AttackCooldown, true));
                return true;
            }
            if(attackContext == WeaponController.AttackPower.BeginCharge && !attackDebounce)
            {
                chargeStartedAt = Time.time;
                ChargeStartup(); 
            }
            if(attackContext == WeaponController.AttackPower.Charged)
            {
                bool wasCharging = _isCharging; 
                _isCharging = false; 
                if(!wasCharging || attackDebounce) return false;
                float fraction = ChargeFraction(Time.time - chargeStartedAt);
                Debug.Log($"Charged Punch! ({fraction:P0} charge)");
                Punch(Mathf.Lerp(1f, ChargedMultiplier, fraction),
                    Mathf.Lerp(1f, chargedKnockbackMultiplier, fraction), fraction);
                attackDebounce = true;
                StartCoroutine(Cooldown(AttackCooldown, true));
                return true;
            }
        
        }
        if(attackType == WeaponController.AttackType.SecondaryAttack && !attackDebounce)
        {
            Shove(showShoveFx, shoveRangeOverride, shoveKnockbackOverride, shoveStunOverride);
            attackDebounce = true;
            StartCoroutine(Cooldown(shoveCooldownOverride ?? Settings?.shoveCooldown ?? AttackCooldown, true));
            return true;
        }
        return false;
    }

    void ChargeStartup()
    {
        _isCharging = true;
        Debug.Log("Charging...");
    }

    // 0 = below the charge threshold (an ordinary strike), 1 = fully charged.
    float ChargeFraction(float heldSeconds)
    {
        if (heldSeconds < minimumChargeTime) return 0f;
        float span = Mathf.Max(.0001f, FullChargeTime - minimumChargeTime);
        return Mathf.Clamp01((heldSeconds - minimumChargeTime) / span);
    }

    void Punch(float damageScale = 1f, float knockbackScale = 1f, float chargeFraction = 0f)
    {
        Vector2 mouseScreen = actionManager.crosshairPosition; // reads pixel perfect position of mouse
        Vector3 mouseWorld = Camera.main.ScreenToWorldPoint(mouseScreen); // converts that to an actual point in realspace
        Vector2 toMouse = mouseWorld - transform.position; // constructs the vector from player to mouse
        Vector2 godHelpMe = new Vector2(transform.position.x, transform.position.y);
        Vector2 hitboxPosition = godHelpMe + toMouse.normalized * (AttackRange / 2);
        float angle = Mathf.Atan2(toMouse.y, toMouse.x) * Mathf.Rad2Deg;
        Collider2D[] allHit = Physics2D.OverlapBoxAll(hitboxPosition, new Vector2(AttackRange, 0.65f), angle);

        Quaternion hitboxRotation = Quaternion.Euler(0f, 0f, angle - 90f);
        GameObject effect = Instantiate(shoveFX, hitboxPosition, hitboxRotation);
        // The punch FX is the only visual a fist has, so it is also the charged tell: a fully charged punch
        // throws a visibly larger burst than a jab.
        if (chargeFraction > 0f)
            effect.transform.localScale = Vector3.one * Mathf.Lerp(1f, chargedEffectScale, chargeFraction);
        Destroy(effect, 0.3f);

        // AI-generated debug visualization only: show this shove box for one second.
        debugBoxCenter = hitboxPosition;
        debugBoxAngle = angle;
        debugBoxSize = new Vector2(AttackRange, 0.65f);
        debugBoxUntil = Time.time + 1f;
        // end of AI generated code

        Vector2 impulseVector = toMouse.normalized * ShoveKnockback;

        // A fist is a single-target jab. Collapse multi-collider entities, then select nearest
        // living Health body; instance id is a stable tie-breaker for this runtime's object model.
        Rigidbody2D targetBody = allHit
            .Where(hit => hit != null && hit.attachedRigidbody != null && hit.attachedRigidbody != protagBody)
            .Select(hit => hit.attachedRigidbody)
            .Distinct()
            .Where(body => { var h = body.GetComponent<Health>(); return h != null && h.CurrentHP > 0f; })
            .OrderBy(body => Vector2.SqrMagnitude((Vector2)body.worldCenterOfMass - (Vector2)transform.position))
            .ThenBy(body => body.GetHashCode())
            .FirstOrDefault();
        int damagedTargets = 0;
        if (targetBody != null && AttackDamage > 0f)
        {
            Health mobHealth = targetBody.GetComponent<Health>();
            MobMovement movement = targetBody.GetComponent<MobMovement>();
            if (movement != null)
                movement.OnKnockback(toMouse.normalized * PunchKnockback * knockbackScale, PunchStun,
                    interrupt: PunchStun > 0f);
            mobHealth.TakeDamage(AttackDamage * damageScale *
                (GetComponent<BuffStateController>()?.DamageMultiplier ?? 1f));
            damagedTargets = 1;
        }
        // The impact sound belongs to a connecting punch, not to any overlap: swinging at the player's own
        // body or at an indestructible prop used to play it for free.
        if(damagedTargets > 0 && punchAudio != null)
        {
            punchAudio.Play();
        }
        SpriteRenderer spriteChild = protagBody.GetComponentInChildren<SpriteRenderer>();
        Vector3 originVector = spriteChild.transform.localPosition;
        Vector3 impulseVector3 = new(impulseVector.x, impulseVector.y, 0f);
        // The same sprite translation the shove uses, extended by the charge so a wound-up punch travels
        // visibly further than a jab.
        float lunge = 0.3f + chargedLungeBonus * Mathf.Clamp01(chargeFraction);
        Vector3 destinationVector = spriteChild.transform.localPosition + impulseVector3.normalized * lunge;
        StartCoroutine(PlayShoveAnimation(originVector, destinationVector));
    }

    void Shove(bool showFx, float? rangeOverride = null, float? knockbackOverride = null, float? stunOverride = null)
    {
        float effectiveRange = rangeOverride ?? ShoveRange;
        float effectiveKnockback = knockbackOverride ?? ShoveKnockback;
        float effectiveStun = stunOverride ?? ShoveStun;

        Vector2 mouseScreen = actionManager.crosshairPosition; // reads pixel perfect position of mouse
        Vector3 mouseWorld = Camera.main.ScreenToWorldPoint(mouseScreen); // converts that to an actual point in realspace
        Vector2 toMouse = mouseWorld - transform.position; // constructs the vector from player to mouse
        Vector2 godHelpMe = new Vector2(transform.position.x, transform.position.y);
        Vector2 hitboxPosition = godHelpMe + toMouse.normalized * (effectiveRange / 2);
        float angle = Mathf.Atan2(toMouse.y, toMouse.x) * Mathf.Rad2Deg;
        Collider2D[] allHit = Physics2D.OverlapBoxAll(hitboxPosition, new Vector2(effectiveRange, 1), angle);

        if (showFx)
        {
            Quaternion hitboxRotation = Quaternion.Euler(0f, 0f, angle - 90f);
            GameObject effect = Instantiate(shoveFX, hitboxPosition, hitboxRotation);
            Destroy(effect, 0.3f);
        }

        // AI-generated debug visualization only: show this shove box for one second.
        debugBoxCenter = hitboxPosition;
        debugBoxAngle = angle;
        debugBoxSize = new Vector2(effectiveRange, 1);
        debugBoxUntil = Time.time + 1f;
        // end of AI generated code

        Vector2 impulseVector = toMouse.normalized * effectiveKnockback;

        // Unarmed shove is a single-target action: select the nearest rigidbody once even if
        // multiple colliders overlap it. Bat shove overrides range/knockback via BatSettings.
        Rigidbody2D shoveTarget = allHit
            .Where(hit => hit != null && hit.attachedRigidbody != null && hit.attachedRigidbody != protagBody)
            .Select(hit => hit.attachedRigidbody)
            .Distinct()
            .OrderBy(body => Vector2.SqrMagnitude((Vector2)body.worldCenterOfMass - (Vector2)transform.position))
            .ThenBy(body => body.GetHashCode())
            .FirstOrDefault();
        if (shoveTarget != null)
        {
            var movement = shoveTarget.GetComponent<MobMovement>();
            if (movement != null)
                movement.OnShove(impulseVector, effectiveStun);
            else
                shoveTarget.AddForce(impulseVector, ForceMode2D.Impulse);
            shoveAudio.Play();
        }
        SpriteRenderer spriteChild = protagBody.GetComponentInChildren<SpriteRenderer>();
        Vector3 originVector = spriteChild.transform.localPosition;
        Vector3 impulseVector3 = new(impulseVector.x, impulseVector.y, 0f);
        Vector3 destinationVector = spriteChild.transform.localPosition + impulseVector3.normalized * 0.3f;
        StartCoroutine(PlayShoveAnimation(originVector, destinationVector));
    }


    // TODO: probably abstract these out, these are basically functions that are meant to play
    // regardless of the weapon.
    IEnumerator Cooldown(float time, Boolean debounceTriggered)
    {
        yield return new WaitForSeconds(time);
        if(debounceTriggered == true)
        {
            attackDebounce = false;
        }
        
    }

    IEnumerator Cooldown(float time)
    {
        yield return new WaitForSeconds(time);
    }

    IEnumerator PlayShoveAnimation(Vector3 originVector, Vector3 destinationVector)
    {
        yield return StartCoroutine(AnimateMoveSprite(originVector, destinationVector));
        yield return StartCoroutine(AnimateMoveSprite(destinationVector, originVector));      
    }

    IEnumerator AnimateMoveSprite(Vector3 originVector, Vector3 destinationVector)
    {
        SpriteRenderer[] protagSprites = protagBody.GetComponentsInChildren<SpriteRenderer>();
        float elapsed = 0f; // state survives between Coroutine resumes
        float duration = 0.1f; // hard coded shove animation; will be the same for melee attacks in general
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float progress = elapsed / duration;
            foreach(SpriteRenderer sprite in protagSprites)
            {
                if (sprite != null)
                    sprite.transform.localPosition = Vector3.Lerp(originVector, destinationVector, progress);
            }
            yield return null; // resume loop on the next frame
        }
    }

    // ai generated code
    void OnDrawGizmos()
    {
        if (!Application.isPlaying || Time.time > debugBoxUntil) return;

        Matrix4x4 previousMatrix = Gizmos.matrix;
        Gizmos.color = Color.yellow;
        Gizmos.matrix = Matrix4x4.TRS(debugBoxCenter,
            Quaternion.Euler(0f, 0f, debugBoxAngle), Vector3.one);
        Gizmos.DrawWireCube(Vector3.zero, debugBoxSize);
        Gizmos.matrix = previousMatrix;
    }
    // end of ai generated code
}
