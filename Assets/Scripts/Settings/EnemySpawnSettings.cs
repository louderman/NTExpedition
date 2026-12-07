using UnityEngine;

[CreateAssetMenu(menuName = "Wreckbound/Settings/Enemy Spawn Settings")]
public sealed class EnemySpawnSettings : ScriptableObject
{
    [Min(0)] public int initialEnemyCount = 2;
    [Min(0)] public int enemyCountIncreasePerLevel = 1;
    [Min(0)] public int maximumEnemyCount = 8;

    [System.Serializable]
    public struct EnemyWeight
    {
        public EnemySettings enemy;
        [Min(0f)] public float weight;
    }

    [SerializeField] private EnemyWeight[] weights;

    public float WeightFor(EnemySettings enemy, float fallback)
    {
        if (enemy != null && weights != null)
            foreach (var entry in weights)
                if (entry.enemy == enemy) return Mathf.Max(0f, entry.weight);
        return fallback;
    }
}
