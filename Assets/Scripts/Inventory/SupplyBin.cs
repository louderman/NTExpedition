using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>Static ship receptacle for one supply category. It is deliberately not a StorageCrate/drag target.</summary>
public sealed class SupplyBin : MonoBehaviour
{
    public enum Kind { Food, Water }
    [SerializeField] Kind kind;
    [SerializeField] SpriteRenderer lidRenderer;
    [SerializeField] Sprite closedLidSprite;
    [SerializeField] Sprite openLidSprite;
    InventoryContainer inventory;
    InventorySandbox panel;
    Collider2D hitbox;
    PlayerMovement player;
    SpriteRenderer[] bodyRenderers;
    readonly System.Collections.Generic.List<SpriteRenderer> outlineRenderers = new();
    Material outlineMaterial;
    bool isOpen;
    bool hovering;
    bool inRange;
    static LootPool pool;
    const float UseDistance = 2f;

    public Kind Category => kind;
    public InventoryContainer Inventory => inventory;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Install() { SceneManager.sceneLoaded -= OnSceneLoaded; SceneManager.sceneLoaded += OnSceneLoaded; BindAll(); }
    static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => BindAll();
    static void BindAll()
    {
        foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (t.name != "FoodBin" && t.name != "WaterBin") continue;
            var bin = t.GetComponent<SupplyBin>();
            if (bin == null) bin = t.gameObject.AddComponent<SupplyBin>();
            bin.kind = t.name == "FoodBin" ? Kind.Food : Kind.Water;
            bin.Configure();
        }
    }
    void Awake() => Configure();
    void Configure()
    {
        hitbox = GetComponent<Collider2D>();
        if (lidRenderer == null)
            foreach (var renderer in GetComponentsInChildren<SpriteRenderer>(true))
                if (renderer.transform.name == "Lid") { lidRenderer = renderer; break; }
        if (lidRenderer != null && closedLidSprite == null) closedLidSprite = lidRenderer.sprite;
        bodyRenderers = GetComponentsInChildren<SpriteRenderer>(true);
        inventory = GetComponent<InventoryContainer>();
        if (inventory == null) inventory = gameObject.AddComponent<InventoryContainer>();
        inventory.ConfigureCapacity(new Vector2Int(12, 8));
        panel = GetComponent<InventorySandbox>();
        if (panel == null) panel = gameObject.AddComponent<InventorySandbox>();
        panel.bag = inventory;
        panel.bagWindow = false;
        panel.enabled = false;
    }
    void Update()
    {
        if (player == null) player = FindFirstObjectByType<PlayerMovement>();
        if (player == null || hitbox == null) return;
        inRange = Vector2.Distance(player.transform.position, hitbox.ClosestPoint(player.transform.position)) <= UseDistance;
        if (panel.enabled && !inRange) SetOpen(false);
        UpdateOutline();
        if (!inRange || player.combatMode || player.IsSwitchingMode || Time.timeScale == 0f || Mouse.current == null || Camera.main == null ||
            !Mouse.current.leftButton.wasPressedThisFrame || ExpeditionMenu.PointerOverInterface()) return;
        Vector2 point = Camera.main.ScreenToWorldPoint(Mouse.current.position.ReadValue());
        if (hitbox.OverlapPoint(point)) SetOpen(!isOpen);
    }
    void SetOpen(bool open)
    {
        isOpen = open;
        panel.enabled = open;
        if (lidRenderer != null && openLidSprite != null && closedLidSprite != null)
            lidRenderer.sprite = open ? openLidSprite : closedLidSprite;
    }
    internal void CloseForOtherStorage() { if (isOpen) SetOpen(false); }
    void UpdateOutline()
    {
        if (Mouse.current == null || Camera.main == null || !hitbox.enabled || Time.timeScale == 0f || ExpeditionMenu.PointerOverInterface())
        { ClearOutline(); return; }
        var p = Mouse.current.position.ReadValue();
        Vector2 world = Camera.main.ScreenToWorldPoint(new Vector3(p.x, p.y, -Camera.main.transform.position.z));
        hovering = hitbox.OverlapPoint(world);
        if (!hovering) { ClearOutline(); return; }
        if (outlineRenderers.Count == 0) BuildOutline();
        Color color = inRange && player != null && !player.combatMode ? Color.green : Color.red;
        foreach (var r in outlineRenderers) if (r != null) r.color = color;
    }
    void BuildOutline()
    {
        var shader = Resources.Load<Shader>("PickupOutline");
        if (shader == null) return;
        if (outlineMaterial == null) outlineMaterial = new Material(shader);
        foreach (var source in bodyRenderers)
        {
            if (source == null || source.sprite == null || source == lidRenderer) continue;
            float offset = 1f / source.sprite.pixelsPerUnit;
            for (int x=-1;x<=1;x++) for (int y=-1;y<=1;y++)
            {
                if (x==0 && y==0) continue;
                var go = new GameObject("Supply bin outline"); go.transform.SetParent(source.transform,false);
                go.transform.localPosition = new Vector3(x*offset,y*offset,0);
                var r=go.AddComponent<SpriteRenderer>(); r.sprite=source.sprite; r.sharedMaterial=outlineMaterial;
                r.sortingLayerID=source.sortingLayerID; r.sortingOrder=source.sortingOrder-1; outlineRenderers.Add(r);
            }
        }
    }
    void ClearOutline()
    {
        hovering=false;
        foreach(var r in outlineRenderers) if(r!=null) Destroy(r.gameObject);
        outlineRenderers.Clear();
    }
    void OnDestroy() { ClearOutline(); if(outlineMaterial!=null) Destroy(outlineMaterial); }
    public int Count => inventory == null ? 0 : inventory.Items().Count;
    public static bool Accepts(Transform container, ItemComponent item)
    {
        var bin = container.GetComponent<SupplyBin>();
        if (bin == null) return true;
        var category = CategoryOf(item);
        return category == (bin.kind == Kind.Food ? LootCategory.Food : LootCategory.Water);
    }
    public static LootCategory? CategoryOf(ItemComponent item)
    {
        if (item == null || item.Definition == null) return null;
        if (pool == null) pool = Resources.Load<LootPool>("ExplorationLoot");
        if (pool == null) return null;
        foreach (var e in pool.Entries) if (e != null && e.item == item.Definition) return e.category;
        return null;
    }
    public static SupplyBin Find(Kind kind)
    {
        foreach (var bin in Object.FindObjectsByType<SupplyBin>(FindObjectsSortMode.None))
            if (bin.kind == kind && bin.inventory != null) return bin;
        return null;
    }
    public static bool RequirementsMet()
    {
        var settings = GameplaySettings.Expedition;
        if (settings == null || RoomRunState.RoomsVisited == 0) return true;
        var food = Find(Kind.Food); var water = Find(Kind.Water);
        int foodNeeded = settings.RequiredSupplies(settings.requiredFood, RoomRunState.RoomsVisited);
        int waterNeeded = settings.RequiredSupplies(settings.requiredWater, RoomRunState.RoomsVisited);
        return food != null && water != null && food.Count >= foodNeeded && water.Count >= waterNeeded;
    }
    public static void ClearAllContents()
    {
        foreach (var bin in Object.FindObjectsByType<SupplyBin>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (bin.inventory == null) continue;
            foreach (var item in bin.inventory.Items())
                if (item != null && bin.inventory.Remove(item)) Object.Destroy(item.gameObject);
        }
    }
}
