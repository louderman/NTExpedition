using UnityEngine;

// The player's back slot (kanban t_072618ed). Dan: "thats where your backpack slot is supposed to be. supposed to
// have different bags in there with different storage spaces."
//
// * Equipped bag = one ItemComponent whose definition IsBag. It is the SAME object that was in the hand: it is
//   parented under the player and switched off, exactly like a held item, and its contents (stored items are
//   parented under the bag's own InventoryContainer) go wherever the bag goes - hand, floor, crate, ship deck,
//   portal hop. Nothing is ever copied from one bag to another.
// * Capacity is the bag's own grid (ItemDefinition.BagCapacity, built per instance by InventoryContainer.ForBag).
//   No bag equipped = no player storage at all.
// * The window is the existing InventorySandbox storage panel pointed at the equipped bag's grid, so packing,
//   R-to-rotate while dragging, click-to-store and drag-out-to-hand behave exactly like the crate window.
//
// Slot input (HUD BackpackSlot, same IPointerClickHandler convention as the hand slots):
//   LMB, bag in active hand            -> equip it (an equipped bag is swapped into that hand, contents intact)
//   LMB, other item in hand            -> store it in the equipped bag; refused when no bag is equipped
//   LMB, empty hand                    -> open / close the equipped bag's storage
//   RMB, empty hand                    -> take the equipped bag off into the active hand
public class BackpackEquipment : MonoBehaviour
{
    const string LogTag = "[Backpack]";
    HandSystem hands;
    ItemComponent equipped;
    InventorySandbox window;

    public event System.Action Changed;
    public ItemComponent Equipped => equipped;
    public InventoryContainer Storage => equipped != null ? InventoryContainer.ForBag(equipped) : null;
    public bool IsOpen => window != null && window.enabled;
    public InventorySandbox Window => window;
    public string LastResult { get; private set; } = "";

    public static BackpackEquipment For(HandSystem hands)
    {
        if (hands == null) return null;
        var backpack = hands.GetComponent<BackpackEquipment>();
        return backpack != null ? backpack : hands.gameObject.AddComponent<BackpackEquipment>();
    }

    void Awake() { hands = GetComponent<HandSystem>(); }

    public static bool IsBag(ItemComponent item) => item != null && item.Definition != null && item.Definition.IsBag;

    // ------------------------------------------------------------------ slot clicks
    public void PrimaryClick()
    {
        if (hands == null) hands = GetComponent<HandSystem>();
        if (hands == null) return;
        var held = hands.HeldItem(hands.CurrentHandSlot);
        if (held == null) { ToggleWindow(); return; }
        if (IsBag(held)) { TryEquipFromActiveHand(); return; }
        if (equipped == null) { Result("refused: " + held.Definition.ItemName + " is not a bag and no bag is equipped"); return; }
        if (hands.TryStoreActiveItem(Storage)) Result("stored " + held.Definition.ItemName + " in " + equipped.Definition.ItemName);
        else Result("refused: " + equipped.Definition.ItemName + " has no room for " + held.Definition.ItemName);
    }

    public void SecondaryClick() { TryUnequipToActiveHand(); }

    public bool TryEquipFromActiveHand()
    {
        if (hands == null) hands = GetComponent<HandSystem>();
        var held = hands != null ? hands.HeldItem(hands.CurrentHandSlot) : null;
        if (!IsBag(held)) { Result("refused: " + (held == null ? "empty hand" : held.Definition.ItemName + " is not a bag")); return false; }
        if (hands.IsDragHandReserved(hands.CurrentHandSlot)) { Result("refused: that hand is busy dragging"); return false; }
        var previous = equipped;
        var taken = hands.TakeActiveItemForEquip();
        if (taken != held) { Result("refused: the hand could not let go"); return false; }
        bool wasOpen = IsOpen;
        if (previous != null)
        {
            // Swap: the old bag goes into the hand that just freed up, still holding everything it held.
            equipped = null;
            if (!hands.TryGiveToActiveHand(previous))
            {
                // Should not happen (that hand was just emptied); never lose either bag.
                equipped = previous;
                hands.TryGiveToActiveHand(taken);
                Result("refused: swap failed, nothing changed");
                return false;
            }
        }
        Attach(taken);
        if (wasOpen) OpenWindow(); else CloseWindow();
        Result(previous != null ? "swapped " + previous.Definition.ItemName + " -> " + taken.Definition.ItemName : "equipped " + taken.Definition.ItemName);
        return true;
    }

    public bool TryUnequipToActiveHand()
    {
        if (hands == null) hands = GetComponent<HandSystem>();
        if (equipped == null) { Result("refused: no bag equipped"); return false; }
        if (hands == null || hands.HeldItem(hands.CurrentHandSlot) != null) { Result("refused: active hand is full"); return false; }
        var bag = equipped;
        equipped = null;
        if (!hands.TryGiveToActiveHand(bag)) { equipped = bag; Result("refused: active hand cannot take it"); return false; }
        CloseWindow();
        Result("unequipped " + bag.Definition.ItemName);
        return true;
    }

    /// <summary>Equips a bag that is in no hand and no container (used by the portal hop restore).</summary>
    public bool EquipDirect(ItemComponent bag)
    {
        if (!IsBag(bag) || equipped != null || bag.Container != null) return false;
        Attach(bag);
        Result("re-equipped " + bag.Definition.ItemName + " after travel");
        return true;
    }

    /// <summary>Lets go of the equipped bag object without destroying it (portal hop capture).</summary>
    public ItemComponent DetachForTravel()
    {
        var bag = equipped;
        equipped = null;
        CloseWindow();
        if (bag != null) Changed?.Invoke();
        return bag;
    }

    void Attach(ItemComponent bag)
    {
        equipped = bag;
        InventoryContainer.ForBag(bag);
        bag.transform.SetParent(transform, true);
        bag.transform.localPosition = Vector3.zero;
        bag.gameObject.SetActive(false);
        Changed?.Invoke();
    }

    // ------------------------------------------------------------------ window
    public void ToggleWindow()
    {
        if (equipped == null) { Result("refused: no bag equipped, nothing to open"); return; }
        if (IsOpen) { CloseWindow(); Result("closed " + equipped.Definition.ItemName); }
        else { OpenWindow(); Result("opened " + equipped.Definition.ItemName); }
    }

    void OpenWindow()
    {
        if (equipped == null) { CloseWindow(); return; }
        if (window == null)
        {
            var go = new GameObject("Equipped bag storage");
            go.transform.SetParent(transform, false);
            window = go.AddComponent<InventorySandbox>();
            window.bagWindow = true;
        }
        window.bag = Storage;
        var capacity = equipped.Definition.BagCapacity;
        window.title = equipped.Definition.ItemName + " (" + capacity.x + "x" + capacity.y + ")";
        window.enabled = true;
    }

    void CloseWindow()
    {
        if (window == null) return;
        window.enabled = false;
        window.bag = null;
    }

    void Result(string message)
    {
        LastResult = message;
        Debug.Log(LogTag + " " + message);
        Changed?.Invoke();
    }

    void OnDestroy()
    {
        // The player is torn down on every Single-mode scene load. ScenePortal captures the bag first; if some
        // other path unloads the scene, the bag dies with the player exactly like a held item would.
        equipped = null;
    }
}
