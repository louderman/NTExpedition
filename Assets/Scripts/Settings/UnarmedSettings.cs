using UnityEngine;

[CreateAssetMenu(menuName = "Wreckbound/Settings/Unarmed Settings")]
public sealed class UnarmedSettings : MeleeWeaponSettings
{
    [Min(0)] public float shoveCooldown = 1.6f;
    [Min(0)] public float shoveRange = 1f;
    [Min(0)] public float shoveKnockback = 4f;
    [Min(0)] public float shoveStunDuration = 1.4f;
}
