using UnityEngine;
using UnityEngine.InputSystem;

// The crate is both an interaction target (click to open the storage UI) and a world fixture the drag
// system can pull around: it implements IDragTarget, which grants the drag leash and nothing else. It is
// deliberately NOT an ItemComponent, so no hand, container, throw or portal-carry path can ever see it.
[RequireComponent(typeof(Collider2D))]
public class StorageCrate : MonoBehaviour, IDragTarget
{
    [SerializeField] private InventorySandbox inventoryUI;
    [SerializeField] private PlayerMovement player;
    [SerializeField] private float interactionDistance = 2f;

    // Frontier/SS14 draws a crate as two layers on one entity: the fixed `base` body (on this
    // GameObject) plus the `Door` layer, which is the lid. That lid swaps state between `closed`
    // and `open` (EntityStorageVisuals: stateDoorClosed/stateDoorOpen). Only `base` was ported, so
    // the crate rendered without its lid; the lid layer now lives on the CrateLid child.
    [Header("Lid layer (SS14 crate door)")]
    [SerializeField] private SpriteRenderer lidRenderer;
    [SerializeField] private Sprite closedLidSprite;
    [SerializeField] private Sprite openLidSprite;

    private Collider2D crateCollider;
    private SpriteRenderer bodyRenderer;
    private bool isOpen;
    private bool hovering;
    private bool hoverCanGrab;
    private bool hoverBlockedByCombat;
    private GameObject outlineRoot;
    private SpriteRenderer[] outlineSprites;
    private Material outlineMaterial;
    private GUIStyle promptStyle;

    // ---------------------------------------------------------------- IDragTarget (world-only dragging)
    public InventoryContainer Storage => inventoryUI != null ? inventoryUI.bag : null;
    public Transform DragTransform => transform;
    public Collider2D DragCollider => crateCollider;
    public string DragLabel => name;

    // A fixture that is switched off, or whose collider is gone, cannot be taken hold of. Being draggable
    // never implies being pickable: this is the drag system's eligibility check, not an item one.
    public bool CanStartDrag => isActiveAndEnabled && crateCollider != null && crateCollider.enabled;
    public bool CanKeepDrag => CanStartDrag;

    // The drag indicator the hand HUD shows while this crate occupies a hand is the crate's OWN authored
    // body sprite - the SS14 `base` layer drawn on this GameObject - so the icon is the same art that is on
    // screen in the world and can never drift from it. No new asset, no scene reference, no scene edit.
    public Sprite DragIcon => bodyRenderer != null ? bodyRenderer.sprite : null;


    // Human-readable name for the hand status hotbar: "Dragging crate". Deliberately not the GameObject
    // name (StorageCrate), which would read like an internal identifier in the HUD.
    public string DragDisplayName => "crate";


    void OnEnable() { ItemDragSystem.RegisterFixture(this); }

    void OnDisable()
    {
        ItemDragSystem.UnregisterFixture(this);
        ClearHover();
    }

    void Awake()
    {
        crateCollider = GetComponent<Collider2D>();
        bodyRenderer = GetComponent<SpriteRenderer>();

        if (inventoryUI == null)
            inventoryUI = GetComponent<InventorySandbox>();

        // Only show inventory UI when the crate is open.
        if (inventoryUI != null)
            inventoryUI.enabled = false;

        SetLidOpen(false);
    }

    void Update()
    {
        // The crate is part of the persistent travelling ship (HomeShipStaging), so after a scene hop its
        // authored `player` reference can point at the player of the scene that was unloaded. Re-resolve it
        // instead of letting the crate go inert in the arriving scene.
        if (player == null) player = FindFirstObjectByType<PlayerMovement>();
        UpdateHoverFeedback();

        if (inventoryUI == null || player == null)
            return;

        bool inRange = Vector2.Distance(
            player.transform.position,
            crateCollider.ClosestPoint(player.transform.position)
        ) <= (GameplaySettings.Interaction?.grabDistance ?? interactionDistance);

        // Close the crate if the player moves too far away.
        if (isOpen && (!inRange || player.combatMode || player.IsSwitchingMode))
            SetOpen(false);

        if (!inRange || player.combatMode || player.IsSwitchingMode || Time.timeScale == 0f)
            return;

        // Ctrl + left click is the drag modifier: with Ctrl held the click means "drag this crate", so the
        // open/close interaction has to stay out of it. Without this the same click opened the crate AND
        // started a drag on whatever the drag system found nearby.
        if (CtrlHeld)
            return;

        if (Mouse.current == null || Camera.main == null ||
            !Mouse.current.leftButton.wasPressedThisFrame)
            return;
        if (ExpeditionMenu.PointerOverInterface()) return;

        Vector2 mouseWorld = Camera.main.ScreenToWorldPoint(
            Mouse.current.position.ReadValue()
        );

        // Pressing the crate opens or closes it
        if (crateCollider.OverlapPoint(mouseWorld))
            SetOpen(!isOpen);
    }

    void UpdateHoverFeedback()
    {
        if (player == null || crateCollider == null || !crateCollider.enabled ||
            Mouse.current == null || Camera.main == null || Time.timeScale == 0f ||
            ExpeditionMenu.PointerOverInterface())
        {
            ClearHover();
            return;
        }

        Vector2 screen = Mouse.current.position.ReadValue();
        Vector2 world = Camera.main.ScreenToWorldPoint(
            new Vector3(screen.x, screen.y, -Camera.main.transform.position.z));
        if (!crateCollider.OverlapPoint(world))
        {
            ClearHover();
            return;
        }

        var drag = player.GetComponent<ItemDragSystem>();
        if (drag != null && drag.DraggedTarget == this)
        {
            ClearHover();
            return;
        }

        hovering = true;
        float grabDistance = GameplaySettings.Interaction?.crateGrabDistance ?? 1.25f;
        bool inRange = Vector2.Distance(
            player.transform.position,
            crateCollider.ClosestPoint(player.transform.position)) <= grabDistance;
        hoverBlockedByCombat = player.combatMode || player.IsSwitchingMode;
        hoverCanGrab = inRange && !hoverBlockedByCombat && (drag == null || !drag.IsDragging);
        UpdateOutline(hoverCanGrab);
    }

    void UpdateOutline(bool inRange)
    {
        if (bodyRenderer == null || bodyRenderer.sprite == null) return;
        if (outlineRoot == null)
        {
            var shader = Resources.Load<Shader>("PickupOutline");
            if (shader == null) return;
            if (outlineMaterial == null) outlineMaterial = new Material(shader);

            outlineRoot = new GameObject("Pickup outline");
            outlineRoot.transform.SetParent(bodyRenderer.transform, false);
            outlineSprites = new SpriteRenderer[8];
            float offset = 1f / bodyRenderer.sprite.pixelsPerUnit;
            int n = 0;
            for (int x = -1; x <= 1; x++)
                for (int y = -1; y <= 1; y++)
                {
                    if (x == 0 && y == 0) continue;
                    var child = new GameObject("outline");
                    child.transform.SetParent(outlineRoot.transform, false);
                    child.transform.localPosition = new Vector3(x * offset, y * offset, 0f);
                    var renderer = child.AddComponent<SpriteRenderer>();
                    renderer.sprite = bodyRenderer.sprite;
                    renderer.sharedMaterial = outlineMaterial;
                    renderer.sortingLayerID = bodyRenderer.sortingLayerID;
                    renderer.sortingOrder = bodyRenderer.sortingOrder - 1;
                    renderer.flipX = bodyRenderer.flipX;
                    renderer.flipY = bodyRenderer.flipY;
                    outlineSprites[n++] = renderer;
                }
        }

        Color color = inRange ? Color.green : Color.red;
        foreach (var renderer in outlineSprites)
        {
            if (renderer != null)
            {
                renderer.sprite = bodyRenderer.sprite;
                renderer.color = color;
            }
        }
    }

    void ClearHover()
    {
        hovering = false;
        hoverCanGrab = false;
        hoverBlockedByCombat = false;
        if (outlineRoot != null) Destroy(outlineRoot);
        outlineRoot = null;
        outlineSprites = null;
    }

    void OnGUI()
    {
        if (!hovering || Camera.main == null || crateCollider == null) return;
        Vector3 screen = Camera.main.WorldToScreenPoint(crateCollider.bounds.center);
        if (screen.z <= 0f) return;

        string prompt = hoverCanGrab ? "Right-click to grab" :
            (hoverBlockedByCombat ? "Cannot grab during combat" : "Move closer to grab");

        if (promptStyle == null)
        {
            promptStyle = new GUIStyle(GUI.skin.box);
            promptStyle.fontSize = 30;
            promptStyle.alignment = TextAnchor.MiddleCenter;
        }

        var rect = new Rect(screen.x - 220f, Screen.height - screen.y - 52f, 440f, 48f);
        GUI.Box(rect, prompt, promptStyle);
    }

    void OnDestroy()
    {
        if (outlineMaterial != null) Destroy(outlineMaterial);
    }

    void SetOpen(bool open)
    {
        isOpen = open;
        inventoryUI.enabled = open;
        SetLidOpen(open);
    }

    internal void CloseForOtherStorage() { if (isOpen) SetOpen(false); }

    // SS14 `EntityStorageVisuals`: the door layer shows `closed` while shut and `open` while open.
    void SetLidOpen(bool open)
    {
        if (lidRenderer == null || closedLidSprite == null || openLidSprite == null)
            return;

        lidRenderer.sprite = open ? openLidSprite : closedLidSprite;
        lidRenderer.enabled = true;
    }

    // Same modifier poll as ItemDragSystem.CtrlHeld: Ctrl has no input action of its own in this project.
    static bool CtrlHeld => Keyboard.current != null &&
        (Keyboard.current.leftCtrlKey.isPressed || Keyboard.current.rightCtrlKey.isPressed);
}
