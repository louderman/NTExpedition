using System;
using UnityEngine;
using UnityEngine.InputSystem;

[DefaultExecutionOrder(10)]
public class PlayerMovement : MonoBehaviour
{
    public float moveSpeed;
    private float distanceThisFrame;
    private Vector3 step;
    private Vector2 step2D;
    private int x;
    private int y;
    [SerializeField] private SpriteRenderer suitRenderer;                                                                                                                                          
    [SerializeField] private SpriteRenderer helmetRenderer; 
    [SerializeField] private Sprite[] suitSprites;
    [SerializeField] private Sprite[] helmetSprites;
    [SerializeField] private Rigidbody2D protagBody;
    // Lab 5: appearance and buff multipliers now come from the two state machines.
    [SerializeField] private ExpeditionerStateController stateController;
    [SerializeField] private BuffStateController buffState;
    [SerializeField] private BoolVariable playerFacingRight;
    private enum Facing { South, North, East, West };
    private int facingIndex;
    public Vector2 currentlyFacing = new(0f, 0f);
    public Boolean combatMode = false; 
    public Vector2 moveVelocity;
    private WeaponController weaponController;
    private ItemDragSystem dragSystem;
    private float modeSwitchEndsAt;

    public float ModeSwitchRemaining => Mathf.Max(0f, modeSwitchEndsAt - Time.time);
    public bool IsSwitchingMode => ModeSwitchRemaining > 0f;
    void Start()
    {
        weaponController = GetComponent<WeaponController>();
        dragSystem = GetComponent<ItemDragSystem>();
        if (stateController == null) stateController = GetComponent<ExpeditionerStateController>();
        if (buffState == null) buffState = GetComponent<BuffStateController>();
    }

    // Run after the follow camera has settled for this frame.
    void LateUpdate()
    {
        var camera = Camera.main;
        var mouse = Mouse.current;
        if (camera != null && mouse != null)
        {
            Vector3 screenPoint = mouse.position.ReadValue();
            screenPoint.z = Vector3.Dot(transform.position - camera.transform.position, camera.transform.forward);
            Vector2 toMouse = camera.ScreenToWorldPoint(screenPoint) - transform.position;
            if (toMouse.sqrMagnitude > 0.0001f)
                currentlyFacing = toMouse;
        }

        Vector2 aim = AimDirection;
        Facing facing = Mathf.Abs(aim.x) > Mathf.Abs(aim.y)
            ? (aim.x > 0f ? Facing.East : Facing.West)
            : (aim.y > 0f ? Facing.North : Facing.South);
        ApplyFacing((int)facing);
        UpdateFacingVariable(facing == Facing.East);
    }

    public Transform HelmetTransform => helmetRenderer.transform;

    public Vector2 AimDirection =>
        currentlyFacing.sqrMagnitude > 0.0001f ? currentlyFacing.normalized : FacingDirection;

    // Lab 5: which sprite set is drawn is decided by the actor state machine's tier plus this
    // script's facing, so a tier change is visible without duplicating movement code.
    void ApplyFacing(int index)
    {
        index = Mathf.Clamp(index, 0, suitSprites.Length - 1);
        facingIndex = index;
        suitRenderer.sprite = suitSprites[index];
        helmetRenderer.sprite = helmetSprites[Mathf.Clamp(index, 0, helmetSprites.Length - 1)];
        if (stateController != null)
        {
            suitRenderer.color = stateController.SuitTint;
            helmetRenderer.color = stateController.HelmetTint;
        }
    }

    public Vector2 FacingDirection => facingIndex switch
    {
        (int)Facing.North => Vector2.up,
        (int)Facing.East => Vector2.right,
        (int)Facing.West => Vector2.left,
        _ => Vector2.down
    };

    // Publishes the current facing to a ScriptableObject so a state machine action asset (which
    // cannot reference a scene component) can aim the ranged attack.
    void UpdateFacingVariable(bool facingRight)
    {
        if (playerFacingRight != null) playerFacingRight.SetValue(facingRight);
    }

    public event Action<bool> CombatModeChanged;

    public void ToggleCombat()
    {
        if (IsSwitchingMode || Time.timeScale == 0f) return;
        combatMode = !combatMode;
        modeSwitchEndsAt = Time.time + (GameplaySettings.Player?.modeSwitchCooldown ?? 1.5f);
        CombatModeChanged?.Invoke(combatMode);
    }

    private float PowerupSpeed => GetComponent<BuffStateController>()?.SpeedMultiplier ?? 1f;

    public void SetMoveInput(Vector2 input)
    {
        moveVelocity = input;

        // Apply starts and stops immediately instead of waiting for the next physics tick.
        // FixedUpdate continues to reapply the velocity so collision response stays consistent.
        MoveBody();
    }

    void MoveBody()
    {
        var settings = GameplaySettings.Player;
        float speed = (settings?.movementSpeed ?? moveSpeed) * PowerupSpeed;
        if (weaponController != null && weaponController.IsCharging) speed *= 0.35f;
        if (dragSystem != null && dragSystem.IsDragging)
            speed *= GameplaySettings.Interaction?.draggingPlayerSpeedMultiplier ?? 1f;

        protagBody.linearVelocity = moveVelocity.normalized * speed;

        // TODO: use this for nograv environments
        // medium priority, also this implementation makes the player slow as hell
        // distanceThisFrame = moveSpeed * Time.deltaTime;
        // protagBody.AddForce(step2D.normalized * distanceThisFrame);
    }
    void FixedUpdate()
    {
        MoveBody();
    }
}
