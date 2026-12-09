using UnityEngine;

[CreateAssetMenu(menuName = "Wreckbound/Settings/Expedition Settings")]
public sealed class ExpeditionSettings : ScriptableObject
{
    [Min(0)] public int requiredFood = 3;
    [Min(0)] public int requiredWater = 3;
    [Min(0)] public int requirementIncreasePerLevel = 1;
}
