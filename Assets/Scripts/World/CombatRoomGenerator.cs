using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

public class CombatRoomGenerator : MonoBehaviour
{
    [SerializeField] private RoomGenerationConfig config;
    [SerializeField] private GameObject player;
    [SerializeField] private Transform spawnPointRoot;
    [SerializeField] private Transform spawnedEnemyParent;
    [Tooltip("One prefab is chosen independently for every enemy spawn.")]
    [SerializeField] private List<GameObject> enemyPrefabs = new();
    [Tooltip("Relative selection weight for the prefab at the same index. Missing entries default to weight 1.")]
    [SerializeField] private List<float> enemyWeights = new();
    private Tilemap navigationFloor;

    public void Configure(RoomGenerationConfig roomConfig, GameObject targetPlayer,
        Transform pointRoot, Transform enemyParent, IEnumerable<GameObject> prefabs,
        IEnumerable<float> weights = null)
    {
        config = roomConfig;
        player = targetPlayer;
        spawnPointRoot = pointRoot;
        spawnedEnemyParent = enemyParent;
        enemyPrefabs = new List<GameObject>(prefabs);
        enemyWeights = weights != null ? new List<float>(weights) : new List<float>();
    }

    void Start()
    {
        if (config == null)
            config = Resources.Load<RoomGenerationConfig>("RoomGenerationConfig");

        if (player == null || spawnPointRoot == null || enemyPrefabs.Count == 0)
        {
            Debug.LogError("Combat room generator is missing its player, spawn-point root, or enemy prefabs.", this);
            return;
        }

        navigationFloor = GridPathfinder.FindSceneFloor(gameObject.scene);
        if (navigationFloor == null)
            Debug.LogError("Combat room generator could not find this scene's Floor tilemap; enemies cannot pathfind.", this);

        string sceneName = SceneManager.GetActiveScene().name;
        int enemyCount;
        if (!RoomRunState.TryConsumeEnemyCount(sceneName, out enemyCount))
        {
            // Makes opening an arena directly in the Editor useful for testing.
            enemyCount = config != null
                ? config.GetEnemyCountForScene(sceneName, RoomRunState.RoomsVisited)
                : 0;
        }

        SpawnEnemies(enemyCount);
    }

    public void SpawnEnemies(int requestedCount)
    {
        // Inactive marker objects are intentionally excluded, which makes individual locations easy to toggle in the Editor.
        EnemySpawnPoint[] points = spawnPointRoot.GetComponentsInChildren<EnemySpawnPoint>();
        if (points.Length == 0)
        {
            Debug.LogError("This combat room has no EnemySpawnPoint children.", this);
            return;
        }

        var availablePoints = new List<EnemySpawnPoint>(points);
        Shuffle(availablePoints);
        int spawnCount = Mathf.Min(Mathf.Max(0, requestedCount), availablePoints.Count);
        if (spawnCount < requestedCount)
        {
            Debug.LogWarning($"Requested {requestedCount} enemies, but {name} only has {availablePoints.Count} spawn points. Spawning {spawnCount}.", this);
        }

        for (int i = 0; i < spawnCount; i++)
        {
            GameObject prefab = ChooseEnemyPrefab();
            if (prefab == null) continue;

            Transform point = availablePoints[i].transform;
            GameObject enemy = Instantiate(prefab, point.position, point.rotation, spawnedEnemyParent);
            MobMovement movement = enemy.GetComponent<MobMovement>();
            if (movement != null)
            {
                movement.SetNavigationFloor(navigationFloor);
                movement.SetTarget(player);
            }
            else Debug.LogWarning($"Spawned enemy {enemy.name} has no MobMovement component.", enemy);
        }
    }

    GameObject ChooseEnemyPrefab()
    {
        float total = 0f;
        for (int i = 0; i < enemyPrefabs.Count; i++)
            if (enemyPrefabs[i] != null) total += WeightAt(i);

        if (total <= 0f)
        {
            Debug.LogError("Combat room generator has no enemy prefab with a positive weight.", this);
            return null;
        }

        float pick = Random.value * total;
        GameObject fallback = null;
        for (int i = 0; i < enemyPrefabs.Count; i++)
        {
            GameObject prefab = enemyPrefabs[i];
            float weight = WeightAt(i);
            if (prefab == null || weight <= 0f) continue;
            fallback = prefab;
            pick -= weight;
            if (pick <= 0f) return prefab;
        }
        return fallback;
    }

    float WeightAt(int index)
    {
        float fallback = index < enemyWeights.Count ? Mathf.Max(0f, enemyWeights[index]) : 1f;
        var settings = enemyPrefabs[index]?.GetComponent<MobMovement>()?.Settings;
        return GameplaySettings.EnemySpawns?.WeightFor(settings, fallback) ?? fallback;
    }

    static void Shuffle<T>(IList<T> items)
    {
        for (int i = items.Count - 1; i > 0; i--)
        {
            int swapIndex = Random.Range(0, i + 1);
            (items[i], items[swapIndex]) = (items[swapIndex], items[i]);
        }
    }
}
