using UnityEngine;

// Permanent player storage. The inactive container root travels with the loadout so
// its contents and per-item state survive scene transitions.
public class BackpackEquipment : MonoBehaviour
{
    const string LogTag = "[Backpack]";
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

    void Start()
    {
        // Scene-load restoration runs before Start and supplies the old pack when returning from a room.
        if (equipped != null) return;
        var definition = Resources.Load<ItemDefinition>("WorldItems/BackpackDefinition");
        if (definition == null)
        {
            Debug.LogError("Permanent backpack definition is missing.");
            return;
        }
        var root = new GameObject("Player backpack");
        root.SetActive(false);
        var pack = root.AddComponent<ItemComponent>();
        pack.Initialize(definition);
        Attach(pack);
    }

    public static bool IsBag(ItemComponent item) => item != null && item.Definition != null && item.Definition.IsBag;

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
