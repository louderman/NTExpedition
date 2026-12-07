using UnityEngine;

[CreateAssetMenu(menuName = "Wreckbound/Settings/Shotgun Settings")]
public sealed class ShotgunSettings : RangedWeaponSettings
{
    [Min(0)] public int projectileCount = 7;
}
