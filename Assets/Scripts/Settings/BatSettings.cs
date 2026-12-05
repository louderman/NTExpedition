using UnityEngine;

[CreateAssetMenu(menuName = "Wreckbound/Settings/Bat Settings")]
public sealed class BatSettings : MeleeWeaponSettings
{
    [Min(0)] public float twoHandedDamageMultiplier = 1.5f;
    [Min(0)] public float shoveRange = 0.75f;
    [Min(0)] public float shoveKnockback = 4.5f;
    [Min(0)] public float shoveCooldown = 1.6f;
    [Min(0)] public float shoveStunDuration = 0f;
}
