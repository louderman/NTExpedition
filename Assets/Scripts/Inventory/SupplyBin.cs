using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>Static ship receptacle for one supply category. It is deliberately not a StorageCrate/drag target.</summary>
public sealed class SupplyBin : MonoBehaviour
{
    public enum Kind { Food, Water }
    [SerializeField] Kind kind;
    InventoryContainer inventory;
    InventorySandbox panel;
    Collider2D hitbox;
    PlayerMovement player;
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
        inventory = GetComponent<InventoryContainer>();
        if (inventory == null) inventory = gameObject.AddComponent<InventoryContainer>();
        inventory.ConfigureCapacity(new Vector2Int(12, 8));
        panel = GetComponent<InventorySandbox>();
        if (panel == null) panel = gameObject.AddComponent<InventorySandbox>();
        panel.bag = inventory;
        panel.bagWindow = true;
        panel.enabled = false;
    }
    void Update()
    {
        if (player == null) player = FindFirstObjectByType<PlayerMovement>();
        if (player == null || hitbox == null || Mouse.current == null || Camera.main == null) return;
        bool close = Vector2.Distance(player.transform.position, hitbox.ClosestPoint(player.transform.position)) <= UseDistance;
        if (panel.enabled && !close) panel.enabled = false;
        if (!close || player.combatMode || player.IsSwitchingMode || Time.timeScale == 0f ||
            !Mouse.current.leftButton.wasPressedThisFrame || ExpeditionMenu.PointerOverInterface()) return;
        Vector2 point = Camera.main.ScreenToWorldPoint(Mouse.current.position.ReadValue());
        if (hitbox.OverlapPoint(point)) panel.enabled = !panel.enabled;
    }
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
    void OnGUI()
    {
        if (kind != Kind.Food || SceneManager.GetActiveScene().name == "Main Menu") return;
        var settings = GameplaySettings.Expedition;
        int growth = settings == null ? 0 : settings.requirementIncreasePerLevel * Mathf.Max(0, RoomRunState.RoomsVisited - 1);
        int foodNeed = (settings == null ? 3 : settings.requiredFood) + growth;
        int waterNeed = (settings == null ? 3 : settings.requiredWater) + growth;
        var food = Find(Kind.Food); var water = Find(Kind.Water);
        int f = food == null ? 0 : food.Count, w = water == null ? 0 : water.Count;
        var style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleLeft, fontSize = Mathf.Clamp(Screen.height / 45, 16, 28), richText = true, padding = new RectOffset(12, 12, 8, 8) };
        string fc = f >= foodNeed ? "#75E6A0" : "white", wc = w >= waterNeed ? "#75E6A0" : "white";
        GUI.Box(new Rect(Screen.width - 250, 18, 228, 84), $"<color={fc}>Food: {f}/{foodNeed}{(f >= foodNeed ? "  ✓" : "")}</color>\n<color={wc}>Water: {w}/{waterNeed}{(w >= waterNeed ? "  ✓" : "")}</color>", style);
    }
}
