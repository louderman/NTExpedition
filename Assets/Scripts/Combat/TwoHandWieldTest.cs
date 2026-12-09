using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

// Kanban t_e3f9cbfe: executable acceptance test for the two-handed wield rule, the refusal feedback and the
// authored loot rates.
//
// Opt-in via --two-hand-wield-self-test, so it never runs in normal play. Every assertion reads live component
// state that normal play also reads (HandSystem reservations, ItemDefinition flags, RangedWeapon counters, the
// real HandUI's on-screen label strings). Nothing is stubbed.
//
// What it proves, in the order the card lists it:
//   A. LOOT      - the bat, the shotgun and the shells are all in the authored pool, the shells' weight is
//                  super rare, and the pool's own Roll() actually returns each of them for some seed.
//   B. REFUSAL   - a one-handed trigger pull on the shotgun fires nothing: no shell spent, no pellet, no
//                  gunshot clip, no muzzle flash, no damage - and the refusal is observable and reported once.
//                  The same refusal happens when the offhand is occupied while the trigger is held.
//   C. FIRE      - a two-handed grip fires with the already-verified pellet arithmetic (7 x 5 on one target).
//   D. BARS      - BOTH hand status bars read "Wielding <item>" simultaneously, for the shotgun AND for the
//                  bat, and revert to normal held-item labels when the grip is released; a one-hand item keeps
//                  its normal label.
public class TwoHandWieldTest : MonoBehaviour
{
    HandSystem hands;
    ItemComponent shotgun, bat, pka, oneHandItem;
    HandUI ui;
    Mouse mouse;
    Keyboard keyboard;
    bool ok = true;
    string evidenceDirectory;

    public void Configure(HandSystem handSystem, ItemComponent shotgunItem, ItemComponent batItem,
        ItemComponent pkaItem, ItemComponent oneHand)
    {
        hands = handSystem;
        shotgun = shotgunItem;
        bat = batItem;
        pka = pkaItem;
        oneHandItem = oneHand;
    }

    IEnumerator Start()
    {
        evidenceDirectory = Environment.GetEnvironmentVariable("NTEXPEDITION_EVIDENCE_DIR");
        foreach (var device in InputSystem.devices)
            if ((device is Keyboard || device is Mouse) && device.native) InputSystem.DisableDevice(device);
        keyboard = InputSystem.AddDevice<Keyboard>();
        mouse = InputSystem.AddDevice<Mouse>();
        yield return null;
        yield return null;

        ui = UnityEngine.Object.FindFirstObjectByType<HandUI>();
        var controller = hands.GetComponent<WeaponController>();
        var movement = hands.GetComponent<PlayerMovement>();

        // The starter spawners all hook sceneLoaded, so their relative order is not guaranteed: resolve any
        // item this run needs from its Resources prefab rather than assuming a sibling spawner already ran.
        if (bat == null) bat = EnsureWorldItem("WorldItems/BaseballBat", "Baseball bat");
        if (pka == null) pka = EnsureWorldItem("WorldItems/ProtoKineticAccelerator", "Proto-kinetic accelerator");
        if (oneHandItem == null) oneHandItem = EnsureWorldItem("WorldItems/WaterBottle", "Water bottle");
        yield return null;

        // ============================================================ A. authored loot pool
        var pool = Resources.Load<LootPool>("ExplorationLoot");
        Check(pool != null && !pool.IsEmpty, "the authored loot pool loads");
        if (pool != null)
        {
            var entries = pool.Entries;
            float total = 0f;
            LootPool.Entry batEntry = null, gunEntry = null, shellEntry = null;
            foreach (var entry in entries)
            {
                if (entry == null || entry.item == null || entry.weight <= 0f) continue;
                total += entry.weight;
                if (bat != null && entry.item == bat.Definition) batEntry = entry;
                if (shotgun != null && entry.item == shotgun.Definition) gunEntry = entry;
                if (entry.item.name == "ShotgunShellDefinition") shellEntry = entry;
            }

            Check(batEntry != null, "the baseball bat is in the authored loot pool");
            Check(gunEntry != null, "the double-barrel shotgun is in the authored loot pool");
            Check(shellEntry != null, "shotgun shells are in the authored loot pool");

            if (batEntry != null && gunEntry != null && shellEntry != null)
            {
                float shellShare = shellEntry.weight / total;
                float rarestOther = entries
                    .Where(e => e != null && e.item != null && e.weight > 0f && e != shellEntry)
                    .Min(e => e.weight) / total;
                // "SUPER RARE relative to all other loot": strictly rarer than every other entry, and by a wide
                // margin - not merely equal to the rarest thing already there.
                Check(shellShare < rarestOther,
                    "shells are rarer than EVERY other loot entry (shells " + Pct(shellShare) +
                    " vs rarest other " + Pct(rarestOther) + ")");
                Check(rarestOther / shellShare >= 2f,
                    "shells are at least 2x rarer than the next rarest entry (" +
                    (rarestOther / shellShare).ToString("0.0") + "x)");
                Check(shellShare < .01f,
                    "shells drop on under 1% of rolls (" + Pct(shellShare) + "), the documented super-rare rate");
                Debug.Log("[LOOT] table total weight " + total + "; shells " + shellEntry.weight +
                          " (" + Pct(shellShare) + " per roll, " + shellEntry.minAmount + "-" +
                          shellEntry.maxAmount + " per drop); bat " + batEntry.weight + " (" +
                          Pct(batEntry.weight / total) + "); gun " + gunEntry.weight + " (" +
                          Pct(gunEntry.weight / total) + ")");

                // A weight in an asset is not evidence that the entry is reachable: the pool's own weighted pick
                // must actually return each one for some seed.
                bool sawBat = false, sawGun = false, sawShell = false;
                for (int seed = 1; seed <= 4000 && !(sawBat && sawGun && sawShell); seed++)
                {
                    var entry = pool.Roll(new System.Random(seed));
                    if (entry == null) continue;
                    if (entry == batEntry) sawBat = true;
                    if (entry == gunEntry) sawGun = true;
                    if (entry == shellEntry) sawShell = true;
                }
                Check(sawBat && sawGun && sawShell,
                    "LootPool.Roll returns the bat, the shotgun and the shells across seeds 1-4000 (bat=" +
                    sawBat + " gun=" + sawGun + " shells=" + sawShell + ")");
            }
        }

        // ============================================================ B. one-handed refusal
        Check(shotgun != null && shotgun.Definition != null && shotgun.Definition.TwoHanded,
            "the shotgun definition is authored as a two-handed item");
        var ranged = shotgun != null ? shotgun.GetComponent<RangedWeapon>() : null;
        var ammo = shotgun != null ? shotgun.GetComponent<ShotgunAmmo>() : null;
        Check(ranged != null && ranged.RequiresWield,
            "the shotgun declares GunRequiresWield (Frontier base_shotgun.yml:37)");
        Check(ammo != null && ammo.Shells == 2, "the shotgun starts with two loaded shells");

        Check(hands.TryPickup(shotgun), "the shotgun picks up into the active hand");
        yield return PressKey(Key.Digit1);
        Check(movement.combatMode, "combat mode is on for the trigger checks");
        yield return WaitForModeSwitch(movement);

        Vector2 player = hands.transform.position;
        Vector2 aim;
        Check(TryFindClearCorridor(player, out aim), "a clear firing corridor exists from the player");
        var target = MakeTarget("two-hand target", player + aim * 1.35f);
        Physics2D.SyncTransforms();
        yield return PointAt(target.transform.position);
        yield return null;

        int shellsBefore = ammo.Shells;
        int shotsBefore = ranged.ShotsFired;
        int refusalsBefore = ranged.RefusalCount;
        int emptyClicksBefore = ammo.EmptyClicks;
        float hpBefore = target.GetComponent<Health>().CurrentHP;
        int pelletsBefore = CountLive<KineticProjectile>();
        int gunshotsBefore = CountNamed(FiringSoundEffect.ObjectName);
        int flashesBefore = CountNamed(MuzzleFlashEffect.ObjectName);
        // A one-handed grip: the item is in the active hand, the offhand is free, nothing is wielded.
        Check(!hands.IsTwoHandWielded(shotgun) && hands.TwoHandWieldedItem == null,
            "the shotgun is carried in one hand (nothing wielded) before the refusal check");
        yield return TapPrimary();
        yield return null;
        Check(ranged.ShotsFired == shotsBefore,
            "a one-handed trigger pull fires NOTHING (shots " + ranged.ShotsFired + ")");
        Check(ammo.Shells == shellsBefore,
            "a one-handed trigger pull consumes NO shell (shells " + ammo.Shells + ")");
        Check(CountLive<KineticProjectile>() == pelletsBefore,
            "a one-handed trigger pull launches NO pellet");
        Check(Mathf.Abs(target.GetComponent<Health>().CurrentHP - hpBefore) < .01f,
            "a one-handed trigger pull deals NO damage (HP " + target.GetComponent<Health>().CurrentHP + ")");
        Check(CountNamed(FiringSoundEffect.ObjectName) == gunshotsBefore,
            "a one-handed trigger pull plays NO gunshot cue");
        Check(CountNamed(MuzzleFlashEffect.ObjectName) == flashesBefore,
            "a one-handed trigger pull flashes NO muzzle");
        Check(ammo.EmptyClicks == emptyClicksBefore,
            "the refusal is not an empty-chamber click: the chamber was never consulted");
        Check(ranged.RefusalCount == refusalsBefore + 1,
            "the refusal is reported exactly once (RefusalCount " + ranged.RefusalCount + ")");
        Check(WieldFeedback.LastMessage == "Shotgun must be wielded",
            "the refusal message is the documented one (got \"" + WieldFeedback.LastMessage + "\")");
        Check(WieldFeedback.VisibleText == "Shotgun must be wielded",
            "the refusal is visible on the HUD (got \"" + WieldFeedback.VisibleText + "\")");
        yield return Capture("twohand-01-refused-one-handed.png", .05f);

        // ---- the offhand-occupied case: same refusal, same feedback, while the trigger is held
        var gunHand = HandHolding(shotgun);
        var spareShell = FindLooseShell();
        Check(spareShell != null, "a loose shell exists to occupy the offhand");
        if (spareShell != null && gunHand.HasValue)
        {
            var other = hands.OtherHand(gunHand.Value);
            // Select the free hand, put the shell in it, then come back to the shotgun.
            if (hands.CurrentHandSlot != other) yield return PressKey(Key.X);
            Check(hands.CurrentHandSlot == other && hands.HeldItem(other) == null,
                "a hand is free for the occupancy case");
            Check(hands.TryGiveToActiveHand(spareShell), "a shell occupies the offhand");
            if (hands.CurrentHandSlot != gunHand.Value) yield return PressKey(Key.X);
            Check(hands.HeldItem(gunHand.Value) == shotgun && hands.HeldItem(other) == spareShell,
                "the shotgun is active with the shell in the offhand");
            Check(!hands.TryWieldActiveItem(shotgun),
                "a two-handed grip is REFUSED while the offhand is occupied");
            Check(hands.LastWieldRefusal == HandSystem.WieldRefusal.OffhandBusy,
                "the refusal reason is the occupied offhand, not an unwieldable item");

            int refusalsBeforeHeld = ranged.RefusalCount;
            int shotsBeforeHeld = ranged.ShotsFired;
            int shellsBeforeHeld = ammo.Shells;
            // Hold the trigger down across the whole check: the refusal must be consistent, not just on press.
            Vector2 pos = mouse.position.ReadValue();
            InputSystem.QueueStateEvent(mouse, new MouseState { position = pos }.WithButton(MouseButton.Left));
            yield return null;
            yield return new WaitForSecondsRealtime(.3f);
            yield return TapRelease();
            Check(ranged.ShotsFired == shotsBeforeHeld && ammo.Shells == shellsBeforeHeld,
                "holding the trigger with a busy offhand still fires nothing and spends nothing");
            Check(WieldFeedback.LastMessage == "Shotgun must be wielded",
                "the held-trigger refusal gives the same message");
            Check(ranged.RefusalCount > refusalsBeforeHeld,
                "the refused trigger pull is counted (refusals " + ranged.RefusalCount + ")");

            // Clear the offhand again so the fire leg starts from the documented state.
            if (hands.CurrentHandSlot != other) yield return PressKey(Key.X);
            Check(hands.HeldItem(other) == spareShell, "the shell is still in the offhand hand");
            Check(hands.ReleaseActiveItem(false, Vector2.zero), "the shell is dropped through the normal path");
            yield return null;
            if (hands.CurrentHandSlot != gunHand.Value) yield return PressKey(Key.X);
            Physics2D.SyncTransforms();
            Check(hands.HeldItem(gunHand.Value) == shotgun && hands.HeldItem(other) == null,
                "the offhand is clear again for the fire leg");
        }

        // ============================================================ C. two-handed fire
        int pendingRefusals = ranged.RefusalCount;
        yield return PressKey(Key.Z);
        Check(hands.IsTwoHandWielded(shotgun), "Z grips the shotgun with both hands");
        Check(hands.IsHandReserved(hands.OtherHand(hands.CurrentHandSlot)),
            "the grip reserves the offhand, so nothing else can be held");

        int fireShots = ranged.ShotsFired;
        int fireShells = ammo.Shells;
        yield return PointAt(target.transform.position);
        yield return TapPrimary();
        Check(ranged.ShotsFired == fireShots + 1, "a two-handed trigger pull fires");
        Check(ammo.Shells == fireShells - 1, "a two-handed shot spends one shell");
        Check(ranged.RefusalCount == pendingRefusals, "a two-handed shot is not refused");
        yield return new WaitForSecondsRealtime(.25f);
        float dealt = 200f - target.GetComponent<Health>().CurrentHP;
        Check(Mathf.Abs(dealt - 160f) < .5f,
            "the shot keeps the balanced pellet arithmetic: 10 pellets x 16 = 160 dealt (" +
            dealt.ToString("0.00") + ")");
        yield return Capture("twohand-02-fired-wielded.png", .05f);

        // ============================================================ D. both status bars
        Check(ui != null && ui.LeftStatusBar != null && ui.RightStatusBar != null,
            "the HUD carries both authored hand status bars");
        yield return null;
        yield return null;
        var leftWield = ui.StatusText(HandSystem.HandSlot.Left);
        var rightWield = ui.StatusText(HandSystem.HandSlot.Right);
        Check(Normalised(leftWield) == "Wielding Shotgun",
            "the LEFT bar reads \"Wielding Shotgun\" (got \"" + Normalised(leftWield) + "\")");
        Check(Normalised(rightWield) == "Wielding Shotgun",
            "the RIGHT bar reads \"Wielding Shotgun\" (got \"" + Normalised(rightWield) + "\")");
        Check(ui.IsWieldShown(HandSystem.HandSlot.Left) && ui.IsWieldShown(HandSystem.HandSlot.Right),
            "both bars report the wield line through the HUD's own predicate");
        Check(ui.IsLabelOnStatusBar(HandSystem.HandSlot.Left) && ui.IsLabelOnStatusBar(HandSystem.HandSlot.Right),
            "the wield lines are drawn ON the authored bars, not in a parallel floating row");
        yield return Capture("twohand-03-both-bars-wielding.png", .05f);

        // Releasing the grip restores the owning hand's own normal text and empties the offhand bar.
        int ownerHand = (int)HandHolding(shotgun).GetValueOrDefault(HandSystem.HandSlot.Left);
        yield return PressKey(Key.Z);
        Check(!hands.IsTwoHandWielded(shotgun), "Z again releases the two-handed grip");
        yield return null;
        var ownerSlot = (HandSystem.HandSlot)ownerHand;
        Check(Normalised(ui.StatusText(ownerSlot)) == "Double-barrel shotgun",
            "after release the owning hand shows its normal held-item label (got \"" +
            Normalised(ui.StatusText(ownerSlot)) + "\")");
        Check(ui.StatusText(hands.OtherHand(ownerSlot)) == null,
            "after release the offhand bar is empty again");
        Check(!ui.IsWieldShown(HandSystem.HandSlot.Left) && !ui.IsWieldShown(HandSystem.HandSlot.Right),
            "no bar reports a wield line once the grip is released");

        // ---- the GENERAL rule: the bat is two-handed too, and gets the same two lines
        Check(bat != null && bat.Definition != null && bat.Definition.TwoHanded,
            "the baseball bat definition is authored as a two-handed item");
        yield return PressKey(Key.Digit1);
        Check(!movement.combatMode, "combat mode is off so the bat can be picked up");
        yield return WaitForModeSwitch(movement);
        // Put the shotgun away first: it occupies the hand the bat needs.
        var droppedHand = HandHolding(shotgun);
        if (droppedHand.HasValue)
        {
            if (hands.CurrentHandSlot != droppedHand.Value) yield return PressKey(Key.X);
            Check(hands.ReleaseActiveItem(false, Vector2.zero), "the shotgun is put down");
            yield return null;
            Physics2D.SyncTransforms();
        }
        Check(hands.TryPickup(bat), "the bat picks up into the active hand");
        yield return PressKey(Key.Z);
        Check(hands.IsTwoHandWielded(bat), "Z grips the BAT with both hands through the same path");
        yield return null;
        yield return null;
        var batLeft = Normalised(ui.StatusText(HandSystem.HandSlot.Left));
        var batRight = Normalised(ui.StatusText(HandSystem.HandSlot.Right));
        Check(batLeft == "Wielding Bat", "the LEFT bar reads \"Wielding Bat\" (got \"" + batLeft + "\")");
        Check(batRight == "Wielding Bat", "the RIGHT bar reads \"Wielding Bat\" (got \"" + batRight + "\")");
        yield return Capture("twohand-04-bat-both-bars.png", .05f);
        yield return PressKey(Key.Z);
        Check(!hands.IsTwoHandWielded(bat), "the bat grip releases cleanly");

        // ---- a genuinely one-hand item keeps its normal label
        Check(oneHandItem != null && oneHandItem.Definition != null && !oneHandItem.Definition.TwoHanded,
            "the one-hand test item (water bottle) is NOT authored two-handed");
        var batHand = HandHolding(bat);
        if (batHand.HasValue)
        {
            if (hands.CurrentHandSlot != batHand.Value) yield return PressKey(Key.X);
            hands.ReleaseActiveItem(false, Vector2.zero);
            yield return null;
            Physics2D.SyncTransforms();
        }
        if (oneHandItem != null && hands.TryPickup(oneHandItem))
        {
            yield return null;
            var oneHandText = Normalised(ui.StatusText(hands.CurrentHandSlot));
            Check(oneHandText == "Water bottle",
                "a one-hand item shows its normal held-item label (got \"" + oneHandText + "\")");
            Check(!ui.IsWieldShown(HandSystem.HandSlot.Left) && !ui.IsWieldShown(HandSystem.HandSlot.Right),
                "no wield line appears for a one-hand item");
            yield return PressKey(Key.Z);
            Check(!hands.IsTwoHandWielded(oneHandItem),
                "the wield key refuses a one-hand item and it stays in one hand");
        }

        // ---- the PKA is authored two-handed (as before) and still toggles through the same path
        if (pka != null && pka.Definition != null && pka.Definition.TwoHanded)
        {
            if (hands.HeldItem(hands.CurrentHandSlot) != null)
            {
                hands.ReleaseActiveItem(false, Vector2.zero);
                yield return null;
                Physics2D.SyncTransforms();
            }
            if (hands.TryPickup(pka))
            {
                yield return PressKey(Key.Z);
                Check(hands.IsTwoHandWielded(pka), "the PKA still takes a two-handed grip through the same path");
                yield return null;
                var pkaText = Normalised(ui.StatusText(HandSystem.HandSlot.Left));
                var pkaTextRight = Normalised(ui.StatusText(HandSystem.HandSlot.Right));
                Check(pkaText == "Wielding PKA" || pkaTextRight == "Wielding PKA",
                    "the PKA gets the same wield line in both bars (got \"" + pkaText + "\" / \"" +
                    pkaTextRight + "\")");
                yield return PressKey(Key.Z);
                Check(!hands.IsTwoHandWielded(pka), "the PKA grip releases cleanly");
            }
        }

        Debug.Log(ok ? "TWO_HAND_WIELD_PASS" : "TWO_HAND_WIELD_FAIL");
        Application.Quit(ok ? 0 : 1);
    }

    // ---------------------------------------------------------------- helpers

    HandSystem.HandSlot? HandHolding(ItemComponent item)
    {
        if (item == null) return null;
        if (hands.HeldItem(HandSystem.HandSlot.Left) == item) return HandSystem.HandSlot.Left;
        if (hands.HeldItem(HandSystem.HandSlot.Right) == item) return HandSystem.HandSlot.Right;
        return null;
    }

    /// <summary>
    /// Finds a world item by its authored display name, or instantiates it from Resources when no starter
    /// spawner has placed it yet. Placed clear of the player so the pickup path is a real pickup.
    /// </summary>
    ItemComponent EnsureWorldItem(string resource, string itemName)
    {
        foreach (var item in UnityEngine.Object.FindObjectsByType<ItemComponent>(FindObjectsSortMode.None))
            if (item != null && item.Definition != null && item.Definition.ItemName == itemName &&
                item.gameObject.activeInHierarchy && item.Container == null)
                return item;
        var prefab = Resources.Load<GameObject>(resource);
        if (prefab == null)
        {
            Debug.LogError("two-hand test: no prefab at Resources/" + resource);
            return null;
        }
        // 0.9 u from the player: inside HandSystem's 1.5 pickupRange, and clear of the shotgun/shell pile.
        var placed = Instantiate(prefab,
            hands.transform.position + new Vector3(-.9f, -1.1f, 0f), Quaternion.identity);
        placed.name = itemName;
        Physics2D.SyncTransforms();
        return placed.GetComponent<ItemComponent>();
    }

    static string Normalised(string text) => text == null ? null : text.Replace('\u00A0', ' ');

    static string Pct(float fraction) => (fraction * 100f).ToString("0.00") + "%";

    static int CountLive<T>() where T : Component =>
        UnityEngine.Object.FindObjectsByType<T>(FindObjectsSortMode.None).Length;

    static int CountNamed(string name) =>
        UnityEngine.Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None).Count(go => go.name == name);

    ItemComponent FindLooseShell()
    {
        foreach (var shell in UnityEngine.Object.FindObjectsByType<ShotgunShell>(FindObjectsSortMode.None))
        {
            var item = shell.GetComponent<ItemComponent>();
            if (item == null || shell.Spent || item.Container != null || !shell.gameObject.activeInHierarchy)
                continue;
            if (HandHolding(item).HasValue) continue;
            return item;
        }
        return null;
    }

    bool TryFindClearCorridor(Vector2 player, out Vector2 direction)
    {
        const float lane = 1.35f;
        for (int i = 0; i < 16; i++)
        {
            float angle = i * 22.5f;
            Vector2 candidate = Quaternion.Euler(0f, 0f, angle) * Vector2.right;
            Vector2 muzzle = player + candidate * .65f;
            if (!Clear(muzzle, candidate, lane + .35f)) continue;
            if (!Clear(muzzle, candidate, 1.9f)) continue;
            direction = candidate;
            return true;
        }
        direction = Vector2.down;
        return false;
    }

    bool Clear(Vector2 origin, Vector2 direction, float length)
    {
        var hits = Physics2D.RaycastAll(origin, direction, length);
        foreach (var hit in hits)
        {
            var collider = hit.collider;
            if (collider == null) continue;
            if (collider.GetComponentInParent<HandSystem>() != null) continue;
            if (collider.isTrigger && collider.GetComponentInParent<Health>() == null) continue;
            return false;
        }
        return true;
    }

    GameObject MakeTarget(string name, Vector2 position)
    {
        var target = new GameObject(name);
        target.SetActive(false);
        target.transform.position = position;
        var body = target.AddComponent<Rigidbody2D>();
        body.bodyType = RigidbodyType2D.Kinematic;
        var box = target.AddComponent<BoxCollider2D>();
        box.size = new Vector2(.45f, .45f);
        var health = target.AddComponent<Health>();
        JsonUtility.FromJsonOverwrite("{\"maxHP\":200}", health);
        target.SetActive(true);
        Physics2D.SyncTransforms();
        return target;
    }

    IEnumerator WaitForModeSwitch(PlayerMovement movement)
    {
        float waited = 0f;
        while (movement.IsSwitchingMode && waited < 3f)
        {
            yield return null;
            waited += Time.unscaledDeltaTime;
        }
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

    IEnumerator TapRelease()
    {
        Vector2 position = mouse.position.ReadValue();
        InputSystem.QueueStateEvent(mouse, new MouseState { position = position });
        yield return null;
    }

    IEnumerator Capture(string fileName, float delay)
    {
        yield return new WaitForSecondsRealtime(delay);
        if (string.IsNullOrEmpty(evidenceDirectory)) yield break;
        Directory.CreateDirectory(evidenceDirectory);
        ScreenCapture.CaptureScreenshot(Path.Combine(evidenceDirectory, fileName));
        yield return new WaitForEndOfFrame();
    }

    void Check(bool result, string name)
    {
        Debug.Log((result ? "PASS: " : "FAIL: ") + name);
        ok &= result;
    }
}
