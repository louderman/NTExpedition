using UnityEngine;

[CreateAssetMenu(menuName = "Wreckbound/Settings/Ranged Weapon Settings")]
public class RangedWeaponSettings : ScriptableObject
{
    [Min(0)] public float damagePerProjectile = 5f;
    [Min(0)] public float fireCooldown = 0.65f;
    [Min(0)] public float projectileSpeed = 12f;
    [Min(0)] public float knockback = 0f;
    [Min(0)] public float projectileSpread = 12f;
    [Min(0)] public float wieldedSpread = 1f;
}
