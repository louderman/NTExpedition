using UnityEngine;

[CreateAssetMenu(menuName = "Wreckbound/Settings/Interaction Settings")]
public sealed class InteractionSettings : ScriptableObject
{
    [Min(0)] public float grabDistance = 2f;
    [Min(0)] public float crateGrabDistance = 1.25f;
    [Min(0)] public float crateDraggingSpeed = 1.5f;
    [Min(0)] public float crateRotationSpeed = 45f;
    [Range(0f, 1f)] public float draggingPlayerSpeedMultiplier = 0.45f;
}
