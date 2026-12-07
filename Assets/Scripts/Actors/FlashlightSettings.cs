using UnityEngine;

[CreateAssetMenu(menuName = "Wreckbound/Flashlight Settings")]
public sealed class FlashlightSettings : ScriptableObject
{
    [Min(0f)] public float circularLightStrength = 0.2f;
    [Min(0.01f)] public float circularLightDistance = 1.5f;
    [Min(0f)] public float flashlightStrength = 1.25f;
    [Min(0.01f)] public float flashlightDistance = 7f;
    [Range(1f, 180f)] public float flashlightAngleSize = 42f;
}
