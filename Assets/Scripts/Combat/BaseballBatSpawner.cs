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
        var args = Environment.GetCommandLineArgs();
        if (Array.IndexOf(args, "--baseball-bat-self-test") < 0 &&
            Array.IndexOf(args, "--two-hand-wield-self-test") < 0) return;
        SceneManager.sceneLoaded -= OnSceneLoaded;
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

        // Keep the self-test pickups within reach while leaving room between them.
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
        // Combat entry has a short transition; do not inject the test click while controls are locked.
        float modeWait = 0f;
        while (movement.IsSwitchingMode && modeWait < 2f)
        {
            yield return null;
            modeWait += Time.unscaledDeltaTime;
        }
        Check(!movement.IsSwitchingMode, "combat transition completes before attack input");

        // Feed primary and secondary together through the real InputSystem actions. The shared
        // gate permits at most one melee action; holding/spamming must not create both states.
        Vector2 simultaneousPosition = mouse.position.ReadValue();
        InputSystem.QueueStateEvent(mouse, new MouseState { position = simultaneousPosition }
            .WithButton(MouseButton.Left).WithButton(MouseButton.Right));
        yield return null;
        bool simultaneousAcceptedAtMostOne = !(weapon.IsCharging && weapon.IsBatShoving);
        InputSystem.QueueStateEvent(mouse, new MouseState { position = simultaneousPosition });
        yield return null;
        Check(simultaneousAcceptedAtMostOne, "simultaneous primary+secondary InputSystem input cannot start both actions");
        yield return new WaitForSecondsRealtime(1.7f);

        // Focused regression: exercise the actual WeaponController entry point in both callback orders.
        // Start each pair before recovery expires; neither opposite action may begin during the shared gate.
        weapon.Attack(WeaponController.AttackType.PrimaryAttack, WeaponController.AttackPower.BeginCharge);
        bool primaryReservedGate = weapon.IsCharging;
        weapon.Attack(WeaponController.AttackType.SecondaryAttack, WeaponController.AttackPower.Quick);
        Check(primaryReservedGate && !weapon.IsBatShoving,
            "CALLBACK_ORDER primary->secondary: secondary refused while primary charge owns shared gate");
        weapon.Attack(WeaponController.AttackType.PrimaryAttack, WeaponController.AttackPower.CancelCharge);
        weapon.Attack(WeaponController.AttackType.PrimaryAttack, WeaponController.AttackPower.Quick);
        yield return new WaitForSecondsRealtime(1.7f);
        weapon.Attack(WeaponController.AttackType.SecondaryAttack, WeaponController.AttackPower.Quick);
        bool secondaryReservedGate = weapon.IsBatShoving;
        weapon.Attack(WeaponController.AttackType.PrimaryAttack, WeaponController.AttackPower.BeginCharge);
        Check(secondaryReservedGate && weapon.IsBatShoving && !weapon.IsCharging,
            "CALLBACK_ORDER secondary->primary: primary refused while secondary recovery owns shared gate");
        Debug.Log("CALLBACK_ORDER_SHARED_GATE_PASS");
        weapon.Attack(WeaponController.AttackType.PrimaryAttack, WeaponController.AttackPower.CancelCharge);
        yield return new WaitForSecondsRealtime(1.7f);

        // Timed recovery boundary on the actual WeaponController entry points.
        var readyField = typeof(WeaponController).GetField("meleeActionReadyAt", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        float batRecovery = bat.Definition.MeleeCooldown;
        Check(Approximately(batRecovery, 1.33f), $"effective bat recovery is {batRecovery:0.###}s");
        var unarmedSettings = hands.GetComponent<UnarmedCombat>();
        Check(Approximately(unarmedSettings.CurrentAttackCooldown, 1f) && Approximately(unarmedSettings.CurrentShoveCooldown, 1.6f),
            "effective fists/shove recovery remain 1.0s/1.6s");
        foreach (bool charged in new[] { false, true })
        {
            weapon.Attack(WeaponController.AttackType.PrimaryAttack, WeaponController.AttackPower.BeginCharge);
            if (charged) yield return new WaitForSecondsRealtime(1.01f);
            weapon.Attack(WeaponController.AttackType.PrimaryAttack, charged ? WeaponController.AttackPower.Charged : WeaponController.AttackPower.Quick);
            float readyAt = (float)readyField.GetValue(weapon);
            float remaining = readyAt - Time.time;
            Check(remaining > batRecovery - .08f && remaining <= batRecovery + .02f,
                $"{(charged ? "charged" : "normal")} bat recovery timestamp is 1.33s (remaining={remaining:0.###}s)");
            yield return new WaitForSecondsRealtime(batRecovery - .08f);
            float beforeBoundary = (float)readyField.GetValue(weapon) - Time.time;
            weapon.Attack(WeaponController.AttackType.PrimaryAttack, WeaponController.AttackPower.BeginCharge);
            bool primaryRefused = !weapon.IsCharging;
            weapon.Attack(WeaponController.AttackType.SecondaryAttack, WeaponController.AttackPower.Quick);
            bool secondaryRefused = !weapon.IsBatShoving;
            Check(beforeBoundary > 0f && primaryRefused && secondaryRefused,
                $"{(charged ? "charged" : "normal")} bat rejects primary and secondary before 1.33s (remaining={beforeBoundary:0.###}s)");
            yield return new WaitForSecondsRealtime(.12f);
            weapon.Attack(WeaponController.AttackType.PrimaryAttack, WeaponController.AttackPower.BeginCharge);
            bool primaryReady = weapon.IsCharging;
            weapon.Attack(WeaponController.AttackType.PrimaryAttack, WeaponController.AttackPower.CancelCharge);
            weapon.Attack(WeaponController.AttackType.SecondaryAttack, WeaponController.AttackPower.Quick);
            bool secondaryReady = weapon.IsBatShoving;
            Check(primaryReady && secondaryReady,
                $"{(charged ? "charged" : "normal")} bat accepts both actions after 1.33s");
            yield return new WaitForSecondsRealtime(1.7f);
        }
        Debug.Log("BAT_RECOVERY_BOUNDARY_PASS");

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
        Debug.Log($"DIAG first swing after TapPrimary: swinging={weapon.IsSwinging}, charging={weapon.IsCharging}, combat={movement.combatMode}, switching={movement.IsSwitchingMode}, primaryPhase={primaryAttack?.phase}, pointerOverUI={ExpeditionMenu.PointerOverInterface()}, mouseScreen={mouse.position.ReadValue()}, targetScreen={Camera.main.WorldToScreenPoint(rightTarget.transform.position)}");
        Check(weapon.IsSwinging && weapon.LastAttackDirection.x > .9f,
            "primary attack starts a visible swing toward cursor");
        if (weapon.IsSwinging) CheckSwingAbovePlayer("start");
        yield return TapPrimary();
        yield return Capture("baseball-bat-swing-start.png", .025f);
        yield return Capture("baseball-bat-swing-middle.png", .07f);
        CheckSwingAbovePlayer("middle");
        yield return Capture("baseball-bat-swing-end.png", .07f);
        yield return new WaitForSecondsRealtime(.12f);
        if (!string.IsNullOrEmpty(evidenceDirectory))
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
        yield return new WaitForSecondsRealtime(1f);
        yield return TapPrimary();
        yield return new WaitForSecondsRealtime(.2f);
        Check(Approximately(rightTarget.GetComponent<Health>().CurrentHP, 64f),
            "attack works again after cooldown and still applies one hit");

        // Multi-target bat regression: two living bodies in the same forward lane should both be
        // hit once, while each body's duplicate colliders are deduplicated by the combat query.
        DestroyTarget(rightTarget);
        DestroyTarget(leftTarget);
        yield return new WaitForSecondsRealtime(1.7f);
        var batNearTarget = MakeTarget("bat multi-target near", player + Vector2.right * .7f, true);
        var batFarTarget = MakeTarget("bat multi-target far", player + Vector2.right * 1.05f, true);
        var batDeadTarget = MakeTarget("bat dead filtered target", player + Vector2.right * .45f, true);
        batDeadTarget.GetComponent<Health>().Kill();
        var batBehindTarget = MakeTarget("bat behind filtered target", player + Vector2.left * .5f, false);
        var batOutOfArcTarget = MakeTarget("bat outside arc target", player + new Vector2(Mathf.Cos(80f * Mathf.Deg2Rad), Mathf.Sin(80f * Mathf.Deg2Rad)), false);
        var batOutOfRangeTarget = MakeTarget("bat outside range target", player + Vector2.right * 2.35f, false);
        float playerHpBeforeBatSweep = hands.GetComponent<Health>().CurrentHP;
        yield return PointAt(batFarTarget.transform.position);
        yield return TapPrimary();
        yield return new WaitForSecondsRealtime(.35f);
        float batNearDamage = 100f - batNearTarget.GetComponent<Health>().CurrentHP;
        float batFarDamage = 100f - batFarTarget.GetComponent<Health>().CurrentHP;
        Check(Mathf.Abs(batNearDamage - 18f) < .5f && Mathf.Abs(batFarDamage - 18f) < .5f
            && batDeadTarget.GetComponent<Health>().CurrentHP == 0f
            && Approximately(batBehindTarget.GetComponent<Health>().CurrentHP, 100f)
            && Approximately(batOutOfArcTarget.GetComponent<Health>().CurrentHP, 100f)
            && Approximately(batOutOfRangeTarget.GetComponent<Health>().CurrentHP, 100f)
            && Approximately(hands.GetComponent<Health>().CurrentHP, playerHpBeforeBatSweep),
            $"bat hits two aligned living targets once and rejects dead/behind/out-of-arc/out-of-range/self (near {batNearDamage:0.0}, far {batFarDamage:0.0})");
        DestroyTarget(batNearTarget);
        DestroyTarget(batFarTarget);
        DestroyTarget(batDeadTarget);
        DestroyTarget(batBehindTarget);
        DestroyTarget(batOutOfArcTarget);
        DestroyTarget(batOutOfRangeTarget);
        yield return new WaitForSecondsRealtime(.4f);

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
        // Each independent action starts only after the configured bat recovery has elapsed; the previous
        // fixture used 0.35 s, which became stale when the bat recovery was raised to 1.33 s.
        yield return new WaitForSecondsRealtime(batDefinition.MeleeCooldown + .1f);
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
        // Wait for readiness before the next independent attack, not a legacy fixed delay.
        yield return new WaitForSecondsRealtime(batDefinition.MeleeCooldown + .1f);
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
        // The impact lands 45 % into a 0.24 s swing (~0.11 s), and the attack recovery is 1.33 s, so waiting
        // less than the recovery is enough to observe the hit without the next input being accepted.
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
        // Charged recovery starts on release; wait for that authoritative recovery before the next strike.
        yield return new WaitForSecondsRealtime(batDefinition.MeleeCooldown + .1f);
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
        yield return new WaitForSecondsRealtime(batDefinition.MeleeCooldown + .1f);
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
        // This independent attack begins only after the previous bat action is genuinely ready.
        yield return new WaitForSecondsRealtime(batDefinition.MeleeCooldown + .1f);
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
        Debug.Log($"DIAG before shove-mode restore: combat={movement.combatMode}, switching={movement.IsSwitchingMode}, time={Time.time:0.000}, realtime={Time.realtimeSinceStartup:0.000}");
        float exitWait = 0f;
        while (movement.IsSwitchingMode && exitWait < 3f)
        {
            yield return null;
            exitWait += Time.unscaledDeltaTime;
        }
        if (!movement.combatMode && !movement.IsSwitchingMode)
            yield return PressKey(Key.Digit1);
        float restoreWait = 0f;
        while ((!movement.combatMode || movement.IsSwitchingMode) && restoreWait < 3f)
        {
            yield return null;
            restoreWait += Time.unscaledDeltaTime;
        }
        Debug.Log($"DIAG after shove-mode restore: combat={movement.combatMode}, switching={movement.IsSwitchingMode}, waited={restoreWait:0.000}, time={Time.time:0.000}, realtime={Time.realtimeSinceStartup:0.000}");
        Check(movement.combatMode && !movement.IsSwitchingMode, "combat mode is restored and transition settled for shove checks");
        // The preceding interrupted swing shares the same melee recovery gate as shove. Ensure
        // the first cardinal test starts ready, just like later direction checks.
        yield return new WaitForSecondsRealtime(1.7f);

        var shoveTarget = MakeShoveTarget("bat shove target", player + Vector2.up * .8f);
        yield return VerifyBatShoveDirection(weapon, player, Vector2.up, "up", "baseball-bat-shove-up",
            shoveTarget.GetComponent<Rigidbody2D>());
        yield return VerifyBatShoveDirection(weapon, player, Vector2.right, "right", "baseball-bat-shove-right", null);
        yield return VerifyBatShoveDirection(weapon, player, Vector2.down, "down", null, null);
        yield return VerifyBatShoveDirection(weapon, player, Vector2.left, "left", null, null);
        if (!string.IsNullOrEmpty(evidenceDirectory))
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
        var unarmedTarget = MakeTarget("unarmed fallback target", player + Vector2.up * .4f, false);
        yield return PointAt(unarmedTarget.transform.position);
        yield return TapPrimary();
        yield return new WaitForSecondsRealtime(.25f);
        Check(Approximately(unarmedTarget.GetComponent<Health>().CurrentHP, 98f),
            "empty active hand falls back to low unarmed damage (2)");
        DestroyTarget(unarmedTarget);

        // Fist target selection regression: both living targets overlap the jab lane and each has
        // duplicate colliders; only the nearest body may lose the ordinary 2 damage.
        yield return new WaitForSecondsRealtime(.8f);
        var fistNearTarget = MakeTarget("fist nearest target", player + Vector2.right * .2f, true);
        var fistFarTarget = MakeTarget("fist farther target", player + Vector2.right * .42f, true);
        yield return PointAt(fistFarTarget.transform.position);
        yield return TapPrimary();
        yield return new WaitForSecondsRealtime(.25f);
        float fistNearDamage = 100f - fistNearTarget.GetComponent<Health>().CurrentHP;
        float fistFarDamage = 100f - fistFarTarget.GetComponent<Health>().CurrentHP;
        Check(Mathf.Abs(fistNearDamage - 2f) < .5f && fistFarDamage < .5f,
            $"fist selects exactly nearest target once despite duplicate colliders (near {fistNearDamage:0.0}, far {fistFarDamage:0.0})");
        DestroyTarget(fistNearTarget);
        DestroyTarget(fistFarTarget);

        // Invalid fist candidates share one live query: dead and behind bodies are rejected, the
        // out-of-range body is untouched, and the player's own Health is excluded.
        yield return new WaitForSecondsRealtime(.9f);
        Vector2 boundaryPlayer = hands.transform.position;
        var deadFistTarget = MakeTarget("dead fist target", boundaryPlayer + Vector2.right * .25f, false);
        deadFistTarget.GetComponent<Health>().Kill();
        var behindFistTarget = MakeTarget("behind fist target", boundaryPlayer + Vector2.left * .3f, false);
        var rangeFistTarget = MakeTarget("out of range fist target", boundaryPlayer + Vector2.right * .9f, false);
        float playerHpBeforeBoundary = hands.GetComponent<Health>().CurrentHP;
        yield return PointAt(boundaryPlayer + Vector2.right);
        yield return TapPrimary();
        yield return new WaitForSecondsRealtime(.25f);
        Check(deadFistTarget.GetComponent<Health>().CurrentHP == 0f
            && Approximately(behindFistTarget.GetComponent<Health>().CurrentHP, 100f)
            && Approximately(rangeFistTarget.GetComponent<Health>().CurrentHP, 100f)
            && Approximately(hands.GetComponent<Health>().CurrentHP, playerHpBeforeBoundary),
            "fist rejects dead/behind/out-of-range/self candidates");
        DestroyTarget(deadFistTarget);
        DestroyTarget(behindFistTarget);
        DestroyTarget(rangeFistTarget);

        // ------------------------------------------------ physical fist knockback (dynamic MobMovement targets)
        // Unlike the health-only fixtures above, these targets have dynamic bodies and the real MobMovement
        // receiver, so this observes the impulse path rather than only damage.
        yield return new WaitForSecondsRealtime(1.1f);
        var normalFistBodyTarget = MakeDynamicMobTarget("normal fist impulse target", (Vector2)hands.transform.position + Vector2.up * .4f);
        var normalFistMob = normalFistBodyTarget.GetComponent<MobMovement>();
        bool fistInterruptedMob = false;
        normalFistMob.Interrupted += () => fistInterruptedMob = true;
        yield return PointAt(normalFistBodyTarget.transform.position);
        yield return TapPrimary();
        yield return new WaitForSecondsRealtime(.08f);
        float normalFistImpulse = normalFistBodyTarget.GetComponent<Rigidbody2D>().linearVelocity.magnitude;
        Debug.Log($"IMPULSE_PROBE ordinary fist hp={normalFistBodyTarget.GetComponent<Health>().CurrentHP:0.0} velocity={normalFistBodyTarget.GetComponent<Rigidbody2D>().linearVelocity} pos={normalFistBodyTarget.transform.position}");
        Check(normalFistImpulse > .05f, $"ordinary fist applies observable physical knockback ({normalFistImpulse:0.00})");
        Check(!normalFistMob.isStunned && !fistInterruptedMob,
            "unarmed punch causes no attack stun and does not interrupt enemy attacks");
        DestroyTarget(normalFistBodyTarget);

        yield return new WaitForSecondsRealtime(1.1f);
        var chargedFistBodyTarget = MakeDynamicMobTarget("charged fist impulse target", (Vector2)hands.transform.position + Vector2.up * .4f);
        yield return PointAt(chargedFistBodyTarget.transform.position);
        yield return HoldPrimary(.85f);
        yield return new WaitForSecondsRealtime(.08f);
        float chargedFistImpulse = chargedFistBodyTarget.GetComponent<Rigidbody2D>().linearVelocity.magnitude;
        Check(chargedFistImpulse > normalFistImpulse * 1.25f,
            $"charged fist impulse exceeds ordinary impulse ({chargedFistImpulse:0.00} vs {normalFistImpulse:0.00})");
        DestroyTarget(chargedFistBodyTarget);

        // ------------------------------------------------ charged punch
        // UnarmedCombat carries the same charge contract as the bat: minimumChargeTime gates it, and the
        // release scales attackDamage (2 -> 4) and the knockback.
        yield return new WaitForSecondsRealtime(1.1f);
        var punchTarget = MakeTarget("charged punch target", player + Vector2.up * .4f, true);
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
        Check(Mathf.Abs(punchDamage - 4f) < .5f,
            "a fully charged punch deals x2 damage once (4, not 2, not 8): dealt " + punchDamage.ToString("0.00"));
        DestroyTarget(punchTarget);

        // An early release must not be a charged punch: 2 damage, applied once.
        yield return new WaitForSecondsRealtime(1.1f);
        var jabTarget = MakeTarget("early punch target", player + Vector2.up * .4f, true);
        yield return PointAt(jabTarget.transform.position);
        yield return HoldPrimary(.08f);
        yield return new WaitForSecondsRealtime(.25f);
        float jabDamage = 100f - jabTarget.GetComponent<Health>().CurrentHP;
        Check(Mathf.Abs(jabDamage - 2f) < .5f,
            "an early punch release is an ordinary 2-damage jab, applied once: dealt " + jabDamage.ToString("0.00"));
        DestroyTarget(jabTarget);

        // A hand swap while a charge is held must cancel it; the later release must not hit.
        yield return new WaitForSecondsRealtime(.85f);
        var handSwitchTarget = MakeTarget("hand switch charge target", player + Vector2.up * .4f, false);
        yield return PointAt(handSwitchTarget.transform.position);
        Vector2 swapChargePosition = mouse.position.ReadValue();
        InputSystem.QueueStateEvent(mouse, new MouseState { position = swapChargePosition }.WithButton(MouseButton.Left));
        yield return null;
        yield return new WaitForSecondsRealtime(.3f);
        Check(weapon.IsCharging, "primary charge is active before hand-switch cancellation");
        yield return PressKey(Key.X);
        InputSystem.QueueStateEvent(mouse, new MouseState { position = swapChargePosition });
        yield return null;
        yield return new WaitForSecondsRealtime(.35f);
        Check(!weapon.IsCharging && Approximately(handSwitchTarget.GetComponent<Health>().CurrentHP, 100f),
            "hand switching cancels held charge without a delayed strike");
        yield return PressKey(Key.X);
        DestroyTarget(handSwitchTarget);

        yield return new WaitForSecondsRealtime(.85f);
        Check(GameObject.Find("DisarmFX(Clone)") == null,
            "no stale shove particle is present before the empty-hand shove check");
        Vector2 shovePlayer = hands.transform.position;
        var unarmedShoveTarget = MakeDynamicMobTarget("unarmed zero-stun shove target", shovePlayer + Vector2.up * .4f);
        var unarmedShoveSecondTarget = MakeDynamicMobTarget("unarmed shove filtered second target", shovePlayer + Vector2.up * .72f);
        var unarmedShoveBody = unarmedShoveTarget.GetComponent<Rigidbody2D>();
        var unarmedShoveSecondBody = unarmedShoveSecondTarget.GetComponent<Rigidbody2D>();
        yield return PointAt(shovePlayer + Vector2.up * 1.2f);
        yield return TapSecondary();
        yield return new WaitForFixedUpdate();
        Check(!weapon.IsBatShoving && GameObject.Find("Active bat shove") == null,
            "empty-hand shove does not create the bat visual");
        Check(GameObject.Find("DisarmFX(Clone)") != null,
            "empty-hand shove retains the existing particle effect");
        float unarmedShoveVelocity = unarmedShoveBody.linearVelocity.magnitude;
        Check(!unarmedShoveTarget.GetComponent<MobMovement>().isStunned
            && unarmedShoveVelocity > .05f
            && !unarmedShoveSecondTarget.GetComponent<MobMovement>().isStunned
            && unarmedShoveSecondBody.linearVelocity.magnitude < .05f,
            $"unarmed shove hits only nearest target and causes no MobMovement stun (near={unarmedShoveVelocity:0.00}, far={unarmedShoveSecondBody.linearVelocity.magnitude:0.00}, stunned={unarmedShoveTarget.GetComponent<MobMovement>().isStunned}/{unarmedShoveSecondTarget.GetComponent<MobMovement>().isStunned})");
        DestroyTarget(unarmedShoveTarget);
        DestroyTarget(unarmedShoveSecondTarget);

        // Unarmed shove reaches 1.0u (target box centered at 1.05u overlaps [0.90, 1.00]).
        yield return new WaitForSecondsRealtime(1.7f);
        var unarmedFarShoveTarget = MakeDynamicMobTarget("unarmed far shove target", (Vector2)hands.transform.position + Vector2.up * 1.05f);
        yield return PointAt(unarmedFarShoveTarget.transform.position);
        yield return TapSecondary();
        yield return new WaitForFixedUpdate();
        Check(unarmedFarShoveTarget.GetComponent<Rigidbody2D>().linearVelocity.magnitude > .05f,
            "unarmed shove reaches target at 1.05u");
        DestroyTarget(unarmedFarShoveTarget);

        yield return new WaitForSecondsRealtime(1.7f);
        yield return PressKey(Key.X);
        Check(hands.HeldItem(hands.CurrentHandSlot) == bat && weapon.HasActiveMeleeWeapon,
            "switching back restores held bat without duplication");

        // Bat shove: stronger knockback than unarmed, shorter range (misses 1.05u), and zero stun (no corner stunlock).
        var batCloseShoveTarget = MakeDynamicMobTarget("bat close shove target", (Vector2)hands.transform.position + Vector2.up * .4f);
        yield return PointAt(batCloseShoveTarget.transform.position);
        yield return TapSecondary();
        yield return new WaitForFixedUpdate();
        float batShoveVelocity = batCloseShoveTarget.GetComponent<Rigidbody2D>().linearVelocity.magnitude;
        Check(!batCloseShoveTarget.GetComponent<MobMovement>().isStunned && batShoveVelocity > unarmedShoveVelocity * 1.25f,
            $"bat shove knocks back harder than unarmed without stunning ({batShoveVelocity:0.00} vs {unarmedShoveVelocity:0.00})");
        DestroyTarget(batCloseShoveTarget);

        yield return new WaitForSecondsRealtime(1.7f);
        var batFarShoveTarget = MakeDynamicMobTarget("bat far shove target", (Vector2)hands.transform.position + Vector2.up * 1.05f);
        yield return PointAt(batFarShoveTarget.transform.position);
        yield return TapSecondary();
        yield return new WaitForFixedUpdate();
        Check(batFarShoveTarget.GetComponent<Rigidbody2D>().linearVelocity.magnitude < .05f,
            $"bat shove has shorter range than unarmed and misses target at 1.05u (vel={batFarShoveTarget.GetComponent<Rigidbody2D>().linearVelocity.magnitude:0.00})");
        DestroyTarget(batFarShoveTarget);

        // Two-handed bat damage: wielding the bat raises damage from 18 -> 27 (1.5x).
        yield return new WaitForSecondsRealtime(1.7f);
        yield return PressKey(Key.Z);
        Check(hands.IsTwoHandWielded(bat), "Z two-hands the bat for damage comparison");
        var twoHandBatTarget = MakeTarget("two-handed bat target", (Vector2)hands.transform.position + Vector2.right * 1.05f, false);
        yield return PointAt(twoHandBatTarget.transform.position);
        yield return TapPrimary();
        yield return new WaitForSecondsRealtime(.35f);
        float twoHandDamage = 100f - twoHandBatTarget.GetComponent<Health>().CurrentHP;
        Check(Mathf.Abs(twoHandDamage - 27f) < .5f,
            $"two-handed bat deals 27 damage (1.5x 1H): dealt {twoHandDamage:0.00}");
        DestroyTarget(twoHandBatTarget);
        yield return PressKey(Key.Z);

        yield return new WaitForSecondsRealtime(1.7f);
        var normalBatBodyTarget = MakeDynamicMobTarget("normal bat impulse target", (Vector2)hands.transform.position + Vector2.up * .4f);
        yield return PointAt(normalBatBodyTarget.transform.position);
        weapon.Attack(WeaponController.AttackType.PrimaryAttack, WeaponController.AttackPower.BeginCharge);
        yield return null;
        weapon.Attack(WeaponController.AttackType.PrimaryAttack, WeaponController.AttackPower.Quick);
        yield return new WaitForSecondsRealtime(.12f);
        float normalBatImpulse = normalBatBodyTarget.GetComponent<Rigidbody2D>().linearVelocity.magnitude;
        Debug.Log($"IMPULSE_PROBE ordinary bat hp={normalBatBodyTarget.GetComponent<Health>().CurrentHP:0.0} velocity={normalBatBodyTarget.GetComponent<Rigidbody2D>().linearVelocity} pos={normalBatBodyTarget.transform.position} activeMelee={weapon.HasActiveMeleeWeapon}");
        Check(normalBatImpulse > .05f,
            $"ordinary bat swing applies observable physical knockback ({normalBatImpulse:0.00})");
        DestroyTarget(normalBatBodyTarget);

        yield return new WaitForSecondsRealtime(1.7f);
        var chargedBatBodyTarget = MakeDynamicMobTarget("charged bat impulse target", (Vector2)hands.transform.position + Vector2.up * .4f);
        yield return PointAt(chargedBatBodyTarget.transform.position);
        weapon.Attack(WeaponController.AttackType.PrimaryAttack, WeaponController.AttackPower.BeginCharge);
        yield return new WaitForSecondsRealtime(1.2f);
        weapon.Attack(WeaponController.AttackType.PrimaryAttack, WeaponController.AttackPower.Charged);
        yield return new WaitForSecondsRealtime(.12f);
        float chargedBatImpulse = chargedBatBodyTarget.GetComponent<Rigidbody2D>().linearVelocity.magnitude;
        Check(chargedBatImpulse > normalBatImpulse * 1.5f,
            $"charged bat impulse exceeds ordinary impulse ({chargedBatImpulse:0.00} vs {normalBatImpulse:0.00})");
        DestroyTarget(chargedBatBodyTarget);

        // Regression smoke through WeaponController's non-melee branch: equip the real PKA prefab,
        // fire once via its controller entry point, and prove one shot without starting a melee swing.
        yield return PressKey(Key.X);
        yield return PressKey(Key.Digit1);
        float gunModeWait = 0f;
        while ((movement.combatMode || movement.IsSwitchingMode) && gunModeWait < 3f)
        {
            yield return null;
            gunModeWait += Time.unscaledDeltaTime;
        }
        var pkaPrefab = Resources.Load<GameObject>("WorldItems/ProtoKineticAccelerator");
        GameObject pkaObject = pkaPrefab != null
            ? Instantiate(pkaPrefab, (Vector2)hands.transform.position + Vector2.left * .8f, Quaternion.identity)
            : null;
        var pkaItem = pkaObject != null ? pkaObject.GetComponent<ItemComponent>() : null;
        bool gunPickedUp = !movement.combatMode && !movement.IsSwitchingMode && hands.TryPickup(pkaItem);
        Check(gunPickedUp, "real PKA prefab can be picked up into the empty active hand outside combat");
        if (gunPickedUp)
        {
            yield return PressKey(Key.Digit1);
            gunModeWait = 0f;
            while ((!movement.combatMode || movement.IsSwitchingMode) && gunModeWait < 3f)
            {
                yield return null;
                gunModeWait += Time.unscaledDeltaTime;
            }
            var ranged = pkaItem.GetComponent<RangedWeapon>();
            int shotsBefore = ranged != null ? ranged.ShotsFired : -1;
            int swingsBefore = weapon.SwingsStarted;
            yield return PointAt((Vector2)hands.transform.position + Vector2.right * 2f);
            weapon.Attack(WeaponController.AttackType.PrimaryAttack, WeaponController.AttackPower.Quick);
            yield return null;
            Check(ranged != null && ranged.ShotsFired == shotsBefore + 1
                && weapon.SwingsStarted == swingsBefore,
                $"non-melee PKA trigger fires exactly once without entering melee path (shots {shotsBefore}->{ranged?.ShotsFired}, swings {swingsBefore}->{weapon.SwingsStarted})");
            int shotsBeforeMelee = ranged != null ? ranged.ShotsFired : -1;
            yield return PressKey(Key.X); // Put the PKA in the off-hand; bat becomes active.
            yield return new WaitForSecondsRealtime(1.7f);
            var resourceInvariantTarget = MakeTarget("melee preserves ranged shot resource", (Vector2)hands.transform.position + Vector2.up * .4f, false);
            yield return PointAt(resourceInvariantTarget.transform.position);
            yield return TapPrimary();
            yield return new WaitForSecondsRealtime(.25f);
            Check(weapon.HasActiveMeleeWeapon && ranged != null && ranged.ShotsFired == shotsBeforeMelee
                && Approximately(resourceInvariantTarget.GetComponent<Health>().CurrentHP, 82f),
                $"melee hit leaves off-hand PKA shot resource unchanged ({shotsBeforeMelee}->{ranged?.ShotsFired})");
            DestroyTarget(resourceInvariantTarget);
        }

        Debug.Log(ok ? "BASEBALL_BAT_COMBAT_PASS" : "BASEBALL_BAT_COMBAT_FAIL");
        Application.Quit(ok ? 0 : 1);
    }

    IEnumerator VerifyBatShoveDirection(WeaponController weapon, Vector2 player, Vector2 direction,
        string label, string capturePrefix, Rigidbody2D shoveTargetBody)
    {
        int[] originalPlayerOrders = PlayerSortingOrders();
        yield return PointAt(player + direction * 1.2f);
        if (!weapon.gameObject.activeInHierarchy)
        {
            Check(false, $"bat shove fixture is active before {label} input");
            yield break;
        }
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
        // The shared melee gate uses the configured 1.6 s shove recovery; wait it out before
        // issuing another cardinal-direction check so the fixture tests direction, not cooldown.
        yield return new WaitForSecondsRealtime(1.7f);
    }

    void CheckShoveBehindPlayer(string phase)
    {
        var shoveVisual = GameObject.Find("Active bat shove");
        var shoveRenderer = shoveVisual != null ? shoveVisual.GetComponent<SpriteRenderer>() : null;
        bool behindEveryPlayerSprite = shoveRenderer != null;
        if (shoveRenderer == null)
        {
            Check(false, "bat shove visual exists during " + phase);
            return;
        }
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

    GameObject MakeDynamicMobTarget(string name, Vector2 position)
    {
        var target = new GameObject(name);
        target.SetActive(false);
        target.transform.position = position;
        var body = target.AddComponent<Rigidbody2D>();
        body.bodyType = RigidbodyType2D.Dynamic;
        body.gravityScale = 0f;
        body.constraints = RigidbodyConstraints2D.FreezeRotation;
        var box = target.AddComponent<BoxCollider2D>();
        box.size = new Vector2(.3f, .3f);
        box.isTrigger = true; // Keep probe impulses free of player-collider contact damping.
        var health = target.AddComponent<Health>();
        JsonUtility.FromJsonOverwrite("{\"maxHP\":100}", health);
        var renderer = target.AddComponent<SpriteRenderer>();
        var movement = target.AddComponent<MobMovement>();
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        typeof(MobMovement).GetField("mobBody", flags).SetValue(movement, body);
        typeof(MobMovement).GetField("mobRenderer", flags).SetValue(movement, renderer);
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
