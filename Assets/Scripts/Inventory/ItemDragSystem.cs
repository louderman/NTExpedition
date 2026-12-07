using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

// SS14-style pulling: Ctrl + left-click takes hold of a world item without putting it in a hand, so both
// hands stay free while the item is dragged around. The item keeps trailing the player on a leash, and the
// right mouse button reels it in toward the cursor, clamped to that same leash radius.
//
// Nothing is reparented, stored or deactivated while a drag is running: the item stays an ordinary world
// ItemComponent the whole time, which is what lets the hand system, the throw system and the portal carry
// keep treating it normally. Dropping only forgets the reference - the item is already where it should be.
//
// The same drag can also take hold of a world FIXTURE (IDragTarget) that is not an item at all - the
// authored StorageCrate. Those objects get the leash, the pull and the collision sweep and nothing else:
// they are never picked up, stored, thrown or carried through a portal, because every one of those paths is
// typed on ItemComponent and a fixture deliberately has none. Drag eligibility is therefore separate from
// item pickup, not a second route into it.
//
// While a FIXTURE is held, the right button steers it toward the cursor (same cursor projection, same leash
// clamp, same movement sweep) and the hand the drag was started from is booked as occupied for the duration:
// the steer only ticks while that hand is still the selected one and the player is not in combat mode, and a
// fresh right-button press is required once either gate has closed, so an interrupted hold cannot leak
// movement. The booking is a hand-level transient - no item is created or moved - and it is released with the
// drag, on teardown, and by the existing portal release (PlayerLoadoutCarry.CaptureDragged -> Drop).
public class ItemDragSystem : MonoBehaviour
{
    [SerializeField] private float grabRange = 2f;        // how far a Ctrl+click reaches, measured like HandSystem.IsInRange
    [SerializeField] private float maxDragRadius = 2.5f;  // leash: the dragged item is never left further out than this
    [SerializeField] private float followSpeed = 8f;      // units/second the item is reeled in once it hits the leash
    [SerializeField] private float pullSpeed = 7f;        // units/second while the right button pulls it toward the cursor

    private HandSystem hands;
    private PlayerMovement movement;
    private Rigidbody2D body;
    private ItemComponent dragged;
    private IDragTarget draggedTarget;
    private bool pulling;
    // True only for a crate grabbed by holding the right mouse button; releasing it drops that crate.
    private bool rightClickCrateGrab;
    // Steering state. `pullInputHeld` is the raw right-button state; `steerArmed` records that a press
    // arrived while the steering gate was open, and `steerHand` is the hand a FIXTURE drag was started from.
    // Steering only ticks when all three line up, so an interrupted hold cannot resume on its own.
    private bool pullInputHeld;
    private bool steerArmed;
    private HandSystem.HandSlot? steerHand;
    // The hand the CURRENT drag is anchored to, for both kinds: a fixture drag's steering hand, or the
    // selected hand an item was taken hold of from. Presentation only - the HUD reads it to put the drag
    // indicator on the right slot. An item drag deliberately books NO hand (hand eligibility is unchanged).
    private HandSystem.HandSlot? dragHand;

    // World fixtures that can be pulled around but are not items. They register on enable, so this list holds
    // whatever the loaded scene contains and nothing more; the crate's scene unload clears it again.
    static readonly List<IDragTarget> fixtures = new List<IDragTarget>();

    public static void RegisterFixture(IDragTarget target)
    {
        if (target != null && !fixtures.Contains(target)) fixtures.Add(target);
    }

    public static void UnregisterFixture(IDragTarget target) { fixtures.Remove(target); }

    /// <summary>Registration check, used by the crate-drag regression observer to prove the wiring.</summary>
    public static bool IsFixtureRegistered(IDragTarget target)
    {
        return target != null && fixtures.Contains(target);
    }

    public ItemComponent DraggedItem => dragged;
    public IDragTarget DraggedTarget => draggedTarget;
    public bool IsDragging => dragged != null || draggedTarget != null;
    public float MaxDragRadius => maxDragRadius;

    /// <summary>True while the right button is actually moving the drag toward the cursor (the gate is open).</summary>
    public bool IsSteering => pulling;
    /// <summary>The hand a fixture drag was started from, or null when no fixture drag has captured one.</summary>
    public HandSystem.HandSlot? SteeringHand => steerHand;

    /// <summary>
    /// The hand the current drag belongs to, whichever kind it is (a fixture drag's steering hand, or the
    /// hand selected when a loose item was taken hold of). Null when nothing is dragging. The `[Drag]` log
    /// lines and the hand status hotbar use it to show the drag on the corresponding slot.
    /// </summary>
    public HandSystem.HandSlot? DragHand => IsDragging ? dragHand : null;

    // Name of whatever is being dragged, for the log lines and for the portal release message.
    public string DraggedLabel => dragged != null ? dragged.name
        : (draggedTarget != null ? draggedTarget.DragLabel : "nothing");

    /// <summary>
    /// Authored display name of the current drag, for the hand status hotbar and the log lines: an item's
    /// ItemName, or a fixture's own DragDisplayName. Null when nothing is dragging.
    /// </summary>
    public string DraggedDisplayName => dragged != null ? ItemDisplayName(dragged)
        : (draggedTarget != null ? draggedTarget.DragDisplayName : null);

    /// <summary>The authored display name the HUD shows for an item (falls back to the object name).</summary>
    public static string ItemDisplayName(ItemComponent item)
    {
        if (item == null) return null;
        return item.Definition != null && !string.IsNullOrEmpty(item.Definition.ItemName)
            ? item.Definition.ItemName : item.name;
    }

    // The current drag, whichever kind it is; the leash, the pull and the sweep are shared by both.
    Transform DraggedTransform => dragged != null ? dragged.transform
        : (draggedTarget != null ? draggedTarget.DragTransform : null);

    Collider2D DraggedCollider => dragged != null ? dragged.GetComponent<Collider2D>()
        : (draggedTarget != null ? draggedTarget.DragCollider : null);

    void Awake()
    {
        hands = GetComponent<HandSystem>();
        movement = GetComponent<PlayerMovement>();
        body = GetComponent<Rigidbody2D>();
    }

    // Ctrl is the modifier that turns a click into a drag. For a LOOSE ITEM drag, letting go of Ctrl drops the
    // item even though no input action fires for the modifier itself. A FIXTURE (crate) drag is a toggle
    // instead: Ctrl + left-click takes hold, releasing Ctrl or the mouse button keeps it, and a second
    // Ctrl + left-click on the held crate lets go (see ToggleOffAt). Polled per frame, like the other
    // keyboard checks in this project (PlayerMovement.ProcessFacing, ScenePortal.Update).
    public static bool CtrlHeld => Keyboard.current != null &&
        (Keyboard.current.leftCtrlKey.isPressed || Keyboard.current.rightCtrlKey.isPressed);

    // A toggled fixture drag is no longer ended by the modifier, so it needs its own "lost it" rule: once the
    // crate is left further away than the leash plus one reach (e.g. snagged behind a wall the sweep will not
    // pass), the hold breaks and the hand booking is freed instead of staying occupied out of sight.
    float GrabDistance => GameplaySettings.Interaction?.grabDistance ?? grabRange;
    float FixtureGrabDistance => GameplaySettings.Interaction?.crateGrabDistance ?? 1.25f;
    float FixtureBreakDistance => maxDragRadius + FixtureGrabDistance;

    void Update()
    {
        // A destroyed crate: the interface reference is not Unity-null-aware, so test the object side and
        // run the full Drop (which frees the hand booking) rather than the bare reset below.
        if (draggedTarget != null && !Alive(draggedTarget)) { Drop(); return; }
        if (!IsDragging) { pulling = false; pullInputHeld = false; steerArmed = false; return; }   // Unity's null check also covers a destroyed item
        if (Time.timeScale == 0f) return;
        if ((movement != null && movement.IsSwitchingMode) ||
            (dragged != null && !CtrlHeld) || !CanKeepDragging()) { Drop(); return; }


        // Re-checked every frame, before the move: entering combat or switching away from the hand that began
        // a fixture drag ends the steer for the rest of the hold, so no stale movement keeps leaking through.
        RefreshSteering();

        Vector2 player = transform.position;
        Vector2 item = DraggedTransform.position;
        Vector2 target = item;

        if (pulling && TryCursorWorld(out Vector2 cursor))
        {
            // Pull toward the cursor, but never past the leash: the clamp is what keeps a dragged item
            // within a limited range of the player.
            target = player + Vector2.ClampMagnitude(cursor - player, maxDragRadius);
        }
        else if (Vector2.Distance(item, player) > maxDragRadius)
        {
            // Idle drag: the item stays where it was until the player walks far enough to pull the leash.
            target = player + (item - player).normalized * maxDragRadius;
        }

        var settings = GameplaySettings.Interaction;
        bool draggingCrate = draggedTarget is StorageCrate;
        float speed = pulling ? pullSpeed : followSpeed;
        if (draggingCrate && settings != null) speed = settings.crateDraggingSpeed;
        Vector2 next = Vector2.MoveTowards(item, target, speed * Time.deltaTime);
        if (next != item) DraggedTransform.position = Sweep(item, next);

        if (draggingCrate && settings != null) RotateCrate(settings.crateRotationSpeed);
    }

    void RotateCrate(float degreesPerSecond)
    {
        var keyboard = Keyboard.current;
        if (keyboard == null || degreesPerSecond <= 0f || ExpeditionMenu.PointerOverInterface()) return;
        int direction = (keyboard.jKey.isPressed ? 1 : 0) - (keyboard.lKey.isPressed ? 1 : 0);
        if (direction == 0) return;

        var target = DraggedTransform;
        Quaternion previous = target.rotation;
        target.Rotate(0f, 0f, direction * degreesPerSecond * Time.deltaTime);
        Physics2D.SyncTransforms();
        var hits = new System.Collections.Generic.List<Collider2D>();
        var filter = new ContactFilter2D { useTriggers = false };
        DraggedCollider.Overlap(filter, hits);
        foreach (var hit in hits)
        {
            if (hit.transform.IsChildOf(target)) continue;
            target.rotation = previous;
            Physics2D.SyncTransforms();
            break;
        }
    }

    // Scene unload / disable: forget the drag silently, the target belongs to the outgoing scene - and free
    // the hand booking with it, so a torn-down drag cannot leave a hand occupied.
    void OnDisable()
    {
        dragged = null;
        draggedTarget = null;
        pulling = false;
        pullInputHeld = false;
        steerArmed = false;
        steerHand = null;
        dragHand = null;
        rightClickCrateGrab = false;
        if (hands != null) hands.ClearDragReservation();
    }

    /// <summary>
    /// Ctrl + left-click entry point. Grabs whatever is under the cursor (an item or a world fixture), or
    /// failing that the nearest grabbable thing within grabRange, so a click just off a small sprite still
    /// works.
    /// </summary>
    public bool TryGrab(Vector2 screenPosition)
    {
        if (Time.timeScale == 0f || IsDragging || !CtrlHeld) return false;
        var pick = PickTarget(screenPosition != Vector2.zero ? screenPosition : CursorScreen());
        return pick.Item != null ? BeginDrag(pick.Item)
            : (pick.Target != null && BeginTargetDrag(pick.Target));
    }

    /// <summary>
    /// Starts a crate drag from a right-click directly on the crate. Unlike Ctrl+left-click, this is a
    /// hold-to-drag interaction: ActionManager drops the crate when the right button is released.
    /// </summary>
    public bool TryGrabCrate(Vector2 screenPosition)
    {
        if (Time.timeScale == 0f || IsDragging || Camera.main == null || ExpeditionMenu.PointerOverInterface())
            return false;

        Vector2 world = ToWorld(screenPosition != Vector2.zero ? screenPosition : CursorScreen());
        IDragTarget best = null;
        int bestOrder = int.MinValue;

        foreach (var fixture in fixtures)
        {
            if (!(fixture is StorageCrate) || !CanGrabTarget(fixture)) continue;
            var collider = fixture.DragCollider;
            if (collider == null || !collider.OverlapPoint(world)) continue;

            var component = fixture as Component;
            var renderer = component != null ? component.GetComponent<SpriteRenderer>() : null;
            int order = renderer != null ? renderer.sortingOrder : 0;
            if (best == null || order > bestOrder)
            {
                best = fixture;
                bestOrder = order;
            }
        }

        if (!BeginTargetDrag(best)) return false;
        rightClickCrateGrab = true;
        return true;
    }

    /// <summary>Starts dragging an already chosen item (also used when a portal restores a dragged item).</summary>
    public bool BeginDrag(ItemComponent item)
    {
        if (!CanGrab(item)) return false;
        dragged = item;
        draggedTarget = null;
        // An item drag keeps the original pull: no hand is captured and no hand is booked, so hand
        // eligibility is untouched. The SELECTED hand is recorded for presentation only, so the status
        // hotbar shows the drag on the corresponding slot.
        steerHand = null;
        dragHand = hands != null ? hands.CurrentHandSlot : (HandSystem.HandSlot?)null;
        steerArmed = pullInputHeld;
        pulling = steerArmed && SteeringGateOpen();
        Debug.Log($"[Drag] grabbed {item.name} ({item.Definition.name}) as \"{DraggedDisplayName}\" on hand {(dragHand.HasValue ? dragHand.Value.ToString() : "none")}");

        return true;
    }

    /// <summary>
    /// Takes hold of a world fixture such as the storage crate. It is deliberately not an ItemComponent and
    /// gains no item behaviour: it is never in a hand, never in a container, never thrown, never carried
    /// through a portal. Only the leash, the pull and the collision sweep below apply to it.
    /// </summary>
    public bool BeginTargetDrag(IDragTarget target)
    {
        if (!CanGrabTarget(target)) return false;
        rightClickCrateGrab = false;
        dragged = null;
        draggedTarget = target;
        // The hand that started the drag becomes the steering hand: it is booked as occupied for the whole
        // drag, and the steer only ticks while that same hand is still the selected one. Switching hands does
        // NOT move the booking, so the steer simply stops until the original hand is selected again.
        steerHand = hands != null ? hands.CurrentHandSlot : (HandSystem.HandSlot?)null;
        dragHand = steerHand;
        // The booking carries the fixture's own authored sprite, so the HUD can show a recognisable crate
        // icon on the occupied hand instead of text only, plus its authored display name for the
        // "Dragging crate" label.
        if (hands != null && steerHand.HasValue) hands.ReserveDragHand(steerHand.Value, target.DragIcon, target.DragDisplayName);

        steerArmed = pullInputHeld;
        pulling = steerArmed && SteeringGateOpen();
        Debug.Log($"[Drag] grabbed fixture {target.DragLabel} (world object, not an item)" +
                  (steerHand.HasValue ? $"; steering hand {steerHand.Value}" : ""));
        return true;
    }

    /// <summary>Lets go where the target is. The target itself is untouched.</summary>
    public void Drop()
    {
        if (dragged != null || Alive(draggedTarget))
            Debug.Log($"[Drag] dropped {DraggedLabel} at {DraggedTransform.position}");
        else if (draggedTarget != null)
            Debug.Log("[Drag] dropped a fixture that no longer exists (destroyed / unloaded)");

        dragged = null;
        draggedTarget = null;
        rightClickCrateGrab = false;
        pulling = false;
        pullInputHeld = false;
        steerArmed = false;
        steerHand = null;
        dragHand = null;
        // Letting go of the fixture frees the hand it occupied (a no-op for an item drag, which never booked one).
        if (hands != null) hands.ClearDragReservation();
    }

    /// <summary>
    /// The drag-grab button (left mouse) pressed while something is already held. A loose item keeps its
    /// original behaviour: the (Ctrl+)click lets it go. A FIXTURE drag is a toggle: only Ctrl + left-click
    /// ON the held crate lets go; a plain click, or a Ctrl+click anywhere else, leaves the hold untouched
    /// (and grabs nothing new, since only one drag runs at a time). Returns true when the drag was released.
    /// </summary>
    public bool HandleGrabPressWhileDragging(Vector2 screenPosition)
    {
        if (!IsDragging) return false;
        if (dragged != null) { Drop(); return true; }
        if (!CtrlHeld) return false;
        var collider = Alive(draggedTarget) ? draggedTarget.DragCollider : null;
        if (collider != null && !collider.OverlapPoint(ToWorld(screenPosition != Vector2.zero ? screenPosition : CursorScreen())))
        {
            Debug.Log($"[Drag] Ctrl+click off {DraggedLabel}: hold kept (Ctrl+click the crate itself to let go)");
            return false;
        }
        Drop();
        return true;
    }

    /// <summary>
    /// Right mouse button. A press steers the drag toward the current cursor position; releasing stops the
    /// steer and keeps the drag. A press that arrives while the gate is shut is deliberately NOT remembered:
    /// the gate has to be open and a fresh press delivered, so an interrupted hold cannot resume by itself.
    /// </summary>
    public void SetPull(bool value)
    {
        pullInputHeld = value;
        if (!value)
        {
            steerArmed = false;
            pulling = false;
            if (rightClickCrateGrab) Drop();
            return;
        }
        if (IsDragging && SteeringGateOpen()) { steerArmed = true; pulling = true; }
        else { steerArmed = false; pulling = false; }
    }

    // The steering gate. A fixture (crate) drag is steered only from the hand that began it, and only outside
    // combat mode - the project's hands-busy state. An item drag keeps the original ungated pull, so existing
    // loose-item dragging is unchanged.
    bool SteeringGateOpen()
    {
        if (draggedTarget == null) return true;
        if (movement != null && movement.combatMode) return false;
        if (hands == null || !steerHand.HasValue) return true;
        return hands.CurrentHandSlot == steerHand.Value;
    }

    // Called every frame and on every press/release: once the gate shuts mid-hold the steer is dropped and
    // disarmed, so re-opening the gate alone cannot restart movement.
    void RefreshSteering()
    {
        if (!pullInputHeld || !SteeringGateOpen()) { steerArmed = false; pulling = false; return; }
        pulling = steerArmed;
    }

    public bool CanGrab(ItemComponent item)
    {
        if (item == null || item.Definition == null) return false;
        if (!item.gameObject.activeInHierarchy || item.Container != null) return false;
        if (IsHeldInHand(item)) return false;
        // Combat mode is a hands-busy state in this project (HandSystem.TryPickup refuses too), so an item
        // cannot be taken hold of while fighting; ActionManager also drops an existing drag on the toggle.
        if (movement != null && movement.combatMode) return false;
        // Kanban t_e3f9cbfe: a two-handed grip owns BOTH hands, so there is no hand free to steer a drag with.
        // Refusing here keeps the HUD's "Wielding <item>" line and an active drag from contradicting each other.
        if (hands != null && hands.TwoHandWieldedItem != null) return false;
        var flight = item.GetComponent<ItemThrow>();
        if (flight != null && flight.IsMoving) return false;
        return IsInReach(item.GetComponent<Collider2D>());
    }

    // A world fixture uses its own veto plus the same reach rule as an item, and the same hands-busy state.
    bool CanGrabTarget(IDragTarget target)
    {
        if (!Alive(target) || !target.CanStartDrag) return false;
        if (movement != null && movement.combatMode) return false;
        if (hands != null && hands.TwoHandWieldedItem != null) return false;   // both hands are gripping
        return IsInReach(target.DragCollider, FixtureGrabDistance);
    }

    // Unity's fake-null lives on the UnityEngine.Object operator overload, which the compiler cannot apply
    // through an interface reference: without this cast a destroyed crate would keep answering the scan.
    static bool Alive(IDragTarget target)
    {
        var unityObject = target as Object;
        return unityObject != null;
    }

    // A drag stays valid while its target does: an item is checked with the item rules, a fixture with its
    // own. Combat mode ends both (it is the hands-busy state, exactly like HandSystem.TryPickup).
    bool CanKeepDragging()
    {
        if (dragged != null) return CanKeepDragging(dragged);
        if (draggedTarget == null || !Alive(draggedTarget)) return false;
        if (movement != null && movement.combatMode) return false;
        if (!draggedTarget.CanKeepDrag) return false;
        var collider = draggedTarget.DragCollider;
        if (collider != null &&
            Vector2.Distance(transform.position, collider.ClosestPoint(transform.position)) > FixtureBreakDistance)
        {
            Debug.Log($"[Drag] lost hold of {DraggedLabel}: left more than {FixtureBreakDistance:0.##} units behind");
            return false;
        }
        return true;

    }

    bool CanKeepDragging(ItemComponent item)
    {
        if (!item.gameObject.activeInHierarchy || item.Container != null) return false;
        if (IsHeldInHand(item)) return false;     // picked up mid-drag: the hands win
        if (movement != null && movement.combatMode) return false;
        return true;
    }

    bool IsHeldInHand(ItemComponent item)
    {
        if (hands == null) return false;
        return hands.HeldItem(HandSystem.HandSlot.Left) == item || hands.HeldItem(HandSystem.HandSlot.Right) == item;
    }

    // Same measurement the hand system uses: reach is collider-to-player, so grabRange means the same thing
    // whether the item is picked up or dragged.
    bool IsInReach(Collider2D collider) => IsInReach(collider, GrabDistance);

    bool IsInReach(Collider2D collider, float range)
    {
        return collider != null && collider.enabled &&
            Vector2.Distance(transform.position, collider.ClosestPoint(transform.position)) <= range;
    }

    struct DragPick
    {
        public ItemComponent Item;   // an item under the click (normal ItemComponent drag)
        public IDragTarget Target;   // a world fixture under the click (leash only)
    }

    // One click can land inside several colliders at once (a loose bottle resting on the crate's footprint),
    // so the most precise hit wins: the smallest collider first, then whatever draws on top, then the one
    // nearest the pointer. That is what makes Ctrl+click on the crate take the CRATE instead of the loose
    // item beside it - and what keeps Ctrl+click on the loose item taking the item.
    class Hit
    {
        public Component Target;
        public Collider2D Collider;
        public bool IsItem;
        public float Area;
        public int Order;
        public float ClickDistance;    // pointer to the collider, used to break ranking ties
        public float PlayerDistance;   // player to the target, the old "click just off the sprite" fallback
    }

    DragPick PickTarget(Vector2 screenPosition)
    {
        Vector2 world = ToWorld(screenPosition);
        Hit best = null;
        Hit nearest = null;

        foreach (var item in FindObjectsByType<ItemComponent>(FindObjectsSortMode.None))
        {
            if (!CanGrab(item)) continue;
            var hit = Make(item, item.GetComponent<Collider2D>(), true, world);
            if (hit == null) continue;
            if (hit.Collider.OverlapPoint(world) && Wins(hit, best)) best = hit;
            if (nearest == null || hit.PlayerDistance < nearest.PlayerDistance) nearest = hit;
        }

        for (int i = 0; i < fixtures.Count; i++)
        {
            var fixture = fixtures[i];
            if (!CanGrabTarget(fixture)) continue;
            // IDragTarget is an interface, not a Component: everything below (renderer order, transform) needs
            // the object side of it.
            var fixtureObject = fixture as Component;
            if (fixtureObject == null) continue;
            var hit = Make(fixtureObject, fixture.DragCollider, false, world);
            if (hit == null) continue;
            if (hit.Collider.OverlapPoint(world) && Wins(hit, best)) best = hit;
            if (nearest == null || hit.PlayerDistance < nearest.PlayerDistance) nearest = hit;
        }

        var chosen = best != null ? best : nearest;
        var pick = new DragPick();
        if (chosen == null) return pick;
        if (chosen.IsItem) pick.Item = chosen.Target as ItemComponent;
        else pick.Target = chosen.Target as IDragTarget;
        return pick;
    }

    Hit Make(Component target, Collider2D collider, bool isItem, Vector2 world)
    {
        if (target == null || collider == null) return null;
        var size = collider.bounds.size;
        var renderer = target.GetComponent<SpriteRenderer>();
        return new Hit
        {
            Target = target,
            Collider = collider,
            IsItem = isItem,
            Area = size.x * size.y,
            Order = renderer == null ? 0 : renderer.sortingOrder,
            ClickDistance = Vector2.Distance(world, collider.ClosestPoint(world)),
            PlayerDistance = Vector2.Distance(transform.position, target.transform.position),
        };
    }

    static bool Wins(Hit candidate, Hit best)
    {
        if (best == null) return true;
        if (Mathf.Abs(candidate.Area - best.Area) > .0001f) return candidate.Area < best.Area;
        if (candidate.Order != best.Order) return candidate.Order > best.Order;
        return candidate.ClickDistance < best.ClickDistance;
    }

    Vector2 CursorScreen()
    {
        if (Mouse.current != null) return Mouse.current.position.ReadValue();
        return Vector2.zero;
    }

    bool TryCursorWorld(out Vector2 world)
    {
        world = ToWorld(CursorScreen());
        return Camera.main != null;
    }

    Vector2 ToWorld(Vector2 screenPosition)
    {
        if (Camera.main == null) return transform.position;
        return Camera.main.ScreenToWorldPoint(
            new Vector3(screenPosition.x, screenPosition.y, -Camera.main.transform.position.z));
    }

    // Same collision rule as ItemThrow: a solid scene collider stops the item instead of letting it be
    // dragged through a wall. Triggers, the dragged object itself and the player are ignored.
    Vector2 Sweep(Vector2 from, Vector2 to)
    {
        Vector2 delta = to - from;
        float distance = delta.magnitude;
        if (distance <= 0f) return to;
        Vector2 direction = delta / distance;
        float allowed = distance;
        foreach (var hit in Physics2D.CircleCastAll(from, Radius(DraggedCollider), direction, distance))
        {
            var collider = hit.collider;
            if (collider == null || collider.isTrigger) continue;
            if (collider.transform.IsChildOf(DraggedTransform) || collider.transform.IsChildOf(transform)) continue;
            if (body != null && collider.attachedRigidbody == body) continue;
            allowed = Mathf.Min(allowed, Mathf.Max(0f, hit.distance - .01f));
        }
        return from + direction * allowed;
    }

    static float Radius(Collider2D collider)
    {
        if (collider is CircleCollider2D circle)
            return circle.radius * Mathf.Max(Mathf.Abs(collider.transform.lossyScale.x),
                                             Mathf.Abs(collider.transform.lossyScale.y));
        if (collider != null)
        {
            Vector2 size = collider.bounds.size * .5f;
            return Mathf.Max(.05f, Mathf.Min(size.x, size.y));
        }
        return .1f;
    }
}
