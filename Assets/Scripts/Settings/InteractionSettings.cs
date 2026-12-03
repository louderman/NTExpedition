using UnityEngine;

[CreateAssetMenu(menuName = "Wreckbound/Settings/Interaction Settings")]
public sealed class InteractionSettings : ScriptableObject
{
    [Min(0)] public float grabDistance = 2f;
    [Min(0)] public float crateDraggingSpeed = 5f;
    [Min(0)] public float crateRotationSpeed = 120f;
    [Range(0f, 1f)] public float draggingPlayerSpeedMultiplier = 0.65f;
}
