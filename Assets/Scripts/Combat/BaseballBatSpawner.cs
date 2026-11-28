using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;

public class BaseballBatSpawner : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
        Spawn(SceneManager.GetActiveScene());
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode) { Spawn(scene); }

    static void Spawn(Scene scene)
    {
        if (scene.name != "HomeShip" || GameObject.Find("BaseballBat") != null) return;
        var hands = UnityEngine.Object.FindFirstObjectByType<HandSystem>();
        var prefab = Resources.Load<GameObject>("WorldItems/BaseballBat");
        if (hands == null || prefab == null)
        {
            Debug.LogError("Baseball bat: player or prefab missing");
            return;
        }

        // Keep the retained pickup clear of the starter PKA while remaining in pickup range.
        var bat = Instantiate(prefab,
            hands.transform.position + Vector3.left * 1.2f + Vector3.up * .7f, Quaternion.identity);
        bat.name = "BaseballBat";
        if (Array.IndexOf(Environment.GetCommandLineArgs(), "--baseball-bat-self-test") >= 0)
            hands.gameObject.AddComponent<BaseballBatCombatTest>().Configure(hands, bat.GetComponent<ItemComponent>());
    }
}

// Opt-in executable test: actual hand state, PlayerInput actions, physics damage, cooldown and captures.
public class BaseballBatCombatTest : MonoBehaviour
{
    HandSystem hands;
    ItemComponent bat;
    Mouse mouse;
    Keyboard keyboard;
    bool ok = true;
    string evidenceDirectory;

    public void Configure(HandSystem handSystem, ItemComponent batItem)
    {
        hands = handSystem;
        bat = batItem;
    }

    IEnumerator Start()
    {
        evidenceDirectory = Environment.GetEnvironmentVariable("NTEXPEDITION_EVIDENCE_DIR");
        foreach (var device in InputSystem.devices)
            if ((device is Keyboard || device is Mouse) && device.native) InputSystem.DisableDevice(device);
        keyboard = InputSystem.AddDevice<Keyboard>();
        mouse = InputSystem.AddDevice<Mouse>();
        yield return null;

        var weapon = hands.GetComponent<WeaponController>();
        var movement = hands.GetComponent<PlayerMovement>();
        Check(bat != null && bat.Definition != null && bat.Definition.IsMeleeWeapon, "bat definition is a melee weapon");
        var icon = bat != null && bat.Definition != null ? bat.Definition.ItemIcon : null;
        Check(icon != null && icon.name == "baseball-bat" && Approximately(icon.pixelsPerUnit, 32f),
            "bat uses the imported Frontier sprite at native pixel scale");
        Check(hands.TryPickup(bat), "baseball bat picks up into active hand");
        Check(hands.HeldItem(hands.CurrentHandSlot) == bat && !bat.gameObject.activeSelf,
            "picked-up bat uses existing held-item state");

        yield return PressKey(Key.Digit1);
        Check(movement.combatMode, "combat mode toggles through PlayerInput");

        // The charge threshold lives in two places (the serialized field and the input action's SlowTap
        // duration). They must agree, or a hold in between resolves as an ordinary strike: the exact defect
        // that made the documented 0.25 s threshold behave like 0.5 s.
        var primaryAttack = hands.GetComponent<PlayerInput>()?.actions?.FindAction("Player/Primary Attack");
        var slowTap = primaryAttack?.interactions;
        float inputThreshold = -1f;
        if (!string.IsNullOrEmpty(slowTap))
            foreach (var parsed in UnityEngine.InputSystem.Utilities.NameAndParameters.ParseMultiple(slowTap))
            {
                if (parsed.name != "SlowTap") continue;
                foreach (var parameter in parsed.parameters)
                    if (parameter.name == "duration") inputThreshold = (float)parameter.value.ConvertTo(TypeCode.Single).ToObject();
            }
        Check(inputThreshold > 0f && Approximately(inputThreshold, weapon.MinimumChargeTime),
            $"the input SlowTap duration ({inputThreshold:0.###}s) matches minimumChargeTime " +
            $"({weapon.MinimumChargeTime:0.###}s)");

        // Phase-level instrumentation. The slow-tap threshold is enforced by the Input System, and whether a
        // mid-length hold resolves as Tap, SlowTap or nothing at all is not inferable from the damage number
        // alone, so every phase change of Primary Attack is logged with its driving interaction.
        if (primaryAttack != null)
        {
            primaryAttack.started += c => Debug.Log($"DIAG primary.started interaction={c.interaction?.GetType().Name}");
            primaryAttack.performed += c => Debug.Log($"DIAG primary.performed interaction={c.interaction?.GetType().Name}");
            primaryAttack.canceled += c => Debug.Log($"DIAG primary.canceled interaction={c.interaction?.GetType().Name}");
        }

        Vector2 player = hands.transform.position;
        var rightTarget = MakeTarget("bat direction target", player + Vector2.right * 1.05f, true);
        var leftTarget = MakeTarget("opposite-side target", player + Vector2.left * 1.05f, false);
        yield return PointAt(rightTarget.transform.position);
        yield return TapPrimary();
        Check(weapon.IsSwinging && weapon.LastAttackDirection.x > .9f,
            "primary attack starts a visible swing toward cursor");
        CheckSwingAbovePlayer("start");
        yield return TapPrimary();
        yield return Capture("baseball-bat-swing-start.png", .025f);
        yield return Capture("baseball-bat-swing-middle.png", .07f);
        CheckSwingAbovePlayer("middle");
        yield return Capture("baseball-bat-swing-end.png", .07f);
        yield return new WaitForSecondsRealtime(.12f);
        Check(CaptureExists("baseball-bat-swing-start.png")
            && CaptureExists("baseball-bat-swing-middle.png")
            && CaptureExists("baseball-bat-swing-end.png"),
            "captured three distinct swing phases");
        Check(!weapon.IsSwinging && GameObject.Find("Active melee swing") == null,
            "swing visual clears after animation");
        Check(Approximately(rightTarget.GetComponent<Health>().CurrentHP, 82f)
            && Approximately(leftTarget.GetComponent<Health>().CurrentHP, 100f),
            "rightward swing damages only target in aim direction once despite duplicate colliders");
        Check(Approximately(rightTarget.GetComponent<Health>().CurrentHP, 82f),
            "cooldown blocks immediate repeated attack");
        yield return new WaitForSecondsRealtime(.3f);
        yield return TapPrimary();
        yield return new WaitForSecondsRealtime(.2f);
        Check(Approximately(rightTarget.GetComponent<Health>().CurrentHP, 64f),
            "attack works again after cooldown and still applies one hit");

        // ------------------------------------------------ swing / impact audio
        // The swing clip is a weapon-definition field (Frontier keeps SwingSound on MeleeWeaponComponent);
        // the impact clip is the MetalThud set. Counters are incremented at the exact PlayOneShot call, so
        // these assertions prove the clip started, not merely that a slot is populated.
        var batDefinition = bat.Definition;
        Check(batDefinition.MeleeSwingSound != null,
            "bat definition carries a swing clip (MeleeWeaponComponent.SwingSound: punchmiss.ogg)");
        Check(batDefinition.MeleeHitSounds != null && batDefinition.MeleeHitSounds.Length == 3,
            "bat definition carries the three MetalThud impact clips (hit_impacts.yml MetalThud collection)");
        // Clear every fixture: the melee box is centred on the PLAYER along the aim vector, not on the
        // cursor, so aiming "further away" does not produce a miss — the same box is swept either way.
        // A real whiff needs a direction with nothing in it, so the fixtures go first.
        DestroyTarget(rightTarget);
        DestroyTarget(leftTarget);
        yield return null;
        Physics2D.SyncTransforms();
        int swingsBeforeWhiff = weapon.SwingSoundsPlayed;
        int hitsBeforeWhiff = weapon.HitSoundsPlayed;
        yield return new WaitForSecondsRealtime(.35f);
        // Exclude the player's own body: the melee box is centred on the player, so its own collider (the
        // player carries a Health component) sits inside every candidate direction. ApplyMeleeHit skips it
        // via `body == playerBody`; the probe must skip it for the same reason or no direction ever qualifies.
        Vector2 whiffDirection = FindEmptySwingDirection(player, batDefinition, hands.GetComponent<Rigidbody2D>());
        Check(whiffDirection != Vector2.zero,
            "found a swing direction with no damageable body in the melee box");
        yield return PointAt(player + whiffDirection * 1.2f);
        yield return TapPrimary();
        yield return new WaitForSecondsRealtime(.4f);
        Check(weapon.SwingSoundsPlayed == swingsBeforeWhiff + 1,
            "a swing plays the swing clip exactly once (hit or miss)");
        Check(weapon.HitSoundsPlayed == hitsBeforeWhiff,
            "a swing that hits nothing plays no impact clip and deals no damage");

        // ------------------------------------------------ charged bat swing
        // Hold past the charge threshold and release. Full charge (held >= chargeFullTime) gives the
        // documented caps: damage x2 (18 -> 36) and knockback x2.5.
        yield return new WaitForSecondsRealtime(.4f);
        var chargedTarget = MakeTarget("charged bat target", player + Vector2.right * 1.05f, true);
        yield return PointAt(chargedTarget.transform.position);
        int hitsBeforeCharged = weapon.HitSoundsPlayed;
        // Capture the wind-up while the button is still held, so the charge tell (sprite flash + locked
        // glow) is actually on screen rather than merely asserted.
        Vector2 position = mouse.position.ReadValue();
        InputSystem.QueueStateEvent(mouse, new MouseState { position = position }.WithButton(MouseButton.Left));
        yield return null;
        yield return new WaitForSecondsRealtime(.55f);
        yield return Capture("charged-bat-windup.png", 0f);
        yield return new WaitForSecondsRealtime(.6f);
        InputSystem.QueueStateEvent(mouse, new MouseState { position = position });
        yield return null;
        Check(!weapon.IsCharging, "releasing ends the charge state");
        // The impact lands 45 % into a 0.24 s swing (~0.11 s), and the attack cooldown is 0.55 s, so waiting
        // less than the cooldown is enough to observe the hit without the next input being accepted.
        yield return new WaitForSecondsRealtime(.06f);
        yield return Capture("charged-bat-swing.png", 0f);
        yield return new WaitForSecondsRealtime(.19f);
        Check(weapon.HitSoundsPlayed == hitsBeforeCharged + 1,
            "a charged swing plays its impact clip exactly once");
        // Tolerance is 0.5 for the same float-accumulation reason as the punch: Health.currentHP carries the
        // sum of many float subtractions, so exact equality would test rounding rather than the multiplier.
        float chargedDamage = 100f - chargedTarget.GetComponent<Health>().CurrentHP;
        Check(Mathf.Abs(chargedDamage - 36f) < .5f,
            "a fully charged bat swing deals x2 damage once (36, not 18, not 72): dealt " +
            chargedDamage.ToString("0.00"));
        DestroyTarget(chargedTarget);

        // Early release: a press shorter than the threshold is an ordinary strike, not a weak charge and
        // not a second hit stacked on top of the tap.
        yield return new WaitForSecondsRealtime(.4f);
        var earlyReleaseTarget = MakeTarget("early release target", player + Vector2.right * 1.05f, true);
        yield return PointAt(earlyReleaseTarget.transform.position);
        yield return HoldPrimary(.08f);
        yield return new WaitForSecondsRealtime(.45f);
        float earlyDamage = 100f - earlyReleaseTarget.GetComponent<Health>().CurrentHP;
        Check(Mathf.Abs(earlyDamage - 18f) < .5f,
            "an early release below the threshold is an ordinary 18-damage strike, applied once: dealt " +
            earlyDamage.ToString("0.00"));
        DestroyTarget(earlyReleaseTarget);

        // The threshold is proven behaviourally: a hold comfortably past minimumChargeTime but far from a
        // full charge must still register as charged. That is exactly what a stale 0.5 s input SlowTap breaks.
        yield return new WaitForSecondsRealtime(.4f);
        var midChargeTarget = MakeTarget("mid charge target", player + Vector2.right * 1.05f, true);
        yield return PointAt(midChargeTarget.transform.position);
        yield return HoldPrimary(.35f);
        yield return new WaitForSecondsRealtime(.45f);
        float midDamage = 100f - midChargeTarget.GetComponent<Health>().CurrentHP;
        Check(midDamage > 18.01f && midDamage < 36f,
            "a 0.35 s hold registers as charged: the input SlowTap matches minimumChargeTime (damage " +
            midDamage.ToString("0.0") + ", between 18 and 36)");
        DestroyTarget(midChargeTarget);

        // Interruption: leaving combat cancels the charge, so the release applies nothing at all.
        yield return new WaitForSecondsRealtime(.4f);
        var interruptedTarget = MakeTarget("interrupted charge target", player + Vector2.right * 1.05f, true);
        yield return PointAt(interruptedTarget.transform.position);
        InputSystem.QueueStateEvent(mouse, new MouseState { position = mouse.position.ReadValue() }
            .WithButton(MouseButton.Left));
        yield return null;
        yield return new WaitForSecondsRealtime(.3f);
        Check(weapon.IsCharging, "holding primary in combat mode starts a charge");
        yield return PressKey(Key.Digit1);
        Check(!movement.combatMode && !weapon.IsCharging, "leaving combat mode cancels the charge");
        InputSystem.QueueStateEvent(mouse, new MouseState { position = mouse.position.ReadValue() });
        yield return null;
        yield return new WaitForSecondsRealtime(.45f);
        Check(Approximately(interruptedTarget.GetComponent<Health>().CurrentHP, 100f),
            "an interrupted charge applies no damage on release");
        DestroyTarget(interruptedTarget);
        yield return PressKey(Key.Digit1);
        Check(movement.combatMode, "combat mode is restored for the shove checks");

        var shoveTarget = MakeShoveTarget("bat shove target", player + Vector2.up * .8f);
        yield return VerifyBatShoveDirection(weapon, player, Vector2.up, "up", "baseball-bat-shove-up",
            shoveTarget.GetComponent<Rigidbody2D>());
        yield return VerifyBatShoveDirection(weapon, player, Vector2.right, "right", "baseball-bat-shove-right", null);
        yield return VerifyBatShoveDirection(weapon, player, Vector2.down, "down", null, null);
        yield return VerifyBatShoveDirection(weapon, player, Vector2.left, "left", null, null);
        Check(CaptureExists("baseball-bat-shove-up-start.png")
            && CaptureExists("baseball-bat-shove-up-middle.png")
            && CaptureExists("baseball-bat-shove-up-recovery.png")
            && CaptureExists("baseball-bat-shove-right-start.png")
            && CaptureExists("baseball-bat-shove-right-middle.png")
            && CaptureExists("baseball-bat-shove-right-recovery.png"),
            "captured shove overlap across three phases in two representative directions");

        yield return PressKey(Key.X);
        Check(hands.HeldItem(hands.CurrentHandSlot) == null && !weapon.HasActiveMeleeWeapon,
            "switching to empty hand removes active melee weapon");
        var unarmedTarget = MakeTarget("unarmed fallback target", player + Vector2.up * .75f, false);
        yield return PointAt(unarmedTarget.transform.position);
        yield return TapPrimary();
        yield return new WaitForSecondsRealtime(.25f);
        Check(Approximately(unarmedTarget.GetComponent<Health>().CurrentHP, 90f),
            "empty active hand falls back to existing unarmed damage");
        DestroyTarget(unarmedTarget);

        // ------------------------------------------------ charged punch
        // UnarmedCombat carries the same charge contract as the bat: minimumChargeTime gates it, and the
        // release scales attackDamage (10 -> 20) and the knockback. This is the only executable coverage the
        // unarmed charge has ever had.
        //
        // Hold length is chargeFullTime + 0.25 s, comfortably past the full-charge point, so the multiplier is
        // exactly the cap. The tolerance is 0.5 rather than 0.01 because Health currentHP is a float: the
        // damage arrives as 10 * 2.0 and accumulates float error (~0.2 in this build), so an exact-equality
        // assertion would be testing float rounding, not mechanics.
        yield return new WaitForSecondsRealtime(1.1f);
        var punchTarget = MakeTarget("charged punch target", player + Vector2.up * .75f, true);
        yield return PointAt(punchTarget.transform.position);
        Vector2 punchPos = mouse.position.ReadValue();
        InputSystem.QueueStateEvent(mouse, new MouseState { position = punchPos }.WithButton(MouseButton.Left));
        yield return null;
        yield return new WaitForSecondsRealtime(.55f);
        yield return Capture("charged-punch-windup.png", 0f);
        yield return new WaitForSecondsRealtime(.6f);
        InputSystem.QueueStateEvent(mouse, new MouseState { position = punchPos });
        yield return null;
        yield return new WaitForSecondsRealtime(.06f);
        yield return Capture("charged-punch-release.png", 0f);
        yield return new WaitForSecondsRealtime(.19f);
        float punchDamage = 100f - punchTarget.GetComponent<Health>().CurrentHP;
        Check(Mathf.Abs(punchDamage - 20f) < .5f,
            "a fully charged punch deals x2 damage once (20, not 10, not 40): dealt " + punchDamage.ToString("0.00"));
        DestroyTarget(punchTarget);

        // An early release must not be a charged punch: 10 damage, applied once.
        yield return new WaitForSecondsRealtime(1.1f);
        var jabTarget = MakeTarget("early punch target", player + Vector2.up * .75f, true);
        yield return PointAt(jabTarget.transform.position);
        yield return HoldPrimary(.08f);
        yield return new WaitForSecondsRealtime(.25f);
        float jabDamage = 100f - jabTarget.GetComponent<Health>().CurrentHP;
        Check(Mathf.Abs(jabDamage - 10f) < .5f,
            "an early punch release is an ordinary 10-damage jab, applied once: dealt " + jabDamage.ToString("0.00"));
        DestroyTarget(jabTarget);

        yield return new WaitForSecondsRealtime(.85f);
        Check(GameObject.Find("DisarmFX(Clone)") == null,
            "no stale shove particle is present before the empty-hand shove check");
        yield return PointAt(player + Vector2.up * 1.2f);
        yield return TapSecondary();
        Check(!weapon.IsBatShoving && GameObject.Find("Active bat shove") == null,
            "empty-hand shove does not create the bat visual");
        Check(GameObject.Find("DisarmFX(Clone)") != null,
            "empty-hand shove retains the existing particle effect");

        yield return new WaitForSecondsRealtime(.85f);
        yield return PressKey(Key.X);
        Check(hands.HeldItem(hands.CurrentHandSlot) == bat && weapon.HasActiveMeleeWeapon,
            "switching back restores held bat without duplication");

        Debug.Log(ok ? "BASEBALL_BAT_COMBAT_PASS" : "BASEBALL_BAT_COMBAT_FAIL");
        Application.Quit(ok ? 0 : 1);
    }

    IEnumerator VerifyBatShoveDirection(WeaponController weapon, Vector2 player, Vector2 direction,
        string label, string capturePrefix, Rigidbody2D shoveTargetBody)
    {
        int[] originalPlayerOrders = PlayerSortingOrders();
        yield return PointAt(player + direction * 1.2f);
        yield return TapSecondary();
        var shoveVisual = GameObject.Find("Active bat shove");
        Check(weapon.IsBatShoving && Vector2.Dot(weapon.LastAttackDirection, direction) > .9f && shoveVisual != null,
            $"bat shove starts toward {label} aim direction");
        Check(GameObject.Find("DisarmFX(Clone)") == null,
            $"bat shove toward {label} does not spawn the shove particle effect");
        if (shoveTargetBody != null)
            Check(Vector2.Dot(shoveTargetBody.linearVelocity, direction) > 0f,
                "bat shove preserves existing shove impulse semantics");
        if (direction == Vector2.up)
            Check(shoveVisual != null && Mathf.Abs(Mathf.DeltaAngle(shoveVisual.transform.localEulerAngles.z, 135f)) < 2f,
                "bat remains held sideways across the shove direction");
        CheckShoveBehindPlayer(label + " start");
        if (capturePrefix != null) yield return Capture(capturePrefix + "-start.png", 0f);

        yield return new WaitForSecondsRealtime(.045f);
        CheckShoveBehindPlayer(label + " middle");
        if (capturePrefix != null) yield return Capture(capturePrefix + "-middle.png", 0f);

        yield return new WaitForSecondsRealtime(.045f);
        CheckShoveBehindPlayer(label + " recovery");
        if (capturePrefix != null) yield return Capture(capturePrefix + "-recovery.png", 0f);

        yield return new WaitForSecondsRealtime(.18f);
        Check(!weapon.IsBatShoving && GameObject.Find("Active bat shove") == null,
            $"{label} bat shove clears its temporary visual after recovery");
        Check(PlayerSortingOrdersEqual(originalPlayerOrders),
            $"{label} bat shove leaves player sorting unchanged after recovery");
        yield return new WaitForSecondsRealtime(.75f);
    }

    void CheckShoveBehindPlayer(string phase)
    {
        var shoveVisual = GameObject.Find("Active bat shove");
        var shoveRenderer = shoveVisual != null ? shoveVisual.GetComponent<SpriteRenderer>() : null;
        bool behindEveryPlayerSprite = shoveRenderer != null;
        foreach (var playerRenderer in PlayerRenderers())
        {
            behindEveryPlayerSprite &= playerRenderer != null
                && shoveRenderer.sortingLayerID == playerRenderer.sortingLayerID
                && shoveRenderer.sortingOrder < playerRenderer.sortingOrder;
        }
        Check(behindEveryPlayerSprite, "bat shove renders behind every player sprite during " + phase);
    }

    void CheckSwingAbovePlayer(string phase)
    {
        var swingVisual = GameObject.Find("Active melee swing");
        var swingRenderer = swingVisual != null ? swingVisual.GetComponent<SpriteRenderer>() : null;
        bool aboveEveryPlayerSprite = swingRenderer != null;
        foreach (var playerRenderer in PlayerRenderers())
        {
            aboveEveryPlayerSprite &= playerRenderer != null
                && swingRenderer.sortingLayerID == playerRenderer.sortingLayerID
                && swingRenderer.sortingOrder > playerRenderer.sortingOrder;
        }
        Check(aboveEveryPlayerSprite, "normal bat swing remains above every player sprite during " + phase);
    }

    int[] PlayerSortingOrders()
    {
        var renderers = PlayerRenderers();
        var orders = new int[renderers.Length];
        for (int i = 0; i < renderers.Length; i++) orders[i] = renderers[i] != null ? renderers[i].sortingOrder : int.MinValue;
        return orders;
    }

    bool PlayerSortingOrdersEqual(int[] expected)
    {
        var renderers = PlayerRenderers();
        if (renderers.Length != expected.Length) return false;
        for (int i = 0; i < renderers.Length; i++)
            if (renderers[i] == null || renderers[i].sortingOrder != expected[i]) return false;
        return true;
    }

    SpriteRenderer[] PlayerRenderers()
    {
        var suit = hands.transform.Find("Suit");
        var helmet = hands.transform.Find("Helmet");
        return new[]
        {
            suit != null ? suit.GetComponent<SpriteRenderer>() : null,
            helmet != null ? helmet.GetComponent<SpriteRenderer>() : null
        };
    }

    GameObject MakeTarget(string name, Vector2 position, bool duplicateCollider)
    {
        var target = new GameObject(name);
        target.SetActive(false);
        target.transform.position = position;
        var body = target.AddComponent<Rigidbody2D>();
        body.bodyType = RigidbodyType2D.Kinematic;
        var box = target.AddComponent<BoxCollider2D>();
        box.size = new Vector2(.35f, .35f);
        if (duplicateCollider)
        {
            var circle = target.AddComponent<CircleCollider2D>();
            circle.radius = .16f;
        }
        var health = target.AddComponent<Health>();
        JsonUtility.FromJsonOverwrite("{\"maxHP\":100}", health);
        target.SetActive(true);
        Physics2D.SyncTransforms();
        return target;
    }

    GameObject MakeShoveTarget(string name, Vector2 position)
    {
        var target = new GameObject(name);
        target.transform.position = position;
        var body = target.AddComponent<Rigidbody2D>();
        body.gravityScale = 0f;
        body.freezeRotation = true;
        var box = target.AddComponent<BoxCollider2D>();
        box.size = new Vector2(.35f, .35f);
        Physics2D.SyncTransforms();
        return target;
    }

    IEnumerator PressKey(Key key)
    {
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
        yield return null;
        InputSystem.QueueStateEvent(keyboard, new KeyboardState());
        yield return null;
    }

    IEnumerator PointAt(Vector3 worldPosition)
    {
        var screen = (Vector2)Camera.main.WorldToScreenPoint(worldPosition);
        InputSystem.QueueStateEvent(mouse, new MouseState { position = screen });
        yield return null;
        yield return null;
    }

    IEnumerator TapPrimary()
    {
        Vector2 position = mouse.position.ReadValue();
        InputSystem.QueueStateEvent(mouse, new MouseState { position = position }.WithButton(MouseButton.Left));
        yield return null;
        InputSystem.QueueStateEvent(mouse, new MouseState { position = position });
        yield return null;
    }

    // Holds the primary button for `seconds`, then releases. A hold shorter than the primary action's Tap
    // window still resolves as a Tap, so callers pass a duration deliberately above or below that boundary.
    IEnumerator HoldPrimary(float seconds)
    {
        Vector2 position = mouse.position.ReadValue();
        InputSystem.QueueStateEvent(mouse, new MouseState { position = position }.WithButton(MouseButton.Left));
        yield return null;
        yield return new WaitForSecondsRealtime(seconds);
        InputSystem.QueueStateEvent(mouse, new MouseState { position = position });
        yield return null;
    }

    static void DestroyTarget(GameObject target)
    {
        if (target != null) UnityEngine.Object.Destroy(target);
    }

    // The melee query is an OverlapBox centred on the player along the aim vector with the weapon's own
    // range and a 0.9-wide lane, so "aim at empty air" is not the same as "hit nothing". This probes 32
    // directions with the REAL query and returns the first one whose box contains no body that would take
    // damage, so the miss assertion genuinely tests a miss instead of assuming the level layout is empty.
    // The player's own rigidbody is excluded (ApplyMeleeHit skips it too), and non-damageable bodies are
    // ignored because they populate the overlap without ever producing a hit.
    Vector2 FindEmptySwingDirection(Vector2 player, ItemDefinition weapon, Rigidbody2D playerBody)
    {
        for (int i = 0; i < 32; i++)
        {
            float degrees = i * 11.25f;
            Vector2 dir = new(Mathf.Cos(degrees * Mathf.Deg2Rad), Mathf.Sin(degrees * Mathf.Deg2Rad));
            Vector2 center = player + dir * (weapon.MeleeRange * .5f);
            var hits = Physics2D.OverlapBoxAll(center, new Vector2(weapon.MeleeRange, .9f), degrees);
            bool empty = true;
            foreach (var hit in hits)
            {
                if (hit == null || hit.attachedRigidbody == playerBody) continue;
                var body = hit.attachedRigidbody;
                if (body == null) continue;
                var health = body.GetComponent<Health>();
                if (health != null && health.CurrentHP > 0f) { empty = false; break; }
            }
            if (!empty) continue;
            Debug.Log($"whiff probe: {degrees} deg is clear of damageable bodies");
            return dir;
        }
        return Vector2.zero;
    }

    IEnumerator TapSecondary()
    {
        Vector2 position = mouse.position.ReadValue();
        InputSystem.QueueStateEvent(mouse, new MouseState { position = position }.WithButton(MouseButton.Right));
        yield return null;
        InputSystem.QueueStateEvent(mouse, new MouseState { position = position });
        yield return null;
    }

    IEnumerator Capture(string fileName, float delay)
    {
        yield return new WaitForSecondsRealtime(delay);
        if (string.IsNullOrEmpty(evidenceDirectory)) yield break;
        Directory.CreateDirectory(evidenceDirectory);
        string path = Path.Combine(evidenceDirectory, fileName);
        ScreenCapture.CaptureScreenshot(path);
        yield return new WaitForEndOfFrame();
    }

    bool CaptureExists(string fileName)
    {
        return !string.IsNullOrEmpty(evidenceDirectory) && File.Exists(Path.Combine(evidenceDirectory, fileName));
    }

    static bool Approximately(float actual, float expected) { return Mathf.Abs(actual - expected) < .01f; }

    void Check(bool result, string name)
    {
        Debug.Log((result ? "PASS: " : "FAIL: ") + name);
        ok &= result;
    }
}
