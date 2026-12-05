using UnityEngine;

[CreateAssetMenu(menuName = "Wreckbound/Settings/Debug Settings")]
public sealed class DebugSettings : ScriptableObject
{
    public bool showEnemyHealth;
    public bool showEnemyHealthBar;
    public bool playerInvincibility;
    public bool unlimitedAmmunition;
    public bool disableExpeditionTimer;
    public bool fullBright;

    public bool ShowAnyEnemyHealth => showEnemyHealth || showEnemyHealthBar;
}
