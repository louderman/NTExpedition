using UnityEngine;

[CreateAssetMenu(menuName = "Wreckbound/Settings/Melee Weapon Settings")]
public class MeleeWeaponSettings : ScriptableObject
{
    [Min(0)] public float damage = 10f;
    [Min(0)] public float attackCooldown = 1f;
    [Min(0)] public float attackRange = 1f;
    [Min(0)] public float knockback = 0.5f;
    [Min(0)] public float stunDuration = 0.12f;
    [Min(0)] public float chargedDamageMultiplier = 2f;
    [Min(0)] public float chargeTime = 1f;
}
