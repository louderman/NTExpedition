using UnityEngine;

[CreateAssetMenu(menuName = "Wreckbound/Settings/Player Settings")]
public sealed class PlayerSettings : ScriptableObject
{
    [Min(0)] public int health = 100;
    [Min(0)] public float movementSpeed = 4.25f;
    [Min(0)] public float modeSwitchCooldown = 1.5f;
}
