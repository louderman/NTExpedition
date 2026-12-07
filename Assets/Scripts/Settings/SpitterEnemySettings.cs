using UnityEngine;

[CreateAssetMenu(menuName = "Wreckbound/Settings/Spitter Enemy Settings")]
public sealed class SpitterEnemySettings : EnemySettings
{
    [Min(0)] public float projectileSpeed = 8f;
    [Min(0)] public float reloadTime = 1.2f;
}
