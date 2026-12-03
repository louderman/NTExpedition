using UnityEngine;

[CreateAssetMenu(menuName = "Wreckbound/Settings/Expedition Settings")]
public sealed class ExpeditionSettings : ScriptableObject
{
    [Min(0)] public int requiredFood = 1;
    [Min(0)] public int requiredWater = 1;
    [Min(0)] public int requirementIncreasePerLevel = 1;
}
