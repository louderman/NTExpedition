using System.Collections;
using UnityEngine;

// Temporary sample storage shown in HomeShip.
public class InventorySandbox : MonoBehaviour
{
    public InventoryContainer bag;
    [SerializeField] ItemDefinition[] startingItems;
    [SerializeField] private bool centerOnScreen;
    ItemComponent dragging;
    int dragRotation;
    Vector2Int dragAnchor;
    const float Cell = 32f;
    const float Gap = 0f;
    Texture2D tileTexture, pieceTexture, sidebarTop, sidebarMid, sidebarBottom, exitIcon;
    HandSystem handSystem;

    // A crate storage window and the always-on sample panel both default to the same panel rect
    // (24, 70), so while a crate window is open the sample panel used to draw on top of it and
    // swallow the clicks that belonged to the crate grid. The crate window is modal: this panel
    // neither draws nor handles pointer input while another storage window is open.
    bool storageWindow;
    static int openStorageWindows;
    // Backpack slot (kanban t_072618ed): the equipped bag's window is this same panel, driven by BackpackEquipment
    // with `bag` pointed at that bag instance's own grid. Every other non-crate panel was the old fixed 6x4
    // player stowage ("Storage"), which is retired at Start so the player has no capacity without a bag.
    [System.NonSerialized] public bool bagWindow;
    [System.NonSerialized] public string title;
    void Awake() { storageWindow = GetComponent<StorageCrate>() != null; }
    void OnEnable() { if (storageWindow) openStorageWindows++; }
    void OnDisable() { if (storageWindow) openStorageWindows--; }
    Texture2D LoadTexture(string name)
    {
        var texture = Resources.Load<Texture2D>("FrontierInventory/" + name);
        if (texture != null) texture.filterMode = FilterMode.Point;
        return texture;
    }
    static readonly Color Frame = new Color(.07f, .07f, .08f, .97f);
    static readonly Color Tile = new Color(.17f, .17f, .19f, 1f);
    static readonly Color ItemTile = new Color(.29f, .30f, .32f, 1f);
    static readonly Color Border = new Color(.04f, .04f, .05f, 1f);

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
        tileTexture = LoadTexture("tile_empty_opaque"); pieceTexture = LoadTexture("piece_center");
        sidebarTop = LoadTexture("sidebar_top"); sidebarMid = LoadTexture("sidebar_mid");
        sidebarBottom = LoadTexture("sidebar_bottom"); exitIcon = LoadTexture("exit");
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
            if (definition == null) continue;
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
    // The authored hub panel was a fixed player inventory that existed without any bag, and it held the starter
    // Basic satchel - which would trap the first bag inside storage that now requires a bag. Its authored starting
    // items are handed out once per session as world pickups at the player's feet instead (with the second bag
    // type beside them), and the panel is switched off. The scene itself is not edited.
    const string StarterBackpack = "WorldItems/BackpackDefinition";
    void RetireFixedStowage()
    {
        if (seededPanels.Add(gameObject.scene.name + "/" + name))
        {
            var hands = Object.FindFirstObjectByType<HandSystem>();
            Vector3 origin = hands != null ? hands.transform.position : transform.position;
            var grants = new System.Collections.Generic.List<ItemDefinition>();
            if (startingItems != null) foreach (var d in startingItems) if (d != null) grants.Add(d);
            var backpack = Resources.Load<ItemDefinition>(StarterBackpack);
            if (backpack != null && !grants.Contains(backpack)) grants.Add(backpack);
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
        var panels = Object.FindObjectsByType<InventorySandbox>(FindObjectsSortMode.None);

        Vector2 guiPosition = new Vector2(
            screenPosition.x,
            Screen.height - screenPosition.y
        );

        foreach (var panel in panels)
        {
            if (panel == null || !panel.isActiveAndEnabled || panel.bag == null)
                continue;
            if (!panel.storageWindow && openStorageWindows > 0)
                continue;   // hidden behind an open crate window

            if (panel.GetPanelRect().Contains(guiPosition))
                return true;
        }

        return false;
    }

    void OnGUI()
    {
        // IMGUI draws after uGUI; hide it and cancel any drag while an overlay owns input.
        if (Time.timeScale == 0f) { dragging = null; return; }
        if (bag == null) return;
        // The ship's crate window rides the persistent ship (HomeShipStaging) into every map, but Start() cached
        // the hand system of the scene it was authored in. After a hop that reference is a destroyed object, so
        // both the click-to-store and the drag-out retrieve below silently did nothing aboard (kanban t_000de8ee).
        if (handSystem == null) handSystem = Object.FindFirstObjectByType<HandSystem>();
        if (handSystem != null && handSystem.TryGetComponent<PlayerMovement>(out var movement) && movement.IsSwitchingMode)
        {
            dragging = null;
            return;
        }
        // While an open crate storage window exists it owns the pointer and the screen space.
        if (!storageWindow && openStorageWindows > 0) return;

        var dimensions = bag.ContainerDimensions;
        float width = dimensions.x * Cell, height = dimensions.y * Cell;

        // A compact SS14-inspired floating storage, no per-cell buttons.
        //Rect panel = new Rect(24, 70, width + 32, height + 24);
        Rect panel = GetPanelRect();
        Rect grid = new Rect(panel.x + 32, panel.y + 24, width, height);
        Event e = Event.current;
        Vector2Int hovered = new Vector2Int(Mathf.FloorToInt((e.mousePosition.x - grid.x) / Cell), Mathf.FloorToInt((e.mousePosition.y - grid.y) / Cell));
        bool inGrid = grid.Contains(e.mousePosition);
        if (e.type == EventType.MouseDown && e.button == 0 && panel.Contains(e.mousePosition)
            && handSystem != null && handSystem.HeldItem(handSystem.CurrentHandSlot) != null)
        {
            if (inGrid && handSystem.TryLoadActiveShellInto(bag.GetItem(hovered.x, hovered.y)))
            {
                e.Use();
                return;
            }
            if (!TryUseBag()) Debug.Log("Inventory full: held item was not stored");
            e.Use();
            return;
        }
        if (e.type == EventType.MouseDown && e.button == 0 && inGrid)
        {
            var item = bag.GetItem(hovered.x, hovered.y);
            if (item != null) { dragging = item; dragRotation = item.Rotation; dragAnchor = hovered - item.GridPosition; e.Use(); }
        }
        else if (e.type == EventType.KeyDown && e.keyCode == KeyCode.R && dragging != null)
        {
            dragRotation = (dragRotation + 1) % 4; dragAnchor = Vector2Int.zero; e.Use();
        }
        else if (e.type == EventType.MouseUp && e.button == 0 && dragging != null)
        {
            if (inGrid)
            {
                bag.TryPlace(dragging, hovered - dragAnchor, dragRotation);
            }
            else if (!panel.Contains(e.mousePosition) && handSystem != null)
            {
                handSystem.TryTakeItemFromInventory(bag, dragging);
            }

            dragging = null;
            e.Use();
        }

        if (e.type != EventType.Repaint) return;
        Fill(panel, Border); Fill(new Rect(panel.x + 3, panel.y + 3, panel.width - 6, panel.height - 6), Frame);
        var title = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold, normal = { textColor = new Color(.8f, .8f, .82f) } };
        GUI.Label(new Rect(panel.x + 12, panel.y + 2, panel.width - 24, 22), string.IsNullOrEmpty(this.title) ? "Storage" : this.title, title);
        for (int y = 0; y < dimensions.y; y++)
        {
            var sidebar = y == 0 ? sidebarTop : (y == dimensions.y - 1 ? sidebarBottom : sidebarMid);
            if (sidebar != null) GUI.DrawTexture(new Rect(panel.x, grid.y + y * Cell, Cell, Cell), sidebar);
        }
        for (int y = 0; y < dimensions.y; y++) for (int x = 0; x < dimensions.x; x++)
        {
            Rect r = new Rect(grid.x + x * Cell, grid.y + y * Cell, Cell - Gap, Cell - Gap);
            if (tileTexture != null) GUI.DrawTexture(r, tileTexture); else Fill(r, Tile);
            var item = bag.GetItem(x, y);
            if (item != null && item != dragging)
            {
                if (pieceTexture != null) GUI.DrawTexture(r, pieceTexture); else Fill(r, ItemTile);
            }
        }
        // Draw one visual label/icon per item, not once per occupied cell.
        var drawn = new System.Collections.Generic.HashSet<ItemComponent>();
        for (int y = 0; y < dimensions.y; y++) for (int x = 0; x < dimensions.x; x++)
        {
            var item = bag.GetItem(x, y);
            if (item == null || item == dragging || !drawn.Add(item)) continue;
            DrawItem(item, grid, item.GridPosition, item.Rotation);
        }
        if (dragging != null)
        {
            var pos = hovered - dragAnchor;
            bool valid = inGrid && CanPlace(dragging, pos, dragRotation);
            foreach (var cell in InventoryGrid<ItemComponent>.Rotate(dragging.Definition.GetFootprint(), dragRotation))
            {
                var r = new Rect(grid.x + (pos.x + cell.X) * Cell + 2, grid.y + (pos.y + cell.Y) * Cell + 2, Cell - Gap - 4, Cell - Gap - 4);
                Fill(r, valid ? new Color(.26f, .48f, .35f, .9f) : new Color(.55f, .21f, .21f, .9f));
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
        Rect r = new Rect(grid.x + pos.x * Cell, grid.y + pos.y * Cell, w * Cell - Gap, h * Cell - Gap);
        if (item.Definition.ItemIcon != null)
        {
            var sprite = item.Definition.ItemIcon; var t = sprite.texture; var sr = sprite.textureRect;
            float scale = Mathf.Min(r.width / sr.width, r.height / sr.height);
            var iconRect = new Rect(r.center.x - sr.width * scale / 2f, r.center.y - sr.height * scale / 2f,
                sr.width * scale, sr.height * scale);
            GUI.DrawTextureWithTexCoords(iconRect, t, new Rect(sr.x / t.width, sr.y / t.height, sr.width / t.width, sr.height / t.height));
        }
        else
        {
            var style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 12, normal = { textColor = Color.white } };
            GUI.Label(r, item.Definition.ItemName, style);
        }
    }

    public Rect PanelRect => bag != null ? GetPanelRect() : new Rect();
    Rect GetPanelRect()
    {
        Vector2Int dimensions = bag.ContainerDimensions;
        float width = dimensions.x * Cell + 32;
        float height = dimensions.y * Cell + 24;

        if (centerOnScreen)
        {
            return new Rect(
                (Screen.width - width) / 2f,
                (Screen.height - height) / 2f,
                width,
                height
            );
        }

        return new Rect(24, 70, width, height);
    }
}
