using UnityEngine;

[CreateAssetMenu(menuName = "Wreckbound/Settings/Bat Settings")]
public sealed class BatSettings : MeleeWeaponSettings
{
    [Min(0)] public float twoHandedDamageMultiplier = 1.2777778f;
}
