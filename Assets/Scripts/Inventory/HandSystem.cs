using UnityEngine;
using UnityEngine.InputSystem;

public class HandSystem : MonoBehaviour
{
    public enum HandSlot { Left, Right }
    public HandSlot CurrentHandSlot;
    public event System.Action<HandSlot> HandChanged;
    public event System.Action<HandSlot, ItemComponent> HeldItemChanged;
    public event System.Action<ItemComponent, bool> WieldChanged;
    /// <summary>Raised when a hand becomes occupied by - or is freed from - an in-progress fixture drag.</summary>
    public event System.Action<HandSlot, bool> DragHandReservedChanged;
    [SerializeField] float pickupRange = 1.5f;
    [SerializeField] float throwSpeed = 8f;
    [SerializeField] float throwDistance = 4f;
    ItemComponent leftItem, rightItem, hovered;
    ItemComponent wieldedItem;
    HandSlot reservedHand;
    bool hasWieldReservation;
    // Transient DRAG reservation (separate from the wield reservation above). While the player Ctrl+drags a
    // world fixture - the authored storage crate - the hand that STARTED the drag is occupied for the whole
    // drag: it cannot take an item, it cannot be wielded into, wielding into it is refused, and the crate's
    // steering key is gated on it staying the selected hand. Nothing is added to the hand and no item is
    // touched: it is a hand-level booking that the drag system raises and lowers.
    HandSlot dragReservedHand;
    bool hasDragReservation;
    Sprite dragReservedIcon;
    string dragReservedName;
    PlayerMovement movement;
    // Resolved lazily: the drag system may be added after this component's Awake (see ActionManager.Awake).
    ItemDragSystem dragSystem;
    GameObject outlineRoot;
    SpriteRenderer[] outlineSprites;
    Material outlineMaterial;
    public ItemComponent HoveredItem => hovered;
    public ItemComponent WieldedItem => hasWieldReservation ? wieldedItem : null;
    public bool HoverInRange { get; private set; }

    void Awake()
    {
        movement = GetComponent<PlayerMovement>();
        if (movement != null) BackpackEquipment.For(this);
    }
    public ItemComponent HeldItem(HandSlot hand) => hand == HandSlot.Left ? leftItem : rightItem;
    public bool IsHandReserved(HandSlot hand) => hasWieldReservation && reservedHand == hand;
    public bool IsTwoHandWielded(ItemComponent item) => hasWieldReservation && item != null && wieldedItem == item;
    public HandSlot OtherHand(HandSlot hand) => hand == HandSlot.Left ? HandSlot.Right : HandSlot.Left;

    /// <summary>
    /// Whether this item can be gripped with both hands. Kanban t_e3f9cbfe makes this ONE rule for every
    /// item type: <see cref="ItemDefinition.TwoHanded"/>. A gun used to be special-cased through
    /// <c>RangedWeapon.SupportsTwoHandedUse</c>, which meant a melee item (the baseball bat) could never be
    /// wielded even though Frontier's bat carries a plain Wieldable component. Both the wield key, the HUD
    /// "Wielding &lt;item&gt;" labels and the shotgun's fire gate read this, so they can never disagree.
    /// </summary>
    public bool IsTwoHandWieldable(ItemComponent item)
    {
        if (item == null || item.Definition == null) return false;
        return item.Definition.TwoHanded;
    }

    /// <summary>
    /// The item currently gripped two-handed, whichever hand owns it. Null when nothing is wielded. The HUD
    /// reads this so BOTH status bars can show the same wielding line at the same time.
    /// </summary>
    public ItemComponent TwoHandWieldedItem => hasWieldReservation ? wieldedItem : null;

    // ------------------------------------------------- drag reservation (world-fixture drags only)
    public bool HasDragReservation => hasDragReservation;
    public HandSlot DragReservedHand => dragReservedHand;
    public bool IsDragHandReserved(HandSlot hand) => hasDragReservation && dragReservedHand == hand;

    /// <summary>
    /// Indicator sprite the HUD shows on the booked hand: the fixture's own authored art. Null when nothing
    /// is booked, or when the booked fixture supplied no art.
    /// </summary>
    public Sprite DragReservedIcon => hasDragReservation ? dragReservedIcon : null;

    /// <summary>Indicator sprite for a specific hand - null unless that hand is the booked one.</summary>
    public Sprite DragIconFor(HandSlot hand) => IsDragHandReserved(hand) ? dragReservedIcon : null;

    /// <summary>
    /// Authored display name of whatever booked the hand, for the "Dragging &lt;display name&gt;" status label
    /// (the fixture's own DragDisplayName). Null when nothing is booked.
    /// </summary>
    public string DragReservedName => hasDragReservation ? dragReservedName : null;

    /// <summary>
    /// Reads the player's drag system on demand. The HUD uses it to show a LOOSE-ITEM drag without the drag
    /// having to book a hand: an item drag must not change hand eligibility, so its presentation is read from
    /// the drag itself instead of from a reservation.
    /// </summary>
    public ItemDragSystem DragSystem
    {
        get
        {
            if (dragSystem == null) dragSystem = GetComponent<ItemDragSystem>();
            return dragSystem;
        }
    }

    /// <summary>
    /// Books <paramref name="hand"/> as occupied by an in-progress fixture drag. Idempotent for the same
    /// hand; returns false only when a different hand already holds the booking. It deliberately does not
    /// care whether the hand is empty - an already-held item keeps its own reservations untouched.
    /// </summary>
    public bool ReserveDragHand(HandSlot hand) => ReserveDragHand(hand, null, null);

    /// <summary>
    /// The same booking, carrying the indicator sprite the HUD should show on that hand (the fixture's own
    /// authored art). The icon is stored BEFORE the event is raised, so a listener that reads
    /// <see cref="DragReservedIcon"/> inside the callback already sees the new value.
    /// </summary>
    public bool ReserveDragHand(HandSlot hand, Sprite icon) => ReserveDragHand(hand, icon, null);

    /// <summary>
    /// The same booking plus the fixture's authored display name, so the HUD can label it
    /// "Dragging &lt;name&gt;" exactly like a loose-item drag. The name is stored before the event, like the
    /// icon, so a listener already sees it inside the callback.
    /// </summary>
    public bool ReserveDragHand(HandSlot hand, Sprite icon, string displayName)

    {
        if (hasDragReservation) return dragReservedHand == hand;
        hasDragReservation = true;
        dragReservedHand = hand;
        dragReservedIcon = icon;
        dragReservedName = displayName;
        DragHandReservedChanged?.Invoke(hand, true);
        Debug.Log($"Hand reserved for dragging: {hand}" +
                  (icon != null ? $" (indicator: {icon.name})" : " (no indicator art)") +
                  (string.IsNullOrEmpty(displayName) ? "" : $" label \"Dragging {displayName}\""));

        return true;
    }

    /// <summary>Frees the drag booking. Safe (and cheap) to call when nothing is booked.</summary>
    public bool ClearDragReservation()
    {
        if (!hasDragReservation) return false;
        var hand = dragReservedHand;
        hasDragReservation = false;
        dragReservedIcon = null;
        dragReservedName = null;
        DragHandReservedChanged?.Invoke(hand, false);
        Debug.Log($"Drag reservation cleared: {hand}");
        return true;
    }

    /// <summary>
    /// Grips the active item with both hands. Returns true on success, or when it was already wielded.
    /// Its refusal reason is recorded in <see cref="LastWieldRefusal"/>, so a caller that only wants the
    /// boolean still leaves the same diagnostic the reasoned overload returns.
    /// </summary>
    public bool TryWieldActiveItem(ItemComponent item) =>
        TryWieldActiveItemWithReason(item) == WieldRefusal.None;

    /// <summary>
    /// Why a wield request was refused, for feedback. <see cref="WieldRefusal.None"/> means it succeeded (or
    /// nothing was asked). The distinct cases matter because a player who presses the wield key with an
    /// occupied offhand has to be told the offhand is the problem, not that the item cannot be wielded at all.
    /// </summary>
    public enum WieldRefusal { None, NoItem, NotWieldable, OffhandBusy }

    public WieldRefusal LastWieldRefusal { get; private set; }

    /// <summary>The same attempt as <see cref="TryWieldActiveItem"/> but reporting the refusal reason.</summary>
    public WieldRefusal TryWieldActiveItemWithReason(ItemComponent item)
    {
        WieldRefusal refusal = WieldRefusal.None;
        if (item == null || item != HeldItem(CurrentHandSlot)) refusal = WieldRefusal.NoItem;
        else if (!IsTwoHandWieldable(item)) refusal = WieldRefusal.NotWieldable;
        else if (IsTwoHandWielded(item)) refusal = WieldRefusal.None;
        else
        {
            var offhand = OtherHand(CurrentHandSlot);
            if (hasWieldReservation || HeldItem(offhand) != null || IsDragHandReserved(offhand))
                refusal = WieldRefusal.OffhandBusy;
        }
        LastWieldRefusal = refusal;
        if (refusal != WieldRefusal.None) return refusal;
        if (IsTwoHandWielded(item)) return WieldRefusal.None;
        wieldedItem = item;
        reservedHand = OtherHand(CurrentHandSlot);
        hasWieldReservation = true;
        WieldChanged?.Invoke(item, true);
        return WieldRefusal.None;
    }

    public bool TryUnwield(ItemComponent item)
    {
        if (!IsTwoHandWielded(item)) return false;
        ClearWieldReservation();
        return true;
    }

    void ClearWieldReservation()
    {
        if (!hasWieldReservation) return;
        var item = wieldedItem;
        wieldedItem = null;
        hasWieldReservation = false;
        WieldChanged?.Invoke(item, false);
    }
    bool IsInRange(ItemComponent item)
    {
        var collider = item == null ? null : item.GetComponent<Collider2D>();
        return collider != null && collider.enabled && Vector2.Distance(transform.position, collider.ClosestPoint(transform.position)) <= (GameplaySettings.Interaction?.grabDistance ?? pickupRange);
    }
    public bool TryPickup(ItemComponent item)
    {
        if (Time.timeScale == 0 || (movement != null && (movement.combatMode || movement.IsSwitchingMode)) || item == null || item.Definition == null || !item.gameObject.activeInHierarchy || item.Container != null || HeldItem(CurrentHandSlot) != null || IsHandReserved(CurrentHandSlot) || IsDragHandReserved(CurrentHandSlot) || !IsInRange(item)) return false;
        var flight = item.GetComponent<ItemThrow>();
        if (flight != null && flight.IsMoving) return false;
        if (CurrentHandSlot == HandSlot.Left) leftItem = item; else rightItem = item;
        ClearHover();
        item.transform.SetParent(transform, true);
        item.gameObject.SetActive(false);
        HeldItemChanged?.Invoke(CurrentHandSlot, item);
        return true;
    }
    public bool ReleaseActiveItem(bool throwing, Vector2 screenPosition)
    {
        var item = HeldItem(CurrentHandSlot);
        if (Time.timeScale == 0 || item == null) return false;
        TryUnwield(item);
        Vector2 direction = Vector2.down;
        if (throwing && Camera.main != null)
        {
            var point = Camera.main.ScreenToWorldPoint(new Vector3(screenPosition.x, screenPosition.y, -Camera.main.transform.position.z));
            var delta = (Vector2)point - (Vector2)transform.position;
            if (delta.sqrMagnitude > .0001f) direction = delta.normalized;
        }
        if (CurrentHandSlot == HandSlot.Left) leftItem = null; else rightItem = null;
        item.transform.SetParent(null, true);
        item.transform.position = transform.position + (Vector3)(direction * .65f);
        item.gameObject.SetActive(true);
        HeldItemChanged?.Invoke(CurrentHandSlot, null);
        if (throwing)
        {
            var flight = item.GetComponent<ItemThrow>();
            if (flight == null) flight = item.gameObject.AddComponent<ItemThrow>();
            flight.Launch(direction, throwSpeed, throwDistance, transform);
        }
        return true;
    }
    public bool TryMoveActiveItemTo(HandSlot destination)
    {
        if (destination == CurrentHandSlot) return true;
        var source = CurrentHandSlot;
        if (IsHandReserved(source) || IsHandReserved(destination) ||
            IsDragHandReserved(source) || IsDragHandReserved(destination)) return false;
        var sourceItem = HeldItem(source);
        if (IsTwoHandWielded(sourceItem)) TryUnwield(sourceItem);
        var destinationItem = HeldItem(destination);
        if (sourceItem != null) SetHeldItems(source, destinationItem, destination, sourceItem);
        SetActiveHand(destination);
        return true;
    }
    public bool TryStoreActiveItem(InventoryContainer container)
    {
        var item = HeldItem(CurrentHandSlot);
        if (container == null || item == null || !container.TryAutoPlace(item)) return false;
        TryUnwield(item);
        var source = CurrentHandSlot;
        SetHeldItem(source, null);
        item.transform.SetParent(container.transform, true);
        // A stored item stays inactive under its container whatever the container's own state (a bag on the
        // floor is active, a crate is active): it is part of that container now, not a world pickup.
        item.gameObject.SetActive(false);
        return true;
    }

    internal bool TryStoreHeldItem(HandSlot source, ItemComponent item, InventoryContainer container,
        Vector2Int position, int rotation)
    {
        if (item == null || HeldItem(source) != item || IsDragHandReserved(source) ||
            !container.TryPlace(item, position, rotation)) return false;
        TryUnwield(item);
        SetHeldItem(source, null);
        item.transform.SetParent(container.transform, true);
        return true;
    }

    internal bool TryTransferHeldItem(HandSlot source, HandSlot destination, ItemComponent item)
    {
        if (source == destination || item == null || HeldItem(source) != item || IsDragHandReserved(source) ||
            HeldItem(destination) != null || IsHandReserved(destination) || IsDragHandReserved(destination)) return false;
        TryUnwield(item);
        SetHeldItems(source, null, destination, item);
        return true;
    }

    public bool TryTakeItemFromInventory(InventoryContainer container, ItemComponent item)
        => TryTakeItemFromInventory(container, item, CurrentHandSlot);

    internal bool TryTakeItemFromInventory(InventoryContainer container, ItemComponent item, HandSlot hand)
    {
        if (container == null || item == null || HeldItem(hand) != null || IsHandReserved(hand) ||
            IsDragHandReserved(hand) || !container.Remove(item)) return false;

        item.transform.SetParent(transform, true);
        item.gameObject.SetActive(false);
        SetHeldItem(hand, item);
        return true;
    }
    public bool CanLoadActiveShellInto(ItemComponent targetGun, bool requireInRange = false)
    {
        if (Time.timeScale == 0f || (movement != null && movement.IsSwitchingMode) || targetGun == null)
            return false;
        if (targetGun.GetComponent<ShotgunAmmo>() == null) return false;
        var shellItem = HeldItem(CurrentHandSlot);
        if (shellItem == null || shellItem.GetComponent<ShotgunShell>() == null) return false;
        return !requireInRange || IsInRange(targetGun);
    }

    public bool CanLoadActiveShellIntoHoveredWorldShotgun =>
        HoverInRange && hovered != null && hovered.GetComponent<ShotgunAmmo>() != null &&
        HeldItem(CurrentHandSlot)?.GetComponent<ShotgunShell>() != null;

    public bool TryLoadActiveShellInto(ItemComponent targetGun, bool requireInRange = false)
    {
        if (!CanLoadActiveShellInto(targetGun, requireInRange)) return false;
        var gun = targetGun.GetComponent<ShotgunAmmo>();
        var shellItem = HeldItem(CurrentHandSlot);
        var shell = shellItem.GetComponent<ShotgunShell>();
        if (!gun.TryInsert(shell, transform.position)) return true; // full or spent: consume click without swap/store
        SetHeldItem(CurrentHandSlot, null);
        Destroy(shellItem.gameObject);
        ClearWieldIfNotActive(gun);
        return true;
    }

    // Reload (R) / unload (G) for a chamber-fed gun. Upstream: InteractUsingEvent inserts a whitelisted
    // cartridge (refused at BallisticAmmoProvider capacity), and the "Cycle" verb ejects a live round.
    public bool TryOperateShotgun()
    {
        if (Time.timeScale == 0f || ExpeditionMenu.PointerOverInterface()) return false;
        var active = HeldItem(CurrentHandSlot);
        var otherHand = CurrentHandSlot == HandSlot.Left ? HandSlot.Right : HandSlot.Left;
        var other = HeldItem(otherHand);
        var gun = active != null ? active.GetComponent<ShotgunAmmo>() : null;
        var shellItem = other;
        var shellHand = otherHand;
        if (gun == null)
        {
            gun = other != null ? other.GetComponent<ShotgunAmmo>() : null;
            shellItem = active;
            shellHand = CurrentHandSlot;
        }
        if (gun == null) return false;
        var shell = shellItem != null ? shellItem.GetComponent<ShotgunShell>() : null;
        if (shell != null)
        {
            if (!gun.TryInsert(shell, transform.position)) return true; // full or spent: no silent swap
            // The cartridge is consumed into BallisticAmmoProvider state, exactly like upstream
            // (Containers.Insert moves the entity out of the user's hand and into the gun). It must be
            // destroyed, NOT just reparented-and-deactivated: ReleaseActiveItem re-activates the gun's whole
            // child hierarchy when the gun is dropped, which would resurrect the consumed shell as a live,
            // pickable duplicate that ammo.Shells also still counts.
            SetHeldItem(shellHand, null);
            Destroy(shellItem.gameObject);
            ClearWieldIfNotActive(gun);
            return true;
        }
        // No cartridge in the off hand. Upstream's Cycle verb is a SEPARATE, explicitly-bound action that
        // ejects a live round; it is not reload. Refuse quietly instead of dumping the player's ammo.
        return false;
    }

    void ClearWieldIfNotActive(ShotgunAmmo gun)
    {
        var held = HeldItem(CurrentHandSlot);
        if (held != null && held.GetComponent<ShotgunAmmo>() != gun) TryUnwield(held);
    }

    // G: eject every loaded cartridge back onto the floor as live shells.
    public bool TryUnloadShotgun()
    {
        if (Time.timeScale == 0f || ExpeditionMenu.PointerOverInterface()) return false;
        var gun = HeldItem(CurrentHandSlot)?.GetComponent<ShotgunAmmo>();
        if (gun == null) gun = HeldItem(OtherHand(CurrentHandSlot))?.GetComponent<ShotgunAmmo>();
        if (gun == null) return false;
        gun.Unload(transform.position);
        return true;
    }

    void SetHeldItem(HandSlot hand, ItemComponent item)
    {
        if (hand == HandSlot.Left) leftItem = item; else rightItem = item;
        HeldItemChanged?.Invoke(hand, item);
    }

    // ------------------------------------------------- backpack slot hand-offs (kanban t_072618ed)
    /// <summary>
    /// Removes the active hand's item so the back slot can equip it (the item is not dropped or destroyed; the
    /// caller owns it next). Refused while paused or while that hand carries a drag booking.
    /// </summary>
    public ItemComponent TakeActiveItemForEquip()
    {
        var item = HeldItem(CurrentHandSlot);
        if (Time.timeScale == 0 || item == null || IsDragHandReserved(CurrentHandSlot)) return null;
        TryUnwield(item);
        SetHeldItem(CurrentHandSlot, null);
        return item;
    }

    /// <summary>Puts an item that is in no hand and no container straight into the free active hand.</summary>
    public bool TryGiveToActiveHand(ItemComponent item)
    {
        var hand = CurrentHandSlot;
        if (Time.timeScale == 0 || item == null || item.Container != null || HeldItem(hand) != null ||
            IsHandReserved(hand) || IsDragHandReserved(hand)) return false;
        item.transform.SetParent(transform, true);
        item.gameObject.SetActive(false);
        SetHeldItem(hand, item);
        return true;
    }
    void SetHeldItems(HandSlot firstHand, ItemComponent firstItem, HandSlot secondHand, ItemComponent secondItem)
    {
        if (firstHand == HandSlot.Left) leftItem = firstItem; else rightItem = firstItem;
        if (secondHand == HandSlot.Left) leftItem = secondItem; else rightItem = secondItem;
        HeldItemChanged?.Invoke(firstHand, firstItem);
        HeldItemChanged?.Invoke(secondHand, secondItem);
    }
    void SetActiveHand(HandSlot hand)
    {
        CurrentHandSlot = hand;
        HandChanged?.Invoke(CurrentHandSlot);
        Debug.Log($"Hand changed: {CurrentHandSlot}");
    }
    public bool SelectHand(HandSlot hand)
    {
        if (IsHandReserved(hand)) return false;
        if (CurrentHandSlot != hand) SetActiveHand(hand);
        return true;
    }
    public void SwapHands()
    {
        TryUnwield(HeldItem(CurrentHandSlot));
        SetActiveHand(OtherHand(CurrentHandSlot));
    }
    void Update()
    {
        if (hasWieldReservation && wieldedItem == null) ClearWieldReservation();
        if (dragSystem == null) dragSystem = GetComponent<ItemDragSystem>();
        var mouse = Mouse.current;
        if (Time.timeScale == 0 || mouse == null || Camera.main == null) { ClearHover(); return; }
        Vector2 screen = mouse.position.ReadValue();
        if (ExpeditionMenu.PointerOverInterface()) { ClearHover(); return; }
        var world = Camera.main.ScreenToWorldPoint(new Vector3(screen.x, screen.y, -Camera.main.transform.position.z));
        bool holdingShell = HeldItem(CurrentHandSlot)?.GetComponent<ShotgunShell>() != null;
        ItemComponent target = null;
        int bestOrder = int.MinValue;
        bool targetIsLoadableGun = false;
        foreach (var item in FindObjectsByType<ItemComponent>(FindObjectsSortMode.None))
        {
            var collider = item.GetComponent<Collider2D>();
            if (collider == null || !collider.enabled || item.Container != null || item.Definition == null || !collider.OverlapPoint(world)) continue;
            var renderer = item.GetComponent<SpriteRenderer>();
            int order = renderer == null ? 0 : renderer.sortingOrder;
            bool isLoadableGun = holdingShell && item.GetComponent<ShotgunAmmo>() != null;
            if (target == null || (isLoadableGun && !targetIsLoadableGun) ||
                (isLoadableGun == targetIsLoadableGun && order > bestOrder))
            {
                target = item;
                bestOrder = order;
                targetIsLoadableGun = isLoadableGun;
            }
        }
        SetHover(target);
        // Ctrl+left-click belongs to the drag system (SS14-style pulling), so a modifier click must not also
        // stow the item in a hand; an item already being dragged is off-limits to the hands until it is let go.
        // A toggled CRATE hold does not freeze the hands: the hand it booked is refused by TryPickup's own
        // IsDragHandReserved gate, while the free hand can still pick things up with a plain click.
        bool dragging = dragSystem != null && dragSystem.IsDragging && dragSystem.DraggedItem != null;
        bool modifierHeld = Keyboard.current != null && (Keyboard.current.leftCtrlKey.isPressed || Keyboard.current.rightCtrlKey.isPressed);
        if (mouse.leftButton.wasPressedThisFrame && target != null && !dragging && !modifierHeld)
        {
            if (!TryLoadActiveShellInto(target, requireInRange: true))
                TryPickup(target);
        }
    }
    void SetHover(ItemComponent item)
    {
        if (item != hovered)
        {
            ClearHover(); hovered = item;
            if (item != null) CreateOutline(item);
        }
        HoverInRange = item != null && IsInRange(item);
        if (outlineSprites != null)
            foreach (var renderer in outlineSprites) if (renderer != null) renderer.color = HoverInRange ? Color.green : Color.red;
    }
    void CreateOutline(ItemComponent item)
    {
        var spriteRenderer = item.GetComponent<SpriteRenderer>();
        var shader = Resources.Load<Shader>("PickupOutline");
        if (spriteRenderer == null || spriteRenderer.sprite == null || shader == null) return;
        if (outlineMaterial == null) outlineMaterial = new Material(shader);
        outlineRoot = new GameObject("Pickup outline");
        outlineRoot.transform.SetParent(spriteRenderer.transform, false);
        outlineSprites = new SpriteRenderer[8];
        float offset = 1f / spriteRenderer.sprite.pixelsPerUnit;
        int n = 0;
        for (int x = -1; x <= 1; x++) for (int y = -1; y <= 1; y++)
        {
            if (x == 0 && y == 0) continue;
            var child = new GameObject("outline"); child.transform.SetParent(outlineRoot.transform, false);
            child.transform.localPosition = new Vector3(x * offset, y * offset, 0);
            var sr = child.AddComponent<SpriteRenderer>(); sr.sprite = spriteRenderer.sprite;
            sr.sharedMaterial = outlineMaterial; sr.sortingLayerID = spriteRenderer.sortingLayerID; sr.sortingOrder = spriteRenderer.sortingOrder - 1;
            sr.flipX = spriteRenderer.flipX; sr.flipY = spriteRenderer.flipY;
            outlineSprites[n++] = sr;
        }
    }
    void ClearHover()
    {
        if (outlineRoot != null) Destroy(outlineRoot);
        outlineRoot = null; outlineSprites = null; hovered = null; HoverInRange = false;
    }
    void OnDisable() { ClearHover(); ClearWieldReservation(); ClearDragReservation(); }
    void OnDestroy() { if (outlineMaterial != null) Destroy(outlineMaterial); }
}
