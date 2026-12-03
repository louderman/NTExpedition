using UnityEngine;

[CreateAssetMenu(menuName = "Wreckbound/Settings/Healer Enemy Settings")]
public sealed class HealerEnemySettings : EnemySettings
{
    [Min(0)] public int healingAmount = 20;
    [Min(0)] public float healingRange = 4f;
    [Min(0)] public float healingCooldown = 3f;
}
