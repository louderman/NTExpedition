using UnityEngine;

[CreateAssetMenu(menuName = "Wreckbound/Settings/Expedition Settings")]
public sealed class ExpeditionSettings : ScriptableObject
{
    [Min(0)] public int requiredFood = 3;
    [Min(0)] public int requiredWater = 3;

    [Tooltip("Amount added after each completed room before the next launch. Once exhausted, the continuing increase is used.")]
    public int[] requirementIncreases = { 1, 1, 2, 1, 2, 3 };

    [Min(0)] public int continuingRequirementIncrease = 2;
    [Min(1)] public int maximumRequiredSupplies = 15;
    [Min(0)] public int guaranteedSupplySurplus = 5;

    public int RequiredSupplies(int baseRequirement, int roomsVisited)
    {
        int maximum = Mathf.Max(1, maximumRequiredSupplies);
        int required = Mathf.Min(Mathf.Max(0, baseRequirement), maximum);
        int increasesToApply = Mathf.Max(0, roomsVisited - 1);

        for (int i = 0; i < increasesToApply && required < maximum; i++)
        {
            int increase = requirementIncreases != null && i < requirementIncreases.Length
                ? requirementIncreases[i]
                : continuingRequirementIncrease;
            required = Mathf.Min(maximum, required + Mathf.Max(0, increase));
        }

        return required;
    }
}
