using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Interactions;

public class ActionManager : MonoBehaviour
{
    [SerializeField] HandSystem handSystem;
    [SerializeField] WeaponController weaponController;
    [SerializeField] ItemDragSystem dragSystem;
    public Vector2 crosshairPosition;
    private PlayerMovement playerMovement;
    private ExpeditionerStateController actorState;
    private InputAction releaseItemAction;
    private InputAction reloadAction;
    private InputAction unloadAction;
    private InputAction dragGrabAction;
    private InputAction dragPullAction;
    private bool ActionsBlocked => Time.timeScale == 0f ||
        (playerMovement != null && playerMovement.IsSwitchingMode);
    void OnEnable()
    {
        var playerInput = GetComponent<PlayerInput>();
        releaseItemAction = FindAction(playerInput, "Player/ReleaseItem");
        if (releaseItemAction != null) releaseItemAction.performed += OnReleaseItem;
        // R / G operate the chamber-fed shotgun through the SAME hand system the other item actions use
        // (there is no parallel weapon framework): R inserts the held/off-hand shell, G unloads the gun.
        reloadAction = FindAction(playerInput, "Player/PlayerReload");
        if (reloadAction != null) reloadAction.performed += OnReload;
        unloadAction = FindAction(playerInput, "Player/PlayerUnload");
        if (unloadAction != null) unloadAction.performed += OnUnload;
        // Ctrl + left click grabs a world item, right click pulls it: both are ordinary bound buttons, so
        // they are subscribed here exactly like ReleaseItem instead of being listed in a scene's events.
        dragGrabAction = FindAction(playerInput, "Player/DragGrab");
        if (dragGrabAction != null) dragGrabAction.performed += OnDragGrab;
        dragPullAction = FindAction(playerInput, "Player/DragPull");
        if (dragPullAction != null)
        {
            dragPullAction.performed += OnDragPull;
            dragPullAction.canceled += OnDragPull;
        }
    }
    void OnDisable()
    {
        if (releaseItemAction != null) releaseItemAction.performed -= OnReleaseItem;
        releaseItemAction = null;
        if (reloadAction != null) reloadAction.performed -= OnReload;
        reloadAction = null;
        if (unloadAction != null) unloadAction.performed -= OnUnload;
        unloadAction = null;
        if (dragGrabAction != null) dragGrabAction.performed -= OnDragGrab;
        dragGrabAction = null;
        if (dragPullAction != null)
        {
            dragPullAction.performed -= OnDragPull;
            dragPullAction.canceled -= OnDragPull;
        }
        dragPullAction = null;
    }
    static InputAction FindAction(PlayerInput playerInput, string path)
    {
        return playerInput != null && playerInput.actions != null ? playerInput.actions.FindAction(path) : null;
    }
    public void OnReleaseItem(InputAction.CallbackContext context)
    {
        if (!context.performed || ActionsBlocked || handSystem == null) return;
        var keyboard = context.control.device as Keyboard;
        bool throwing = keyboard != null && (keyboard.leftCtrlKey.isPressed || keyboard.rightCtrlKey.isPressed);
        handSystem.ReleaseActiveItem(throwing, crosshairPosition);
    }

    // R: load a shell into the chamber-fed shotgun (the existing hand/weapon systems, no new framework).
    public void OnReload(InputAction.CallbackContext context)
    {
        if (!context.performed || ActionsBlocked || handSystem == null) return;
        if (InventorySandbox.HasActiveDrag) return;
        handSystem.TryOperateShotgun();
    }

    // G: eject the loaded shells back onto the floor.
    public void OnUnload(InputAction.CallbackContext context)
    {
        if (!context.performed || ActionsBlocked || handSystem == null) return;
        handSystem.TryUnloadShotgun();
    }

    // Ctrl + left click, SS14 style: grab the item under the cursor and pull it around the room without
    // using a hand. A loose item is let go by the next (Ctrl+)click or by releasing Ctrl; the storage crate
    // is a toggle - it stays held after Ctrl/the button are released, and a second Ctrl + left-click on the
    // crate itself lets it go. The action fires once per press, so a held button never re-toggles.
    public void OnDragGrab(InputAction.CallbackContext context)
    {
        if (!context.performed || ActionsBlocked || dragSystem == null || ExpeditionMenu.PointerOverInterface()) return;
        if (dragSystem.IsDragging) { dragSystem.HandleGrabPressWhileDragging(crosshairPosition); return; }
        dragSystem.TryGrab(crosshairPosition);
    }

    // Right-click on a nearby crate starts a hold-to-drag. On an existing drag it steers toward the cursor;
    // releasing the button drops a crate grabbed this way, but only stops steering for legacy/item drags.
    public void OnDragPull(InputAction.CallbackContext context)
    {
        if (dragSystem == null) return;
        if (context.performed && !ActionsBlocked)
        {
            if (!dragSystem.IsDragging) dragSystem.TryGrabCrate(crosshairPosition);
            if (dragSystem.IsDragging) dragSystem.SetPull(true);
        }
        else if (context.canceled) dragSystem.SetPull(false);
    }

    void Awake()
    {
        playerMovement = GetComponent<PlayerMovement>();
        actorState = GetComponent<ExpeditionerStateController>();
        // The drag system lives with the rest of the player's item plumbing. It is created on demand so every
        // scene that already carries the input layer gains the mechanic without a per-scene component edit.
        if (dragSystem == null) dragSystem = GetComponent<ItemDragSystem>();
        if (dragSystem == null) dragSystem = gameObject.AddComponent<ItemDragSystem>();
    }

    // Lab 5: the state machine's EventAction trigger. Input is still sanitised here; the actor FSM
    // decides whether the current state has an Attack action to cast (only Armed does).
    // Z: SS14's two-hand/wield key first, Lab 5's EventAction trigger otherwise. Wielding the active
    // item wins so a two-handed ranged weapon toggles its wielded state; everything else falls through
    // to the actor FSM, which only casts from states that declare an Attack action.
    public void OnPowerupAttack(InputAction.CallbackContext context)
    {
        if (!context.performed || ActionsBlocked) return;
        if (weaponController != null && weaponController.TryToggleTwoHandWield()) return;
        if (actorState != null) actorState.Fire();
    }

    // Update is called once per frame
    void Update()
    {
        
    }

    public void OnMove(InputAction.CallbackContext context)
    {
        if(context.performed)
        {
            playerMovement.moveVelocity = context.ReadValue<Vector2>();
        }
        if(context.canceled)
        {
            playerMovement.moveVelocity = Vector2.zero;
        }
    }
    public void OnPoint(InputAction.CallbackContext context)
    {
        crosshairPosition = context.ReadValue<Vector2>();
    }

    public void OnToggleCombat(InputAction.CallbackContext context)
    {
        if (context.performed) ToggleCombatMode();
    }

    /// <summary>One state-changing path shared by key 1 and the HUD control.</summary>
    public void ToggleCombatMode()
    {
        if (ActionsBlocked || playerMovement == null || ExpeditionMenu.IsModalOpen) return;
        if (playerMovement.combatMode)
        {
            weaponController.Attack(WeaponController.AttackType.PrimaryAttack, WeaponController.AttackPower.CancelCharge); // misleading af method name, this just cancels any charging that was done while in combat.
        }
        // Combat mode is a hands-busy state: an item being dragged is let go rather than following the
        // player through a fight (HandSystem refuses pickups in combat mode for the same reason).
        if (dragSystem != null) dragSystem.Drop();
        playerMovement.ToggleCombat();
    }
    public void OnPrimaryAttack(InputAction.CallbackContext context)
    {
        if (ActionsBlocked || ExpeditionMenu.PointerOverInterface() ||
            (handSystem != null && handSystem.CanLoadActiveShellIntoHoveredWorldShotgun))
        {
            weaponController.Attack(WeaponController.AttackType.PrimaryAttack, WeaponController.AttackPower.CancelCharge);
            return;
        }
        if(context.interaction is TapInteraction && context.started)
        {
            // Start the wind-up on PRESS, not when SlowTap later claims the action. A Tap interaction fires
            // `started` immediately on button-down; SlowTap only reports its own `started` once Tap's 0.2 s
            // window expires and it can no longer be a tap. Charging from SlowTap's `started` therefore began
            // ~0.2 s into the press, which made a documented 0.25 s threshold behave like 0.45 s in play.
            // Starting here means the charge clock matches the button, so minimumChargeTime means what it says.
            weaponController.Attack(WeaponController.AttackType.PrimaryAttack, WeaponController.AttackPower.BeginCharge);
        }
        if(context.interaction is TapInteraction && context.performed)
        {
            weaponController.Attack(WeaponController.AttackType.PrimaryAttack, WeaponController.AttackPower.Quick);
        }
        // A TapInteraction `canceled` means the press outlasted the tap window, so SlowTap owns it from here
        // and will deliver either the charged release or its own canceled→Quick fallback below. Nothing to do
        // on the Tap cancellation itself; cancelling the charge here would kill the wind-up.
        if(context.interaction is SlowTapInteraction && context.performed)
        {
            weaponController.Attack(WeaponController.AttackType.PrimaryAttack, WeaponController.AttackPower.Charged);
        }
        if(context.interaction is SlowTapInteraction && context.canceled)
        {
            // Released after Tap's window but before SlowTap's required duration: still a real press-and-
            // release, so it resolves as an ordinary strike rather than vanishing.
            weaponController.Attack(WeaponController.AttackType.PrimaryAttack, WeaponController.AttackPower.Quick);
        }
    }
    public void OnSecondaryAttack(InputAction.CallbackContext context)
    {
        if (ActionsBlocked || ExpeditionMenu.PointerOverInterface()) return;
        if(context.performed)
        {
            // While dragging, the right button reels the item in instead of firing a secondary attack.
            if (dragSystem != null && dragSystem.IsDragging) return;
            weaponController.Attack(WeaponController.AttackType.SecondaryAttack, WeaponController.AttackPower.Quick);
        }
    }
    public void OnSwapHands(InputAction.CallbackContext context)
    {
        if (ActionsBlocked) return;
        // if there is a player stun state this shouldnt happen
        // pretty far out in terms of features to implement, though.
        if(context.performed)
        {
            weaponController.SwapHands();
            Debug.Log($"Swapped active hand. {handSystem.CurrentHandSlot}");
        }
    }
}
