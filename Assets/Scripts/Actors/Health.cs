using System;
using UnityEngine;

public class Health : MonoBehaviour
{
    [SerializeField] private int maxHP;
    private float currentHP;
    public int MaxHP {get {return maxHP;}}
    public float CurrentHP {get {return currentHP;}}
    public event Action<float, int> HealthChanged;
    public event Action Damaged;
    public event Action Died;
    [SerializeField] private bool debugDamageEnabled = false;
    private HealthFlash flash;

    
    void Awake()
    {
        if (TryGetComponent<PlayerMovement>(out _) && GameplaySettings.Player != null)
            maxHP = GameplaySettings.Player.health;
        else if (TryGetComponent<MobMovement>(out var enemy) && enemy.Settings != null)
            maxHP = enemy.Settings.health;
        maxHP = Mathf.Max(1, maxHP);
        currentHP = maxHP;
        if (TryGetComponent<MobMovement>(out _) && GetComponent<EnemyHealthDisplay>() == null)
            gameObject.AddComponent<EnemyHealthDisplay>();
        HealthChanged?.Invoke(currentHP, maxHP);
    }

    void Update()
    {
        if (!debugDamageEnabled) return;

        var keyboard = UnityEngine.InputSystem.Keyboard.current;
        if (keyboard == null) return;
        
        // One press of F8 deals 10 damage; holding it does not repeat damage.
        if (keyboard.f8Key.wasPressedThisFrame)
            TakeDamage(10f);
    }

    public void Heal(float amount)
    {
        if (currentHP <= 0f || amount <= 0f) return;
        float previousHP = currentHP;
        currentHP = Mathf.Min(maxHP, currentHP + amount);
        if (currentHP > previousHP && TryGetComponent<MobMovement>(out _))
            ShowFlash(new Color(0.2f, 1f, 0.25f));
        HealthChanged?.Invoke(currentHP, maxHP);
    }

    // Explicit state-driven death (the actor FSM's Downed state), so the HUD and the FSM agree.
    public void Kill()
    {
        currentHP = 0f;
        HealthChanged?.Invoke(currentHP, maxHP);
        Died?.Invoke();
        Debug.Log("YOU DIED");
    }

    // Full restore used by a complete game/level restart.
    public void ResetToFull()
    {
        currentHP = maxHP;
        if (flash != null) flash.enabled = false;
        HealthChanged?.Invoke(currentHP, maxHP);
    }

    public void TakeDamage(float amount)
    {
        if ((GameplaySettings.Debug?.playerInvincibility == true || DemoOptions.Invincible) && TryGetComponent<PlayerMovement>(out _))
            return;
        if(CurrentHP <= 0)
        {
            return;
        }
        if(amount <= 0)
        {
            return;
        }
        currentHP -= amount;
        currentHP = Mathf.Clamp(CurrentHP, 0f, MaxHP);
        ShowFlash(new Color(1f, 0.08f, 0.06f));
        Debug.Log($"HP: {currentHP}");
        HealthChanged?.Invoke(currentHP, maxHP);
        Damaged?.Invoke();
        if(CurrentHP == 0)
        {
            Died?.Invoke();
            Debug.Log("YOU DIED");
        }
    }

    private void ShowFlash(Color color)
    {
        if (!isActiveAndEnabled) return;
        if (flash == null) flash = gameObject.AddComponent<HealthFlash>();
        flash.Play(color);
    }
}
