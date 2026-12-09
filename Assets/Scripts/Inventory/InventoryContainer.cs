using System;
using System.Collections.Generic;
using UnityEngine;

public class InventoryContainer : MonoBehaviour
{
    [SerializeField] Vector2Int containerDimensions = new Vector2Int(6, 4);
    public Vector2Int ContainerDimensions => containerDimensions;
    InventoryGrid<ItemComponent> grid;
    public event Action Changed;
    // The grid is built once. A bag's container is added (and configured) at runtime while the bag may still be
    // inactive in a hand; its Awake then only runs when the bag is next dropped, and must not wipe the grid.
    private void Awake() { EnsureGrid(); }
    void EnsureGrid() { if (grid == null && containerDimensions.x > 0 && containerDimensions.y > 0) grid = new InventoryGrid<ItemComponent>(containerDimensions.x, containerDimensions.y); }
    public void ConfigureCapacity(Vector2Int dimensions)
    {
        if (Items().Count != 0) return;
        containerDimensions = new Vector2Int(Mathf.Max(1, dimensions.x), Mathf.Max(1, dimensions.y));
        grid = new InventoryGrid<ItemComponent>(containerDimensions.x, containerDimensions.y);
    }

    /// <summary>The bag item this grid belongs to (kanban t_072618ed), or null for crates and other fixtures.</summary>
    public ItemComponent OwnerItem => GetComponent<ItemComponent>();

    /// <summary>Gets (or creates on first use) the per-instance storage grid of a bag item. Null for non-bags.</summary>
    public static InventoryContainer ForBag(ItemComponent bag)
    {
        if (bag == null || bag.Definition == null || !bag.Definition.IsBag) return null;
        var container = bag.GetComponent<InventoryContainer>();
        if (container == null)
        {
            container = bag.gameObject.AddComponent<InventoryContainer>();
            // On an active bag AddComponent already ran Awake with the default size; nothing can be in that fresh
            // grid yet, so it is rebuilt at the bag definition's own capacity.
            container.containerDimensions = bag.Definition.BagCapacity;
            container.grid = null;
        }
        container.EnsureGrid();
        return container;
    }

    public ItemComponent GetItem(int x, int y) { EnsureGrid(); return grid == null ? null : grid.Get(x, y); }

    /// <summary>
    /// An item may never contain the container it would go into: a bag cannot hold itself, and a bag cannot go
    /// into a bag that is (directly or transitively) inside it. Stored items are parented under their container,
    /// so "this container sits at or below the item in the hierarchy" is exactly the cycle test.
    /// </summary>
    public bool WouldNest(ItemComponent item) => item != null && (item.transform == transform || transform.IsChildOf(item.transform));

    public bool CanFit(ItemComponent item, Vector2Int position, Vector2Int[] occupiedOffsets)
    {
        EnsureGrid();
        if (grid == null || occupiedOffsets == null || WouldNest(item) || !SupplyBin.Accepts(transform, item)) return false;
        var shape = new GridCell[occupiedOffsets.Length];
        for (int i = 0; i < shape.Length; i++) shape[i] = new GridCell(occupiedOffsets[i].x, occupiedOffsets[i].y);
        return grid.CanPlace(item, shape, position.x, position.y, 0);
    }
    public bool TryPlace(ItemComponent item, Vector2Int position, int rotation)
    {
        EnsureGrid();
        if (grid == null || item == null || item.Definition == null || (item.Container != null && item.Container != this) || !SupplyBin.Accepts(transform, item)) return false;
        if (WouldNest(item)) { Debug.Log($"Storage refused {item.name}: a bag cannot contain itself or a bag that holds it"); return false; }
        if (!grid.TryPlace(item, item.Definition.GetFootprint(), position.x, position.y, rotation)) return false;
        item.Container = this; item.GridPosition = position; item.SetRotation(rotation); Changed?.Invoke(); return true;
    }
    public bool TryAutoPlace(ItemComponent item)
    {
        EnsureGrid();
        if (grid == null || item == null || item.Definition == null || (item.Container != null && item.Container != this) || !SupplyBin.Accepts(transform, item)) return false;
        if (WouldNest(item)) { Debug.Log($"Storage refused {item.name}: a bag cannot contain itself or a bag that holds it"); return false; }
        int x, y, rotation;
        if (!grid.TryAutoPlace(item, item.Definition.GetFootprint(), out x, out y, out rotation)) return false;
        item.Container = this; item.GridPosition = new Vector2Int(x, y); item.SetRotation(rotation); Changed?.Invoke(); return true;
    }
    public bool Remove(ItemComponent item)
    {
        EnsureGrid();
        if (grid == null || item == null || item.Container != this || !grid.Remove(item)) return false;
        item.Container = null; Changed?.Invoke(); return true;
    }

    /// <summary>Every distinct item in the grid (a multi-cell item is listed once).</summary>
    public List<ItemComponent> Items()
    {
        var list = new List<ItemComponent>();
        EnsureGrid();
        if (grid == null) return list;
        var seen = new HashSet<ItemComponent>();
        for (int y = 0; y < containerDimensions.y; y++)
            for (int x = 0; x < containerDimensions.x; x++)
            {
                var item = grid.Get(x, y);
                if (item != null && seen.Add(item)) list.Add(item);
            }
        return list;
    }
}
