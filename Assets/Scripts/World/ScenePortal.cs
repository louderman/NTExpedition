using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using System.Collections.Generic;

// AI-assisted bounded demo: click a nearby ship console, or walk into the arena return zone.
[RequireComponent(typeof(Collider2D))]
public class ScenePortal : MonoBehaviour
{
    [SerializeField] private string destinationScene;
    /// <summary>
    /// Dan's rule: two or more names here = the console rolls a fresh coin flip on every launch, so the
    /// pick must happen at the moment of travel, never be resolved once and cached. Empty list leaves
    /// the fixed destinationScene in charge (DebugArena stays the fallback / test entry).
    /// </summary>
    [SerializeField] private string[] randomDestinations;
    [Tooltip("When assigned, this portal chooses from the configured combat rooms instead of using Destination Scene.")]
    [SerializeField] private RoomGenerationConfig randomRoomConfig;
    [SerializeField] private bool enterToTravel;
    [SerializeField] private PlayerMovement player;
    [SerializeField] private float interactionDistance = 2f;
    private Collider2D portalCollider;
    private bool travelling;
    private GameObject consoleOutline;
    private readonly List<SpriteRenderer> outlineParts = new List<SpriteRenderer>();
    private readonly List<GameObject> outlineRoots = new List<GameObject>();
    private Material outlineMaterial;
    private bool consoleHovered;
    private GUIStyle consolePromptStyle;

    void Awake()
    {
        portalCollider = GetComponent<Collider2D>();
        // The ship console rides the persistent ship (HomeShipStaging), so it survives the load it triggers: the
        // one-shot `travelling` guard would otherwise stay set for the rest of the session and the console would
        // be dead in every map the player arrives in. Clear it once the destination scene is up.
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        ClearConsoleOutline();
        if (outlineMaterial != null) Destroy(outlineMaterial);
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        travelling = false;
    }

    void Update()
    {
        // The ship console rides the persistent ship (HomeShipStaging): after a scene hop its authored `player`
        // reference is the player of the unloaded scene, so re-resolve it before the null guard below.
        if (player == null) player = FindFirstObjectByType<PlayerMovement>();

        UpdateConsoleOutline();

        if (enterToTravel || travelling || player == null || player.combatMode || Time.timeScale == 0f) return;
        if (Mouse.current == null || !Mouse.current.leftButton.wasPressedThisFrame) return;
        if (ExpeditionMenu.PointerOverInterface()) return;
        if (Camera.main == null) return;
        // Pointer pixels must be converted before testing against a world collider.
        Vector2 point = Camera.main.ScreenToWorldPoint(Mouse.current.position.ReadValue());
        if (portalCollider.OverlapPoint(point) &&
            Vector2.Distance(player.transform.position, transform.position) <= interactionDistance)
            Travel();
    }

    void UpdateConsoleOutline()
    {
        if (randomRoomConfig == null || enterToTravel || player == null || Mouse.current == null || Camera.main == null ||
            Time.timeScale == 0f || ExpeditionMenu.PointerOverInterface()) { consoleHovered = false; ClearConsoleOutline(); return; }
        Vector2 cursor = Mouse.current.position.ReadValue();
        Vector2 point = Camera.main.ScreenToWorldPoint(new Vector3(cursor.x, cursor.y, -Camera.main.transform.position.z));
        if (!portalCollider.OverlapPoint(point)) { consoleHovered = false; ClearConsoleOutline(); return; }
        consoleHovered = true;
        float distance = Vector2.Distance(player.transform.position, portalCollider.ClosestPoint(player.transform.position));
        bool interactable = distance <= interactionDistance && !player.combatMode && !player.IsSwitchingMode;
        bool ready = SupplyBin.RequirementsMet();
        var renderers = GetComponentsInChildren<SpriteRenderer>(true);
        if (outlineParts.Count == 0) BuildConsoleOutline(renderers);
        Color color = interactable && ready ? Color.green : Color.red;
        foreach (var r in outlineParts) if (r != null) r.color = color;
    }

    void BuildConsoleOutline(SpriteRenderer[] renderers)
    {
        var shader = Resources.Load<Shader>("PickupOutline");
        if (shader == null) return;
        if (outlineMaterial == null) outlineMaterial = new Material(shader);
        foreach (var source in renderers)
        {
            if (source == null || source.sprite == null) continue;
            var root = new GameObject("Console outline"); root.transform.SetParent(source.transform, false);
            outlineRoots.Add(root);
            float pixel = 1f / source.sprite.pixelsPerUnit;
            for (int x=-1;x<=1;x++) for (int y=-1;y<=1;y++)
            {
                if (x==0 && y==0) continue;
                var go = new GameObject("outline"); go.transform.SetParent(root.transform, false);
                go.transform.localPosition = new Vector3(x*pixel,y*pixel,0);
                var r=go.AddComponent<SpriteRenderer>(); r.sprite=source.sprite; r.sharedMaterial=outlineMaterial;
                r.sortingLayerID=source.sortingLayerID; r.sortingOrder=source.sortingOrder-1; outlineParts.Add(r);
            }
        }
    }

    void ClearConsoleOutline()
    {
        foreach (var root in outlineRoots) if (root != null) Destroy(root);
        outlineRoots.Clear();
        outlineParts.Clear();
    }

    void OnGUI()
    {
        if (!consoleHovered || Camera.main == null || portalCollider == null) return;
        var screen = Camera.main.WorldToScreenPoint(portalCollider.bounds.center);
        if (screen.z <= 0f) return;
        bool withinRange = player != null && Vector2.Distance(player.transform.position, portalCollider.ClosestPoint(player.transform.position)) <= interactionDistance;
        string prompt = player != null && (player.combatMode || player.IsSwitchingMode) ? "Cannot launch during combat" :
            (!withinRange ? "Move closer to launch" : "Click to launch");
        if (withinRange && player != null && !player.combatMode && !player.IsSwitchingMode &&
            RoomRunState.RoomsVisited > 0 && !SupplyBin.RequirementsMet())
        {
            var settings = GameplaySettings.Expedition;
            int growth = settings == null ? 0 : settings.requirementIncreasePerLevel * Mathf.Max(0, RoomRunState.RoomsVisited - 1);
            int foodNeed = (settings == null ? 3 : settings.requiredFood) + growth;
            int waterNeed = (settings == null ? 3 : settings.requiredWater) + growth;
            var food = SupplyBin.Find(SupplyBin.Kind.Food); var water = SupplyBin.Find(SupplyBin.Kind.Water);
            int foodHave = food == null ? 0 : food.Count, waterHave = water == null ? 0 : water.Count;
            prompt = $"Need Food {foodHave}/{foodNeed}  |  Water {waterHave}/{waterNeed}";
        }
        if (consolePromptStyle == null)
            consolePromptStyle = new GUIStyle(GUI.skin.box) { fontSize = 24, alignment = TextAnchor.MiddleCenter, wordWrap = true, padding = new RectOffset(14, 14, 8, 8) };
        float width = Mathf.Clamp(consolePromptStyle.CalcSize(new GUIContent(prompt)).x + 28f, 220f, 560f);
        float height = Mathf.Max(42f, consolePromptStyle.CalcHeight(new GUIContent(prompt), width));
        GUI.Box(new Rect(screen.x - width * .5f, Screen.height - screen.y - height - 18f, width, height), prompt, consolePromptStyle);
    }

    void OnTriggerEnter2D(Collider2D other)
    {
        // Compare the actual player's physics root; enemies cannot activate this portal.
        if (!enterToTravel || other.attachedRigidbody == null) return;
        if (player == null) player = FindFirstObjectByType<PlayerMovement>();
        if (player == null) return;
        if (other.attachedRigidbody.gameObject == player.gameObject) Travel();
    }

    /// <summary>
    /// Resolves the destination for THIS trip. Called from Travel(), so with two entries it is a
    /// UnityEngine.Random.Range(0, 2) coin flip per launch instead of a choice made once per session.
    /// </summary>
    public string PickDestination()
    {
        if (randomDestinations != null && randomDestinations.Length > 0)
            return randomDestinations[UnityEngine.Random.Range(0, randomDestinations.Length)];
        return destinationScene;
    }

    /// <summary>True for the persistent ship's console while the ship is staged on an expedition map.</summary>
    public bool IsShipConsoleAwayFromHub =>
        (HomeShipStaging.IsAboardShip(transform) || GetComponentInParent<AttachableHomeShip>(true) != null) &&
        SceneManager.GetActiveScene().name != HomeShipStaging.HubSceneName;

    bool TryProvisionNextRound()
    {
        var settings = GameplaySettings.Expedition;
        if (settings == null || RoomRunState.RoomsVisited == 0) return true;

        int growth = settings.requirementIncreasePerLevel * (RoomRunState.RoomsVisited - 1);
        int foodNeeded = settings.requiredFood + growth;
        int waterNeeded = settings.requiredWater + growth;
        if (foodNeeded <= 0 && waterNeeded <= 0) return true;

        var foodBin = SupplyBin.Find(SupplyBin.Kind.Food);
        var waterBin = SupplyBin.Find(SupplyBin.Kind.Water);
        var food = foodBin == null ? new List<ItemComponent>() : foodBin.Inventory.Items();
        var water = waterBin == null ? new List<ItemComponent>() : waterBin.Inventory.Items();

        if (food.Count < foodNeeded || water.Count < waterNeeded)
        {
            return false;
        }

        ConsumeSupplies(foodBin.Inventory, food, foodNeeded);
        ConsumeSupplies(waterBin.Inventory, water, waterNeeded);
        return true;
    }

    static void ConsumeSupplies(InventoryContainer storage, List<ItemComponent> supplies, int count)
    {
        for (int i = 0; i < count; i++)
            if (storage.Remove(supplies[i])) Destroy(supplies[i].gameObject);
    }

    public void Travel()
    {
        if (travelling || Time.timeScale == 0f || (player != null && player.IsSwitchingMode)) return; // Multiple overlapping colliders must not load twice.
        string sceneToLoad = PickDestination();
        RoomGenerationConfig.RoomOption selectedRoom = null;

        // A ship console launches a fresh expedition from every scene. Fixed map-authored return
        // zones have no randomRoomConfig, so they continue to use destinationScene unchanged.
        if (randomRoomConfig != null)
        {
            List<RoomGenerationConfig.RoomOption> candidates =
                randomRoomConfig.GetSelectableRooms(RoomRunState.LastRoomScene);
            candidates.RemoveAll(room => !Application.CanStreamedLevelBeLoaded(room.sceneName));
            if (candidates.Count == 0)
            {
                Debug.LogError("The random-room config has no eligible scenes enabled in the Build Profile Scene List.", this);
                return;
            }

            selectedRoom = candidates[Random.Range(0, candidates.Count)];
            sceneToLoad = selectedRoom.sceneName;
        }

        if (!Application.CanStreamedLevelBeLoaded(sceneToLoad))
        {
            Debug.LogError($"Scene is not enabled in Build Settings: {sceneToLoad}", this);
            return;
        }

        if (selectedRoom != null)
        {
            if (!TryProvisionNextRound()) return;
            RoomRunState.ResetAwayTimer();
            int enemyCount = randomRoomConfig.GetEnemyCount(selectedRoom, RoomRunState.RoomsVisited);
            RoomRunState.PrepareRoom(sceneToLoad, enemyCount);
        }

        Debug.Log($"ScenePortal {name}: travelling to {sceneToLoad}", this);
        travelling = true;
        Time.timeScale = 1f;
        // Dan's rule: held + stowed items travel with the player; snapshot the loadout while this scene is alive.
        // The ship's own storage crate travels with the ship, so it is deliberately not the container captured
        // here (HomeShipStaging.SceneStorageContainer skips aboard containers; it falls back to the plain scene
        // lookup when there is no persistent ship).
        var hands = player != null ? player.GetComponent<HandSystem>() : null;
        PlayerLoadoutCarry.Capture(hands, HomeShipStaging.SceneStorageContainer());
        // An item being dragged is neither held nor stowed, so capture it before the scene changes.
        PlayerLoadoutCarry.CaptureDragged(player != null ? player.GetComponent<ItemDragSystem>() : null);
        var flow = FindAnyObjectByType<ExpeditionFlow>();
        if (flow != null) flow.Navigate(sceneToLoad);
        else SceneManager.LoadSceneAsync(sceneToLoad, LoadSceneMode.Single);
    }
}
