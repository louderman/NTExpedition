using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// Dan's rule: whatever the player is holding - or has stowed in the ship's inventory panel - comes with them
// through a portal hop. ScenePortal loads the destination with LoadSceneMode.Single, which destroys the
// outgoing scene and every item in it, so the loadout is snapshotted (definition + prefab + which hand +
// wielded state) before the load and rebuilt in the arriving scene. The same applies to an item the player is
// dragging (ItemDragSystem): it is in no hand and no container, so it is captured by CaptureDragged and
// re-attached to the arriving scene's drag system.
//
// Design choice: the carry is general (driven by the item's own ItemDefinition/prefab, not hard-coded to the
// accelerator). Held items are re-issued to the arriving player's hands; stowed items are re-placed in the
// destination's inventory container when that scene has one, otherwise they stay in transit and are restored
// on a later hop (a scene without an inventory panel cannot hold them without inventing a container).
public static class PlayerLoadoutCarry
{
    const string ItemFolder = "WorldItems";
    const string LogPrefix = "[PlayerLoadout]";

    struct Record
    {
        public string DefinitionName;
        public string PrefabPath;
        public bool FromLeftHand;
        public bool Wielded;
        public bool FromStorage;
        public bool FromDrag;
        // The equipped back-slot bag (kanban t_072618ed). It travels as the same instance, with every stored item
        // still parented under its own grid, and is re-equipped on the arriving player.
        public bool FromBackSlot;
        // Held items travel as the SAME object (kanban t_000de8ee): the instance is parked in DontDestroyOnLoad for
        // the hop and handed back to the arriving player, so its identity (and any per-instance state) survives.
        // Null for records that are rebuilt from the definition (stowage panel, drag, or a lost instance).
        public ItemComponent Instance;
    }

    static readonly List<Record> inTransit = new List<Record>();
    static Dictionary<string, GameObject> prefabByDefinitionName;
    static HandSystem.HandSlot pendingActiveHand;
    static bool hasPendingActiveHand;

    public static bool PendingCarry => inTransit.Count > 0;
    public static int PendingCarryCount => inTransit.Count;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetForPlaySession()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        inTransit.Clear();
        prefabByDefinitionName = null;
        hasPendingActiveHand = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    /// <summary>Discards any objects parked between scenes when the player abandons the current expedition.</summary>
    public static void AbandonExpedition()
    {
        for (int i = 0; i < inTransit.Count; i++)
            if (inTransit[i].Instance != null) Object.Destroy(inTransit[i].Instance.gameObject);
        inTransit.Clear();
        hasPendingActiveHand = false;
    }

    // ScenePortal calls this immediately before LoadSceneAsync: the outgoing scene still owns the items here.
    public static void Capture(HandSystem hands, InventoryContainer storage)
    {
        int added = 0;
        if (hands != null)
        {
            pendingActiveHand = hands.CurrentHandSlot;
            hasPendingActiveHand = true;
            added += CaptureHeldItem(hands, HandSystem.HandSlot.Left);
            added += CaptureHeldItem(hands, HandSystem.HandSlot.Right);
            added += CaptureBackSlot(hands);
        }
        if (storage != null) added += CaptureStorage(storage);
        Debug.Log($"{LogPrefix} captured {added} item(s); {inTransit.Count} in transit");
    }

    // Dan's rule extended to dragging: a dragged item is in no hand and no container, so Capture above cannot
    // see it. ScenePortal calls this right after Capture, while the item still belongs to the outgoing scene.
    public static void CaptureDragged(ItemDragSystem dragger)
    {
        if (dragger == null) return;
        var item = dragger.DraggedItem;
        if (item == null)
        {
            // A world FIXTURE (the storage crate) is part of the ship, not part of the loadout: it is released
            // here on purpose, so no hop, hand or container can ever carry it into another scene.
            if (dragger.IsDragging)
            {
                Debug.Log($"{LogPrefix} released dragged fixture {dragger.DraggedLabel}; world fixtures stay behind");
                dragger.Drop();
            }
            return;
        }
        if (item.Definition == null) return;

        // A dragged BAG keeps its identity (and so its contents): rebuilding it from the definition would arrive
        // empty while its stored items died with the old scene. Other dragged items keep the original behaviour.
        ItemComponent keep = null;
        if (BackpackEquipment.IsBag(item))
        {
            dragger.Drop();
            item.transform.SetParent(null, true);
            Object.DontDestroyOnLoad(item.gameObject);
            keep = item;
        }

        inTransit.Add(new Record
        {
            DefinitionName = item.Definition.name,
            PrefabPath = PrefabPathFor(item.Definition),
            FromDrag = true,
            Instance = keep,
        });
        Debug.Log($"{LogPrefix} captured dragged {item.name}; {inTransit.Count} in transit");
    }

    static int CaptureHeldItem(HandSystem hands, HandSystem.HandSlot slot)
    {
        var item = hands.HeldItem(slot);
        if (item == null || item.Definition == null) return 0;
        bool wielded = hands.IsTwoHandWielded(item);
        // Detach the held object from the outgoing player (it is inactive while in a hand) and keep it alive
        // through the Single-mode load; the hand slot keeps its reference until the old player is destroyed.
        item.transform.SetParent(null, true);
        Object.DontDestroyOnLoad(item.gameObject);
        inTransit.Add(new Record
        {
            DefinitionName = item.Definition.name,
            PrefabPath = PrefabPathFor(item.Definition),
            FromLeftHand = slot == HandSystem.HandSlot.Left,
            Wielded = wielded,
            Instance = item,
        });
        return 1;
    }

    static int CaptureBackSlot(HandSystem hands)
    {
        var backpack = hands.GetComponent<BackpackEquipment>();
        var bag = backpack != null ? backpack.DetachForTravel() : null;
        if (bag == null || bag.Definition == null) return 0;
        bag.transform.SetParent(null, true);
        Object.DontDestroyOnLoad(bag.gameObject);
        var grid = bag.GetComponent<InventoryContainer>();
        inTransit.Add(new Record
        {
            DefinitionName = bag.Definition.name,
            PrefabPath = PrefabPathFor(bag.Definition),
            FromBackSlot = true,
            Instance = bag,
        });
        Debug.Log($"{LogPrefix} back slot {bag.name} travels as the same instance with {(grid != null ? grid.Items().Count : 0)} stored item(s)");
        return 1;
    }

    static int CaptureStorage(InventoryContainer storage)
    {
        var seen = new HashSet<ItemComponent>();
        int added = 0;
        var dims = storage.ContainerDimensions;
        for (int x = 0; x < dims.x; x++)
        {
            for (int y = 0; y < dims.y; y++)
            {
                // A multi-cell item answers for each cell it covers; one record per instance.
                var item = storage.GetItem(x, y);
                if (item == null || item.Definition == null || !seen.Add(item)) continue;
                inTransit.Add(new Record
                {
                    DefinitionName = item.Definition.name,
                    PrefabPath = PrefabPathFor(item.Definition),
                    FromStorage = true,
                });
                added++;
            }
        }
        return added;
    }

    static string PrefabPathFor(ItemDefinition definition)
    {
        if (prefabByDefinitionName == null)
        {
            prefabByDefinitionName = new Dictionary<string, GameObject>();
            foreach (var candidate in Resources.LoadAll<GameObject>(ItemFolder))
            {
                var item = candidate.GetComponent<ItemComponent>();
                if (item != null && item.Definition != null) prefabByDefinitionName[item.Definition.name] = candidate;
            }
        }
        GameObject prefab;
        return prefabByDefinitionName.TryGetValue(definition.name, out prefab) ? ItemFolder + "/" + prefab.name : null;
    }

    // Runs when the destination scene is loaded (registered before its own AfterSceneLoad spawners).
    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (inTransit.Count == 0 && !hasPendingActiveHand) return;
        var hands = Object.FindFirstObjectByType<HandSystem>();
        if (hands == null)
        {
            Debug.LogWarning($"{LogPrefix} {inTransit.Count} item(s) still in transit: '{scene.name}' has no hand system");
            return;
        }
        // Stowed records only ever go back into the player's stowage panel, never into the travelling ship's crate:
        // the crate already carries its own contents physically, and filling it from the transit list is how a
        // hub starter item was minted into the crate on every trip (kanban t_000de8ee). A map without a stowage
        // panel keeps the records in transit until the next hop, as the header above describes.
        var storage = HomeShipStaging.SceneStorageContainer();
        int restored = 0;
        var remaining = new List<Record>();
        var ordered = new List<Record>(inTransit);
        ordered.Sort((a, b) => b.Wielded.CompareTo(a.Wielded)); // wielded first so it takes the active hand
        foreach (var record in ordered)
        {
            var item = record.Instance != null ? Reissue(record.Instance, hands.transform.position, scene)
                                               : Instantiate(record, hands.transform.position);
            if (item == null) { remaining.Add(record); continue; }
            if (record.FromBackSlot)
            {
                var backpack = BackpackEquipment.For(hands);
                if (backpack == null || !backpack.EquipDirect(item))
                {
                    // Slot already taken (cannot normally happen): leave the bag, contents intact, at the feet.
                    Debug.LogWarning($"{LogPrefix} {item.name} could not be re-equipped; left at the player's feet");
                }
                restored++;
                continue;
            }
            if (record.FromDrag)
            {
                // Nothing holds a dragged item in the arriving scene, so it goes straight back to that
                // scene's drag system; a scene without one simply keeps the item at the player's feet.
                item.transform.position = hands.transform.position;
                Physics2D.SyncTransforms();
                var dragger = hands.GetComponent<ItemDragSystem>();
                if (dragger == null) dragger = Object.FindFirstObjectByType<ItemDragSystem>();
                if (dragger == null || !dragger.BeginDrag(item))
                    Debug.LogWarning($"{LogPrefix} {item.name} could not be re-attached to a drag; left at the player's feet");
                restored++;
                continue;
            }
            if (record.FromStorage)
            {
                // A container's item must also be PARENTED to that container, exactly as HandSystem.TryStoreActiveItem
                // does. An item left rooted in the incoming scene is destroyed by the next scene load, while the
                // container's grid keeps a dead slot: that is how the ship's travelling StorageCrate silently lost
                // contents (grid 3 -> 2) on every hop.
                if (storage != null && storage.TryAutoPlace(item))
                {
                    item.transform.SetParent(storage.transform, true);
                    restored++;
                    continue;
                }
                Object.Destroy(item.gameObject);
                remaining.Add(record);
                continue;
            }
            item.transform.position = hands.transform.position;
            Physics2D.SyncTransforms();
            HandSystem.HandSlot destinationHand = record.FromLeftHand
                ? HandSystem.HandSlot.Left
                : HandSystem.HandSlot.Right;
            hands.SelectHand(destinationHand);
            if (!hands.TryPickup(item))
            {
                // Both hands reserved or combat-locked: leave it in the world so the player can grab it.
                Debug.LogWarning($"{LogPrefix} {item.name} could not be re-issued to a hand; left at the player's feet");
                restored++;
                continue;
            }
            if (record.Wielded && item == hands.HeldItem(hands.CurrentHandSlot)) hands.TryWieldActiveItem(item);
            restored++;
        }
        inTransit.Clear();
        inTransit.AddRange(remaining);
        if (hasPendingActiveHand)
        {
            hands.SelectHand(pendingActiveHand);
            hasPendingActiveHand = false;
        }
        Debug.Log($"{LogPrefix} restored {restored} item(s) into '{scene.name}'; {remaining.Count} still in transit");
    }

    // The parked held object rejoins the arriving scene at the player's feet, active, so the normal pickup path
    // (range + activeInHierarchy checks) re-issues exactly the same instance to a hand.
    static ItemComponent Reissue(ItemComponent item, Vector3 position, Scene scene)
    {
        var go = item.gameObject;
        go.transform.SetParent(null, true);
        SceneManager.MoveGameObjectToScene(go, scene);
        go.transform.position = position;
        go.SetActive(true);
        return item;
    }

    static ItemComponent Instantiate(Record record, Vector3 position)
    {
        GameObject instance = null;
        var prefab = string.IsNullOrEmpty(record.PrefabPath) ? null : Resources.Load<GameObject>(record.PrefabPath);
        if (prefab != null) instance = Object.Instantiate(prefab, position, Quaternion.identity);
        if (instance == null)
        {
            var definition = FindDefinition(record.DefinitionName);
            if (definition == null) return null;
            instance = new GameObject(record.DefinitionName);
            instance.transform.position = position;
            instance.AddComponent<ItemComponent>().Initialize(definition);
        }
        return instance.GetComponent<ItemComponent>();
    }

    static ItemDefinition FindDefinition(string definitionName)
    {
        foreach (var definition in Resources.LoadAll<ItemDefinition>(ItemFolder))
            if (definition != null && definition.name == definitionName) return definition;
        return null;
    }
}
