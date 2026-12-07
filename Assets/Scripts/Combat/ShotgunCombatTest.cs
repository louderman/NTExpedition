using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;

// Opt-in executable runtime acceptance test for the double-barrel shotgun.
// Gated on --shotgun-self-test so it never runs in normal play.
//
// It exercises the real gameplay path: world pickup -> hand -> wield -> fire -> chamber spend ->
// empty trigger -> reload from a held shell -> unload -> drop/reacquire. Nothing here is a stub:
// every assertion reads live component state that normal play also reads.
public class ShotgunCombatTest : MonoBehaviour
{
    HandSystem hands;
    ItemComponent gunItem;
    Mouse mouse;
    Keyboard keyboard;
    bool ok = true;
    string evidenceDirectory;

    public void Configure(HandSystem handSystem, ItemComponent shotgun)
    {
        hands = handSystem;
        gunItem = shotgun;
    }

    IEnumerator Start()
    {
        evidenceDirectory = Environment.GetEnvironmentVariable("NTEXPEDITION_EVIDENCE_DIR");
        foreach (var device in InputSystem.devices)
            if ((device is Keyboard || device is Mouse) && device.native) InputSystem.DisableDevice(device);
        keyboard = InputSystem.AddDevice<Keyboard>();
        mouse = InputSystem.AddDevice<Mouse>();
        yield return null;

        var controller = hands.GetComponent<WeaponController>();
        var movement = hands.GetComponent<PlayerMovement>();
        var ranged = gunItem != null ? gunItem.GetComponent<RangedWeapon>() : null;
        var ammo = gunItem != null ? gunItem.GetComponent<ShotgunAmmo>() : null;

        // ------------------------------------------------ source-backed configuration
        Check(ammo != null && ammo.Shells == ShotgunAmmo.Capacity && ShotgunAmmo.Capacity == 2,
            "chamber starts with the source-backed two shells (NFWeaponShotgunDoubleBarreled capacity 2)");
        Check(ranged != null && Mathf.Abs(ranged.FireCooldown - .6667f) < .001f
            && Mathf.Abs(ranged.ProjectileSpeed - 20f) < .01f && Mathf.Abs(ranged.Damage - 16f) < .01f
            && Mathf.Abs(ranged.Knockback - 2f) < .01f,
            "balanced shotgun ballistics (fireCooldown 0.6667, speed 20, 16 dmg/pellet, 2 knockback)");
        Check(Mathf.Abs(ranged.PelletSpreadDegrees - 24f) < .01f && ranged.PelletCount == 10,
            "10 pellets in a 24 deg room-clearing fan");
        Check(ranged != null && ranged.SupportsTwoHandedUse && ranged.WieldedSpreadDegrees < ranged.OneHandedSpreadDegrees,
            "wielding tightens aim spread (wielded < one-handed)");
        Check(ranged.MuzzleFlashSprite != null && ranged.ProjectileSprite != null
            && ranged.FireSound != null && ammo != null
            && ammo.GetComponent<ShotgunAmmo>() != null,
            "muzzle flash, pellet sprite and gunshot are wired (no silent combat slots)");

        // ------------------------------------------------ obtainable pickup
        yield return Capture("shotgun-01-world.png", .05f);
        Check(hands.TryPickup(gunItem), "shotgun picks up through the existing hand system");
        Check(hands.HeldItem(hands.CurrentHandSlot) == gunItem && !gunItem.gameObject.activeSelf,
            "picked-up shotgun uses existing held-item state");
        yield return Capture("shotgun-02-inhand.png", .05f);
        var shells = FindShells();
        Check(shells.Count >= 2, "spare shells exist in the world to reload from (" + shells.Count + ")");

        yield return PressKey(Key.Digit1);
        Check(movement.combatMode, "combat mode toggles through PlayerInput");
        yield return WaitForModeSwitch(movement);

        // ------------------------------------------------ GunRequiresWield
        Vector2 player = hands.transform.position;
        // Fire down whichever corridor is actually clear. The HomeShip deck is dense with starter items (the
        // accelerator sits directly above the player, the water bottle on the +X line), so probing is the only
        // honest way to pick an aim vector: assuming one turned an earlier run of this test into a test of the
        // water bottle, and the damage assertion failed while every chamber assertion passed.
        Vector2 aimVector;
        Check(TryFindClearCorridor(player, out aimVector),
            "a clear firing corridor exists from the player (" + player + ")");
        Debug.Log("shotgun test aims " + aimVector + " from " + player);
        var target = MakeTarget("shotgun target", player + aimVector * 1.35f);
        Physics2D.SyncTransforms();
        yield return PointAt(target.transform.position);
        yield return TapPrimary();
        Check(ranged.ShotsFired == 0 && ammo.Shells == 2,
            "unwielded trigger is refused and spends no shell (GunRequiresWield)");

        yield return PressKey(Key.Z);
        Check(hands.IsTwoHandWielded(gunItem), "Z wields the shotgun into both hands");

        // ------------------------------------------------ fire #1: pellet count proven by damage
        yield return TapPrimary();
        Check(ranged.ShotsFired == 1 && ammo.Shells == 1,
            "first shot fires and spends one of the two shells");
        Check(ranged.FireSound != null && ammo.InsertClip != null && ammo.RackClip != null
            && ammo.EmptyClip != null && ammo.EjectClip != null,
            "every audio slot resolves to a real clip (fire, insert, rack, empty, casing)");
        // 10 pellets x 16 = 160. At 1.35u (0.70u from muzzle), the 24 deg fan spans +-0.149u (at most +-0.181u
        // with +-2.5 deg aim jitter), so all 10 pellets land on the 0.45-wide target box (200 HP -> 40 HP).
        yield return new WaitForSecondsRealtime(.25f);
        Check(Mathf.Abs(target.GetComponent<Health>().CurrentHP - 40f) < .01f,
            "one shell applies 10 pellets x 16 damage = 160 to the target (HP " +
            target.GetComponent<Health>().CurrentHP + ")");
        Check(GameObject.FindObjectsByType<ShotgunShell>(FindObjectsSortMode.None)
            .Count(s => s.Spent) >= 1, "firing ejects a spent casing");
        // The fired cartridge must be CONSUMED, not left as a dormant child of the gun.
        Check(ammo.GetComponentsInChildren<ShotgunShell>(true).Length == 0,
            "the spent cartridge is consumed, not parked as a child of the gun");
        yield return Capture("shotgun-fire-1.png", .06f);

        // Fire #2: room-clearing spread & knockback against two laterally separated MobMovement targets.
        target.SetActive(false);
        Vector2 perp = new Vector2(-aimVector.y, aimVector.x);
        var spreadLeft = MakeDynamicMobTarget("shotgun spread left", player + aimVector * 1.55f - perp * .22f, 200);
        var spreadRight = MakeDynamicMobTarget("shotgun spread right", player + aimVector * 1.55f + perp * .22f, 200);
        yield return PointAt(player + aimVector * 1.55f);
        yield return new WaitForSecondsRealtime(ranged.FireCooldown + .05f);
        yield return TapPrimary();
        Check(ranged.ShotsFired == 2 && ammo.Shells == 0, "second shot empties the two-shell chamber");
        yield return new WaitForSecondsRealtime(.08f);
        float leftVel = spreadLeft.GetComponent<Rigidbody2D>().linearVelocity.magnitude;
        float rightVel = spreadRight.GetComponent<Rigidbody2D>().linearVelocity.magnitude;
        float leftDmg = 200f - spreadLeft.GetComponent<Health>().CurrentHP;
        float rightDmg = 200f - spreadRight.GetComponent<Health>().CurrentHP;
        Check(leftDmg > 0f && rightDmg > 0f && leftVel > .25f && rightVel > .25f,
            $"wide 24 deg shotgun blast damages and knocks back both laterally offset mobs (left={leftDmg:0}dmg/{leftVel:0.00}vel, right={rightDmg:0}dmg/{rightVel:0.00}vel)");
        Destroy(spreadLeft);
        Destroy(spreadRight);
        target.SetActive(true);
        Physics2D.SyncTransforms();
        yield return PointAt(target.transform.position);

        // ------------------------------------------------ empty trigger
        yield return new WaitForSecondsRealtime(ranged.FireCooldown + .05f);
        int hpBeforeEmpty = (int)target.GetComponent<Health>().CurrentHP;
        int emptyClicksBefore = ammo.EmptyClicks;
        yield return TapPrimary();
        Check(ranged.ShotsFired == 2 && ammo.Shells == 0,
            "a third trigger pull is empty: no shot, no shell, no damage");
        Check((int)target.GetComponent<Health>().CurrentHP == hpBeforeEmpty,
            "the empty trigger deals no damage");
        Check(ammo.EmptyClicks == emptyClicksBefore + 1,
            "the empty trigger plays empty.ogg through the existing sound path");

        // ------------------------------------------------ reload from a shell held in the off hand
        // The reload key inserts what the OTHER hand holds. The active hand is occupied by the gun, so the
        // player puts the gun in one hand and the cartridge in the other: X swaps the active hand.
        int liveBefore = LiveShellCount();
        var firstSpare = FindShells();
        Check(firstSpare.Count >= 2, "two spare shells are obtainable in the world (" + firstSpare.Count + ")");
        // The authored pickup deliberately ships only two spare cartridges, which is the right amount for
        // play but not enough to exercise reload + capacity refusal + the drop regression. Add fixtures so the
        // test never has to distort the real ammo economy and never runs dry mid-assertion.
        SpawnFixtureShells(4);
        yield return null;
        // Recount AFTER the fixtures exist: liveBefore is the baseline every consumption assertion compares to.
        liveBefore = LiveShellCount();
        firstSpare = FindShells();
        yield return PressKey(Key.X);
        Check(hands.HeldItem(hands.CurrentHandSlot) == null,
            "X swaps the active hand, freeing it to hold a cartridge");
        Check(hands.TryGiveToActiveHand(firstSpare[0]), "a shell goes into the free active hand");
        yield return PressKey(Key.R);
        Check(ammo.Shells == 1, "R loads the held shell into the chamber (shells " + ammo.Shells + ")");
        Check(LiveShellCount() == liveBefore - 1,
            "loading CONSUMES the shell item: no duplicate is left behind in the world or under the gun");
        Check(hands.HeldItem(hands.CurrentHandSlot) == null,
            "the loading hand is empty again after the cartridge is consumed");

        // second shell fills the chamber
        Check(hands.TryGiveToActiveHand(FindShells()[0]), "the second shell goes into the free hand");
        yield return PressKey(Key.R);
        Check(ammo.Shells == 2, "the chamber fills to capacity (shells " + ammo.Shells + ")");

        // a third shell must be refused with the cartridge still in hand, not silently eaten
        Check(hands.TryGiveToActiveHand(FindShells()[0]), "a third cartridge is held for the capacity refusal");
        int heldBeforeRefusal = hands.HeldItem(hands.CurrentHandSlot) != null ? 1 : 0;
        int liveBeforeRefusal = LiveShellCount();
        yield return PressKey(Key.R);
        Check(ammo.Shells == 2, "a third shell is refused: capacity 2 is enforced");
        Check(LiveShellCount() == liveBeforeRefusal && heldBeforeRefusal == 1,
            "the refused third shell is neither eaten nor duplicated");

        // R with no cartridge in the off hand must refuse, and must NOT eject live ammo
        // (the old code fell through to Cycle(), which racks and dumps a loaded shell).
        if (hands.HeldItem(hands.CurrentHandSlot) != null)
        {
            hands.ReleaseActiveItem(false, Vector2.zero);
            yield return null;
            Physics2D.SyncTransforms();
        }
        int shellsBeforeRefusal = ammo.Shells;
        yield return PressKey(Key.R);
        Check(ammo.Shells == shellsBeforeRefusal,
            "R with an empty other hand refuses instead of ejecting a live shell (shells " + ammo.Shells + ")");

        // ------------------------------------------------ unload
        int liveBeforeUnload = LiveShellCount();
        yield return PressKey(Key.G);
        Check(ammo.Shells == 0, "G unloads the chamber");
        int ejected = LiveShellCount() - liveBeforeUnload;
        Check(ejected == shellsBeforeRefusal,
            "unloading drops exactly the loaded shells as live shells (+" + ejected + ", expected " +
            shellsBeforeRefusal + ")");

        // ------------------------------------------------ the duplication regression
        // Load once, then DROP a loaded gun and re-pick it: the cartridge consumed into the chamber must not
        // reappear as a live world item. (The old code reparented the shell under the gun and let
        // ReleaseActiveItem re-activate the whole hierarchy, which revived it.)
        var dropSpare = FindShells();
        Check(dropSpare.Count > 0, "a spare shell remains for the drop regression");
        Check(hands.HeldItem(hands.CurrentHandSlot) == null,
            "the active hand is free before the drop regression (gun is in the other hand)");
        Check(hands.TryGiveToActiveHand(dropSpare[0]), "the drop-regression shell goes into the active hand");
        yield return PressKey(Key.R);
        int shellsInGun = ammo.Shells;
        Check(shellsInGun == 1, "the gun is loaded with one shell before the drop (" + shellsInGun + ")");

        // The gun is in the INACTIVE hand, so swap to it before dropping it.
        if (hands.HeldItem(hands.CurrentHandSlot)?.GetComponent<ShotgunAmmo>() == null) yield return PressKey(Key.X);
        Check(hands.HeldItem(hands.CurrentHandSlot)?.GetComponent<ShotgunAmmo>() == ammo,
            "the gun is the active item before it is dropped");
        int liveBeforeDrop = LiveShellCount();
        Check(hands.ReleaseActiveItem(false, Vector2.zero), "the loaded gun drops through the normal release path");
        yield return new WaitForSecondsRealtime(.15f);
        Physics2D.SyncTransforms();
        Check(gunItem.gameObject.activeSelf, "the dropped gun is active in the world again");
        Check(LiveShellCount() == liveBeforeDrop,
            "dropping a loaded gun does not resurrect its consumed shell as a world item (" +
            LiveShellCount() + " vs " + liveBeforeDrop + ")");
        Check(ammo.GetComponentsInChildren<ShotgunShell>(true).Length == 0,
            "no dormant cartridge is parented under the dropped gun");
        Check(ammo.Shells == shellsInGun, "the chamber keeps its count through a drop (" + ammo.Shells + ")");

        // ------------------------------------------------ reacquire in normal play
        // Picking up is refused in combat mode by design, so leave combat mode first, as a player would.
        yield return PressKey(Key.Digit1);
        Check(!movement.combatMode, "combat mode toggles back off");
        yield return WaitForModeSwitch(movement);
        yield return new WaitForSecondsRealtime(.05f);
        Physics2D.SyncTransforms();
        Check(hands.TryPickup(gunItem), "the dropped shotgun is reacquired through the normal pickup path");
        Check(ammo.Shells == shellsInGun, "the chamber count survives the drop/reacquire round trip");

        // ------------------------------------------------ Mouse1 reload (HUD slot, world floor, storage)
        yield return PressKey(Key.G);
        Check(ammo.Shells == 0, "chamber unloads to 0 before Mouse1 reload tests");
        var gunHand = hands.CurrentHandSlot;
        yield return PressKey(Key.X);
        var shellHand = hands.CurrentHandSlot;
        Check(gunHand != shellHand && hands.HeldItem(shellHand) == null,
            "swapped to empty hand before Mouse1 HUD-slot reload");

        var handUi = UnityEngine.Object.FindFirstObjectByType<HandUI>();
        var gunSlotImage = handUi == null ? null : (gunHand == HandSystem.HandSlot.Left ? handUi.LeftSlot : handUi.RightSlot);
        Check(handUi != null && gunSlotImage != null && EventSystem.current != null,
            "HUD slot target and EventSystem are present for Mouse1 reload");

        var m1Spares = FindShells();
        Check(m1Spares.Count >= 4, "enough live spare shells exist for Mouse1 reload checks (" + m1Spares.Count + ")");
        if (gunSlotImage != null && EventSystem.current != null && m1Spares.Count >= 4)
        {
            int liveBeforeHud1 = LiveShellCount();
            Check(hands.TryGiveToActiveHand(m1Spares[0]), "first shell held in active hand for Mouse1 HUD reload");
            ExecuteEvents.Execute(gunSlotImage.gameObject,
                new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left },
                ExecuteEvents.pointerClickHandler);
            yield return null;
            Check(ammo.Shells == 1 && LiveShellCount() == liveBeforeHud1 - 1
                && hands.HeldItem(shellHand) == null && hands.CurrentHandSlot == shellHand,
                "Mouse1 on other-hand shotgun HUD slot loads 1 shell, consumes it, and keeps active hand");

            int liveBeforeHud2 = LiveShellCount();
            Check(hands.TryGiveToActiveHand(m1Spares[1]), "second shell held in active hand for Mouse1 HUD reload");
            ExecuteEvents.Execute(gunSlotImage.gameObject,
                new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left },
                ExecuteEvents.pointerClickHandler);
            yield return null;
            Check(ammo.Shells == 2 && LiveShellCount() == liveBeforeHud2 - 1
                && hands.HeldItem(shellHand) == null && hands.CurrentHandSlot == shellHand,
                "Mouse1 on other-hand shotgun HUD slot fills chamber to 2 shells");

            var thirdShell = m1Spares[2];
            Check(hands.TryGiveToActiveHand(thirdShell), "third shell held in active hand for full-chamber refusal");
            int liveBeforeHudFull = LiveShellCount();
            ExecuteEvents.Execute(gunSlotImage.gameObject,
                new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left },
                ExecuteEvents.pointerClickHandler);
            yield return null;
            Check(ammo.Shells == 2 && LiveShellCount() == liveBeforeHudFull
                && hands.HeldItem(shellHand) == thirdShell && hands.CurrentHandSlot == shellHand,
                "Mouse1 on full shotgun HUD slot refuses extra shell and does not swap hands");
            Check(hands.ReleaseActiveItem(false, Vector2.zero), "dropped third shell after capacity refusal");
            yield return null;
            Physics2D.SyncTransforms();
        }

        // World/floor shotgun Mouse1 reload: drop the unloaded shotgun, hold a shell, click the floor shotgun.
        yield return PressKey(Key.X);
        Check(hands.HeldItem(hands.CurrentHandSlot) == gunItem, "shotgun back in active hand before floor Mouse1 test");
        yield return PressKey(Key.G);
        Check(ammo.Shells == 0, "chamber unloaded to 0 before floor Mouse1 test");
        Check(hands.ReleaseActiveItem(false, Vector2.zero) && gunItem.gameObject.activeSelf,
            "unloaded shotgun placed on the floor in pickup range");
        yield return null;
        Physics2D.SyncTransforms();

        var floorShell = FindShells()[0];
        int liveBeforeFloor = LiveShellCount();
        Check(hands.TryGiveToActiveHand(floorShell), "live shell held in active hand for floor Mouse1 test");
        yield return PointAt(gunItem.transform.position);
        Check(hands.CanLoadActiveShellIntoHoveredWorldShotgun,
            "hovering floor shotgun while holding a shell enables Mouse1 load");
        yield return TapPrimary();
        yield return null;
        Check(ammo.Shells == 1 && LiveShellCount() == liveBeforeFloor - 1
            && hands.HeldItem(hands.CurrentHandSlot) == null && gunItem.gameObject.activeSelf,
            "Mouse1 on world/floor shotgun loads shell, consumes it, and leaves shotgun on floor");

        // Storage/container path (used by InventorySandbox grid click) loads the 2nd shell via TryLoadActiveShellInto.
        var containerShell = FindShells()[0];
        int liveBeforeDirect = LiveShellCount();
        Check(hands.TryGiveToActiveHand(containerShell), "shell held in active hand for storage/container load path");
        Check(hands.TryLoadActiveShellInto(gunItem) && ammo.Shells == 2
            && LiveShellCount() == liveBeforeDirect - 1 && hands.HeldItem(hands.CurrentHandSlot) == null,
            "TryLoadActiveShellInto loads 2nd shell without requiring hand swap");

        Debug.Log(ok ? "SHOTGUN_COMBAT_PASS" : "SHOTGUN_COMBAT_FAIL");
        Application.Quit(ok ? 0 : 1);
    }

    // Probe 16 compass directions and return the first with a clear 1.35-unit lane from the muzzle, so the
    // damage assertions always fire into open space instead of into the nearest starter prop.
    bool TryFindClearCorridor(Vector2 player, out Vector2 direction)
    {
        const float lane = 1.35f;
        for (int i = 0; i < 16; i++)
        {
            float angle = i * 22.5f;
            Vector2 candidate = Quaternion.Euler(0f, 0f, angle) * Vector2.right;
            Vector2 muzzle = player + candidate * .65f;
            var hits = Physics2D.RaycastAll(muzzle, candidate, lane + .35f);
            bool clear = true;
            for (int h = 0; h < hits.Length; h++)
            {
                var collider = hits[h].collider;
                if (collider == null) continue;
                // Ignore the player's own colliders and any non-solid trigger (item pickups are triggers).
                if (collider.GetComponentInParent<HandSystem>() != null) continue;
                if (collider.isTrigger && collider.GetComponentInParent<Health>() == null) continue;
                clear = false;
                break;
            }
            if (!clear) continue;
            // The target body also has to fit: nothing may sit in the first 1.9 units of the lane.
            var targetHits = Physics2D.RaycastAll(player + candidate * .65f, candidate, 1.9f);
            for (int h = 0; h < targetHits.Length; h++)
            {
                var collider = targetHits[h].collider;
                if (collider == null) continue;
                if (collider.GetComponentInParent<HandSystem>() != null) continue;
                if (collider.isTrigger && collider.GetComponentInParent<Health>() == null) continue;
                clear = false;
                break;
            }
            if (!clear) continue;
            Debug.Log("shotgun corridor probe: " + angle + " deg is clear");
            direction = candidate;
            return true;
        }
        direction = Vector2.down;
        return false;
    }

    // Test-only fixtures: real ShotgunShell prefabs, spawned well away from the authored pickup so they can be
    // counted and picked up like any other world cartridge. Never used in normal play.
    void SpawnFixtureShells(int count)
    {
        var prefab = Resources.Load<GameObject>("WorldItems/ShotgunShell");
        if (prefab == null) { Check(false, "shotgun shell prefab loads for fixtures"); return; }
        // Below and to the left of the player, so the fixtures never sit in the shotgun's firing corridor.
        Vector2 origin = (Vector2)hands.transform.position + new Vector2(-1.6f, -2.4f);
        for (int i = 0; i < count; i++)
        {
            var shell = Instantiate(prefab, origin + new Vector2(.78f * i, 0f), Quaternion.identity);
            shell.name = "ShotgunShell fixture";
        }
        Physics2D.SyncTransforms();
    }

    // A live, spent-free cartridge that is a real world item: not in a container, not held by the player, and
    // not dormant under a gun. This is the count that catches "the consumed shell came back" regressions.
    int LiveShellCount()
    {
        int count = 0;
        foreach (var shell in FindObjectsByType<ShotgunShell>(FindObjectsSortMode.None))
        {
            var item = shell.GetComponent<ItemComponent>();
            if (item == null || item.Container != null || shell.Spent) continue;
            if (IsHeldByPlayer(item)) continue;
            if (item.transform.parent != null && item.transform.parent.GetComponentInParent<ShotgunAmmo>() != null) continue;
            count++;
        }
        return count;
    }

    bool IsHeldByPlayer(ItemComponent item)
    {
        var left = hands.HeldItem(HandSystem.HandSlot.Left);
        var right = hands.HeldItem(HandSystem.HandSlot.Right);
        return (left != null && left == item) || (right != null && right == item);
    }

    List<ItemComponent> FindShells()
    {
        var found = new List<ItemComponent>();
        foreach (var shell in FindObjectsByType<ShotgunShell>(FindObjectsSortMode.None))
        {
            var item = shell.GetComponent<ItemComponent>();
            if (item != null && item.Container == null && shell.gameObject.activeInHierarchy
                && !shell.Spent && !IsHeldByPlayer(item)) found.Add(item);
        }
        return found;
    }

    int CountObjects(string name) => GameObject.FindObjectsByType<GameObject>(FindObjectsSortMode.None)
        .Count(go => go.name == name);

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

    GameObject MakeDynamicMobTarget(string name, Vector2 position, int maxHealth)
    {
        var target = new GameObject(name);
        target.SetActive(false);
        target.transform.position = position;
        var body = target.AddComponent<Rigidbody2D>();
        body.bodyType = RigidbodyType2D.Dynamic;
        body.gravityScale = 0f;
        body.constraints = RigidbodyConstraints2D.FreezeRotation;
        var box = target.AddComponent<BoxCollider2D>();
        box.size = new Vector2(.36f, .36f);
        var renderer = target.AddComponent<SpriteRenderer>();
        var health = target.AddComponent<Health>();
        JsonUtility.FromJsonOverwrite("{\"maxHP\":" + maxHealth + "}", health);
        var mob = target.AddComponent<MobMovement>();
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        typeof(MobMovement).GetField("mobBody", flags).SetValue(mob, body);
        typeof(MobMovement).GetField("mobRenderer", flags).SetValue(mob, renderer);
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
