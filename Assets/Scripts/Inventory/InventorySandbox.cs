using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

// Temporary sample storage shown in HomeShip.
public class InventorySandbox : MonoBehaviour
{
    public InventoryContainer bag;
    [SerializeField] ItemDefinition[] startingItems;
    [SerializeField] private bool centerOnScreen;
    static ItemComponent dragging;
    static InventorySandbox dragSource;
    static HandSystem dragHands;
    static HandSystem.HandSlot dragHand;
    static int dragRotation;
    static Vector2Int dragAnchor;
    static float Scale => Mathf.Clamp(Screen.height / 720f, .7f, 2f);
    static float Cell => Mathf.Round(36 * Scale);
    static float Padding => Mathf.Round(8 * Scale);
    static float Header => Mathf.Round(27 * Scale);
    static readonly Color Tile = new Color32(25, 31, 35, 255);
    static readonly Color ItemTile = new Color32(34, 59, 58, 255);
    static readonly Color TileEdge = new Color32(59, 71, 75, 255);
    static readonly Color ItemEdge = new Color32(62, 116, 110, 255);
    static InventorySandbox openChest;
    static readonly System.Collections.Generic.List<InventorySandbox> activePanels = new();
    HandSystem handSystem;

    bool storageWindow;
    [System.NonSerialized] public bool bagWindow;

    void Awake() { storageWindow = GetComponent<StorageCrate>() != null || GetComponent<SupplyBin>() != null; }
    void OnEnable()
    {
        activePanels.Add(this);
        if (storageWindow)
        {
            var previous = openChest;
            openChest = this;
            if (previous != null && previous != this)
            {
                var crate = previous.GetComponent<StorageCrate>();
                var bin = previous.GetComponent<SupplyBin>();
                if (crate != null) crate.CloseForOtherStorage();
                else if (bin != null) bin.CloseForOtherStorage();
                else previous.enabled = false;
            }
        }
    }
    void OnDisable()
    {
        activePanels.Remove(this);
        if (openChest == this) openChest = null;
        if (dragSource == this) ClearDrag();
    }

    void Start()
    {
        handSystem = Object.FindFirstObjectByType<HandSystem>();
        if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "--inventory-self-test") >= 0)
        {
            var definition = Resources.Load<ItemDefinition>("WorldItems/WaterBottleDefinition");
            var obj = new GameObject("integration-test-item");
            var item = obj.AddComponent<ItemComponent>(); item.Initialize(definition);
            bool ok = definition != null && definition.ItemName == "Water bottle"
                && definition.ItemIcon != null && definition.ItemDimensions == new Vector2Int(1, 2)
                && definition.GetFootprint().Length == 2 && IsEmpty();
            ok &= bag.TryPlace(item, new Vector2Int(0, 0), 0) && bag.GetItem(0, 1) == item && item.Container == bag;
            item.Rotate();
            ok &= item.Rotation == 1 && bag.GetItem(1, 0) == item && bag.GetItem(0, 1) == null;
            ok &= !bag.TryPlace(item, new Vector2Int(5, 3), 0) && bag.GetItem(1, 0) == item;
            ok &= bag.Remove(item) && item.Container == null && bag.GetItem(0, 0) == null;
            Debug.Log(ok ? "INVENTORY_INTEGRATION_PASS" : "INVENTORY_INTEGRATION_FAIL");
            Application.Quit(ok ? 0 : 1);
            return;
        }
        if (!storageWindow && !bagWindow) { RetireFixedStowage(); return; }
        AddStartingItems();
        if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "--inventory-screenshot") >= 0) StartCoroutine(Capture());
    }
    // A stowage panel's starting items are a once-per-session grant. PlayerLoadoutCarry carries everything the
    // panel held through each hop and restores it on arrival, so re-adding the authored list on every reload of
    // the same scene minted one extra starter satchel per hub round trip (kanban t_000de8ee). Crate windows ride
    // the persistent ship and only Start once anyway, so they keep their original behaviour.
    static readonly System.Collections.Generic.HashSet<string> seededPanels = new System.Collections.Generic.HashSet<string>();
    void AddStartingItems()
    {
        if (bag == null || startingItems == null) return;
        if (!storageWindow && !seededPanels.Add(gameObject.scene.name + "/" + name)) return;
        foreach (var definition in startingItems)
        {
            if (definition == null || definition.IsBag) continue;
            var obj = new GameObject(definition.ItemName + " (stored)");
            obj.transform.SetParent(transform, false);
            var item = obj.AddComponent<ItemComponent>();
            item.Initialize(definition);
            if (!bag.TryAutoPlace(item))
            {
                Debug.LogError("Could not place starting item in storage: " + definition.ItemName);
                Destroy(obj);
            }
        }
    }
    // Keep non-bag starter grants from older hub scenes. The permanent pack is owned by the player.
    void RetireFixedStowage()
    {
        if (seededPanels.Add(gameObject.scene.name + "/" + name))
        {
            var hands = Object.FindFirstObjectByType<HandSystem>();
            Vector3 origin = hands != null ? hands.transform.position : transform.position;
            var grants = new System.Collections.Generic.List<ItemDefinition>();
            if (startingItems != null) foreach (var d in startingItems) if (d != null && !d.IsBag) grants.Add(d);
            for (int i = 0; i < grants.Count; i++)
            {
                var item = SpawnPickup(grants[i], origin + new Vector3(0.75f + 0.75f * i, -0.6f, 0f));
                Debug.Log("[Backpack] starter " + grants[i].ItemName + (item != null ? " placed at the player's feet " + item.transform.position.ToString("0.##") : " could not be spawned"));
            }
        }
        Debug.Log("[Backpack] fixed stowage panel '" + name + "' retired: storage now comes from the equipped bag");
        gameObject.SetActive(false);
    }
    static ItemComponent SpawnPickup(ItemDefinition definition, Vector3 position)
    {
        foreach (var prefab in Resources.LoadAll<GameObject>("WorldItems"))
        {
            var template = prefab.GetComponent<ItemComponent>();
            if (template == null || template.Definition != definition) continue;
            var go = Instantiate(prefab, position, Quaternion.identity);
            go.name = prefab.name;
            return go.GetComponent<ItemComponent>();
        }
        return null;
    }
    bool IsEmpty()
    {
        if (bag == null) return false;
        var dimensions = bag.ContainerDimensions;
        for (int y = 0; y < dimensions.y; y++) for (int x = 0; x < dimensions.x; x++)
            if (bag.GetItem(x, y) != null) return false;
        return true;
    }
    public bool TryUseBag()
    {
        if (handSystem == null) handSystem = Object.FindFirstObjectByType<HandSystem>();
        if (handSystem != null && handSystem.TryGetComponent<PlayerMovement>(out var movement) && movement.IsSwitchingMode)
        {
            dragging = null;
            return false;
        }
        return handSystem != null && handSystem.TryStoreActiveItem(bag);
    }
    IEnumerator Capture()
    {
        yield return new WaitForSecondsRealtime(2);
        ScreenCapture.CaptureScreenshot("inventory-homeship.png");
        yield return new WaitForSecondsRealtime(1);
        Application.Quit();
    }
    static void Fill(Rect r, Color color)
    {
        Color previous = GUI.color; GUI.color = color; GUI.DrawTexture(r, Texture2D.whiteTexture); GUI.color = previous;
    }

    public static bool PointerOverStorage(Vector2 screenPosition)
    {
        Vector2 guiPosition = new Vector2(
            screenPosition.x,
            Screen.height - screenPosition.y
        );

        foreach (var panel in activePanels)
        {
            if (panel == null || !panel.isActiveAndEnabled || panel.bag == null)
                continue;

            if (panel.GetPanelRect().Contains(guiPosition))
                return true;
        }

        return false;
    }

    internal static void BeginHandDrag(HandSystem hands, HandSystem.HandSlot hand)
    {
        if (Time.timeScale == 0f || hands == null || hands.IsHandReserved(hand) || hands.IsDragHandReserved(hand)) return;
        var held = hands.HeldItem(hand);
        if (held == null) return;
        ClearDrag();
        dragging = held;
        dragHands = hands;
        dragHand = hand;
        dragRotation = held.Rotation;
    }

    static void ClearDrag()
    {
        dragging = null;
        dragSource = null;
        dragHands = null;
        dragAnchor = Vector2Int.zero;
    }

    internal static void DropHandDrag(Vector2 screenPoint)
    {
        if (dragHands == null || dragging == null) return;
        if (Time.timeScale > 0f && dragHands.HeldItem(dragHand) == dragging &&
            !(dragHands.GetComponent<PlayerMovement>()?.IsSwitchingMode ?? false))
            Drop(screenPoint);
        ClearDrag();
    }

    internal static void CancelHandDrag(HandSystem hands, HandSystem.HandSlot hand)
    {
        if (dragHands == hands && dragHand == hand) ClearDrag();
    }

    static void Drop(Vector2 screenPoint)
    {
        Vector2 pointer = new Vector2(screenPoint.x, Screen.height - screenPoint.y);
        foreach (var panel in activePanels)
        {
            if (!panel.isActiveAndEnabled || panel.bag == null) continue;
            if (!panel.GetPanelRect().Contains(pointer)) continue;
            var grid = panel.GetGridRect();
            var position = GridCellAt(grid, pointer) - dragAnchor;
            if (grid.Contains(pointer) && panel.CanPlace(dragging, position, dragRotation))
            {
                if (dragHands != null)
                    dragHands.TryStoreHeldItem(dragHand, dragging, panel.bag, position, dragRotation);
                else
                    panel.MoveFromGrid(dragSource.bag, dragging, position, dragRotation);
            }
            return;
        }

        var ui = FindFirstObjectByType<HandUI>();
        if (ui == null || !ui.TryGetHandAt(screenPoint, out var hand)) return;
        if (dragHands != null)
            dragHands.TryTransferHeldItem(dragHand, hand, dragging);
        else if (dragSource.handSystem != null)
            dragSource.handSystem.TryTakeItemFromInventory(dragSource.bag, dragging, hand);
    }

    void MoveFromGrid(InventoryContainer source, ItemComponent item, Vector2Int position, int rotation)
    {
        if (source == bag)
        {
            bag.TryPlace(item, position, rotation);
            return;
        }
        var previousCell = item.GridPosition;
        var previousRotation = item.Rotation;
        if (!source.Remove(item)) return;
        if (bag.TryPlace(item, position, rotation))
            item.transform.SetParent(bag.transform, true);
        else
            source.TryPlace(item, previousCell, previousRotation);
    }

    static Vector2Int GridCellAt(Rect grid, Vector2 pointer) => new Vector2Int(
        Mathf.FloorToInt((pointer.x - grid.x) / Cell), Mathf.FloorToInt((pointer.y - grid.y) / Cell));

    internal static bool HasActiveDrag => dragging != null;

    internal static bool CanDropInHand(HandSystem hands, HandSystem.HandSlot hand)
        => HasActiveDrag && Time.timeScale > 0 && !(dragHands == hands && dragHand == hand) &&
           hands.HeldItem(hand) == null && !hands.IsHandReserved(hand) && !hands.IsDragHandReserved(hand);

    void Update()
    {
        if (Time.timeScale == 0f) { ClearDrag(); return; }
        if (bag == null || Mouse.current == null) return;
        if (handSystem == null) handSystem = FindFirstObjectByType<HandSystem>();
        if (handSystem != null && handSystem.TryGetComponent<PlayerMovement>(out var movement) && movement.IsSwitchingMode)
        {
            ClearDrag();
            return;
        }

        var mouse = Mouse.current;
        Vector2 screen = mouse.position.ReadValue();
        Vector2 point = new Vector2(screen.x, Screen.height - screen.y);
        var grid = GetGridRect();
        if (mouse.leftButton.wasPressedThisFrame && grid.Contains(point))
        {
            var hovered = GridCellAt(grid, point);
            var item = bag.GetItem(hovered.x, hovered.y);
            if (item != null)
            {
                if (handSystem != null && handSystem.TryLoadActiveShellInto(item)) return;
                ClearDrag();
                dragging = item;
                dragSource = this;
                dragRotation = item.Rotation;
                dragAnchor = hovered - item.GridPosition;
            }
        }
        if (dragSource == this && Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame)
            RotateDrag();
        if (dragSource == this && mouse.leftButton.wasReleasedThisFrame)
        {
            Drop(screen);
            ClearDrag();
        }
    }

    internal static void RotateDrag()
    {
        if (dragging == null) return;
        dragRotation = (dragRotation + 1) % 4;
        dragAnchor = Vector2Int.zero;
    }

    void OnGUI()
    {
        if (Time.timeScale == 0f || bag == null || Event.current.type != EventType.Repaint) return;
        var dimensions = bag.ContainerDimensions;
        var panel = GetPanelRect();
        var grid = GetGridRect();
        var screen = Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;
        var point = new Vector2(screen.x, Screen.height - screen.y);
        var hovered = GridCellAt(grid, point);
        bool inGrid = grid.Contains(point);
        DrawFrame(panel, GameplayUiStyle.Edge, GameplayUiStyle.Panel);
        var heading = new GUIStyle(GUI.skin.label)
        {
            fontSize = Mathf.RoundToInt(15 * Scale),
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleLeft,
            normal = { textColor = GameplayUiStyle.Text }
        };
        var counter = new GUIStyle(heading) { alignment = TextAnchor.MiddleRight, fontSize = Mathf.RoundToInt(13 * Scale) };
        Rect header = new Rect(grid.x, panel.y + 1, grid.width, Header - 2);
        var supplyBin = GetComponent<SupplyBin>();
        string panelTitle = supplyBin != null ? supplyBin.Category.ToString() : storageWindow ? "Chest" : "Backpack";
        GUI.Label(header, panelTitle, heading);
        int used = 0;
        for (int y = 0; y < dimensions.y; y++) for (int x = 0; x < dimensions.x; x++)
        {
            var cell = new Rect(grid.x + x * Cell, grid.y + y * Cell, Cell, Cell);
            var item = bag.GetItem(x, y);
            if (item != null) used++;
            if (item == null || item == dragging)
            {
                DrawFrame(cell, TileEdge, Tile);
                continue;
            }
            Fill(cell, ItemTile);
            if (bag.GetItem(x - 1, y) != item) Fill(new Rect(cell.x, cell.y, 1, Cell), ItemEdge);
            if (bag.GetItem(x + 1, y) != item) Fill(new Rect(cell.xMax - 1, cell.y, 1, Cell), ItemEdge);
            if (bag.GetItem(x, y - 1) != item) Fill(new Rect(cell.x, cell.y, Cell, 1), ItemEdge);
            if (bag.GetItem(x, y + 1) != item) Fill(new Rect(cell.x, cell.yMax - 1, Cell, 1), ItemEdge);
        }
        GUI.Label(header, $"{used} / {dimensions.x * dimensions.y}", counter);
        // Draw one visual label/icon per item, not once per occupied cell.
        var drawn = new System.Collections.Generic.HashSet<ItemComponent>();
        for (int y = 0; y < dimensions.y; y++) for (int x = 0; x < dimensions.x; x++)
        {
            var item = bag.GetItem(x, y);
            if (item == null || item == dragging || !drawn.Add(item)) continue;
            DrawItem(item, grid, item.GridPosition, item.Rotation);
        }
        if (dragging != null && inGrid)
        {
            var pos = hovered - dragAnchor;
            bool valid = inGrid && CanPlace(dragging, pos, dragRotation);
            foreach (var cell in InventoryGrid<ItemComponent>.Rotate(dragging.Definition.GetFootprint(), dragRotation))
            {
                var r = new Rect(grid.x + (pos.x + cell.X) * Cell + 2, grid.y + (pos.y + cell.Y) * Cell + 2, Cell - 4, Cell - 4);
                DrawFrame(r, valid ? GameplayUiStyle.Amber : GameplayUiStyle.Danger,
                    valid ? new Color32(98, 67, 26, 238) : new Color32(86, 41, 44, 238));
            }
            DrawItem(dragging, grid, pos, dragRotation);
        }
    }
    bool CanPlace(ItemComponent item, Vector2Int position, int rotation)
    {
        var shape = InventoryGrid<ItemComponent>.Rotate(item.Definition.GetFootprint(), rotation);
        var offsets = new Vector2Int[shape.Length];
        for (int i = 0; i < shape.Length; i++) offsets[i] = new Vector2Int(shape[i].X, shape[i].Y);
        return bag.CanFit(item, position, offsets);
    }
    void DrawItem(ItemComponent item, Rect grid, Vector2Int pos, int rotation)
    {
        var shape = InventoryGrid<ItemComponent>.Rotate(item.Definition.GetFootprint(), rotation);
        int w = 0, h = 0; foreach (var p in shape) { w = Mathf.Max(w, p.X + 1); h = Mathf.Max(h, p.Y + 1); }
        Rect r = new Rect(grid.x + pos.x * Cell, grid.y + pos.y * Cell, w * Cell - 4, h * Cell - 4);
        DrawItemIcon(item, r, rotation);
    }

    internal static void DrawWorldDragPreview()
    {
        if (Event.current.type != EventType.Repaint || !HasActiveDrag || Time.timeScale == 0f || Mouse.current == null)
            return;
        Vector2 screen = Mouse.current.position.ReadValue();
        var point = new Vector2(screen.x, Screen.height - screen.y);
        foreach (var panel in activePanels)
            if (panel.bag != null && panel.GetGridRect().Contains(point)) return;

        float size = Cell * 1.45f;
        var rect = new Rect(point.x - size / 2, point.y - size / 2, size, size);
        int previousDepth = GUI.depth;
        GUI.depth = -100;
        DrawFrame(rect, GameplayUiStyle.Edge, GameplayUiStyle.Panel);
        var icon = new Rect(rect.x + 4, rect.y + 4, rect.width - 8, rect.height - 8);
        DrawItemIcon(dragging, icon, dragRotation);
        GUI.depth = previousDepth;
    }

    static void DrawItemIcon(ItemComponent item, Rect r, int rotation)
    {
        if (item.Definition.ItemIcon != null)
        {
            var sprite = item.Definition.ItemIcon; var t = sprite.texture; var sr = sprite.textureRect;
            bool vertical = (rotation & 1) != 0;
            float scale = Mathf.Min((vertical ? r.height : r.width) / sr.width,
                (vertical ? r.width : r.height) / sr.height);
            var iconRect = new Rect(r.center.x - sr.width * scale / 2f, r.center.y - sr.height * scale / 2f,
                sr.width * scale, sr.height * scale);
            Matrix4x4 matrix = GUI.matrix;
            if (rotation != 0) GUIUtility.RotateAroundPivot(rotation * 90f, r.center);
            GUI.DrawTextureWithTexCoords(iconRect, t, new Rect(sr.x / t.width, sr.y / t.height, sr.width / t.width, sr.height / t.height));
            GUI.matrix = matrix;
        }
        else
        {
            var style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 12, normal = { textColor = Color.white } };
            GUI.Label(r, item.Definition.ItemName, style);
        }
    }

    static void DrawFrame(Rect rect, Color border, Color fill)
    {
        Fill(rect, border);
        Fill(new Rect(rect.x + 1, rect.y + 1, rect.width - 2, rect.height - 2), fill);
    }

    Rect GetGridRect()
    {
        var panel = GetPanelRect();
        return new Rect(panel.x + Padding, panel.y + Header, panel.width - 2 * Padding, panel.height - Header - Padding);
    }

    public Rect PanelRect => bag != null ? GetPanelRect() : new Rect();
    Rect GetPanelRect()
    {
        Vector2Int dimensions = bag.ContainerDimensions;
        float width = dimensions.x * Cell + Padding * 2;
        float height = dimensions.y * Cell + Header + Padding;
        if (bagWindow && openChest != null && openChest.bag != null)
        {
            var chest = openChest.GetPanelRect();
            if (chest.yMax + Padding + height <= Screen.height - 64 * Scale)
                return new Rect(chest.x, chest.yMax + Padding, width, height);
            return new Rect(chest.xMax + Padding, chest.y, width, height);
        }
        if (centerOnScreen && !storageWindow && !bagWindow)
            return new Rect((Screen.width - width) / 2, (Screen.height - height) / 2, width, height);
        return new Rect(Mathf.Round(17 * Scale), Mathf.Round(70 * Scale), width, height);
    }
}
