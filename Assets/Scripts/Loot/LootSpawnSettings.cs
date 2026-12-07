using UnityEngine;

[CreateAssetMenu(menuName = "Wreckbound/Settings/Loot Spawns")]
public sealed class LootSpawnSettings : LootPool
{
    [SerializeField, Range(0f, 1f)] private float optionalSpawnProbability = 1f;
    public override float OptionalSpawnProbability => Mathf.Clamp01(optionalSpawnProbability);
}
