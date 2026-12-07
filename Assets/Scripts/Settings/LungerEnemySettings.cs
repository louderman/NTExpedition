using UnityEngine;

[CreateAssetMenu(menuName = "Wreckbound/Settings/Lunger Enemy Settings")]
public sealed class LungerEnemySettings : EnemySettings
{
    [Min(0)] public float chargeSpeed = 6f;
    [Min(0)] public float chargeDistance = 1.56f;
    [Min(0)] public float chargeWindupTime = 0.55f;
}
