using System;
using UnityEngine;

// Kanban t_6743f076 (NTExpedition: authored exploration loot points).
//
// The authored spawn point: a movable marker that says "roll loot here, from this pool". It holds no runtime
// state and spawns nothing by itself - LootSpawner does the rolling, exactly once per scene load - so toggling
// this component on and off in play mode can never duplicate items. It can be dropped straight into a scene
// (the point's own transform is the authored location), or built at load time from a LootLayout asset.
[DisallowMultipleComponent]
public class LootSpawnPoint : MonoBehaviour
{
    const float GizmoRadius = 0.42f;

    [Tooltip("Free-text note used in the spawner log, e.g. which room this point sits in.")]
    [SerializeField] private string label = "";

    [Tooltip("The weighted table rolled here. Set per point so two points can offer different loot; a point with " +
             "no pool is reported as an authoring error.")]
    [SerializeField] private LootPool pool;

    [Tooltip("Random rolls attempted here (inclusive range). 0 with no guaranteed families is a legal no-op point.")]
    [SerializeField] private int minRolls = 1;
    [SerializeField] private int maxRolls = 2;

    [Tooltip("Chance that this point activates when the scene loads. 1 = always, 0.5 = 50%, 0 = never.")]
    [Range(0f, 1f)] [SerializeField] private float spawnChance = 1f;

    [Tooltip("Coverage guarantees: one item of each listed family always spawns here ON TOP of the random rolls. " +
             "Only the demonstration point uses this, so all four families are provably obtainable while the rest " +
             "of the map stays a genuine random roll.")]
    [SerializeField] private LootCategory[] guaranteedCategories = new LootCategory[0];

    public string Label => string.IsNullOrEmpty(label) ? name : label;
    public LootPool Pool => pool;
    public int MinRolls => minRolls;
    public int MaxRolls => maxRolls;
    public float SpawnChance => Mathf.Clamp01(spawnChance);
    public LootCategory[] GuaranteedCategories => guaranteedCategories ?? Array.Empty<LootCategory>();

    public void Configure(string label, LootPool pool, int minRolls, int maxRolls, float spawnChance,
                          LootCategory[] guaranteed)
    {
        this.label = label;
        this.pool = pool;
        this.minRolls = Mathf.Max(0, minRolls);
        this.maxRolls = Mathf.Max(this.minRolls, maxRolls);
        this.spawnChance = Mathf.Clamp01(spawnChance);
        this.guaranteedCategories = guaranteed ?? Array.Empty<LootCategory>();
    }

    void Reset()
    {
        pool = Resources.Load<LootPool>("Loot/ExplorationLoot");
        minRolls = 1;
        maxRolls = 1;
        spawnChance = 0.5f;
        guaranteedCategories = Array.Empty<LootCategory>();
    }

    void OnValidate()
    {
        minRolls = Mathf.Max(0, minRolls);
        maxRolls = Mathf.Max(minRolls, maxRolls);
        spawnChance = Mathf.Clamp01(spawnChance);
        if (guaranteedCategories == null) guaranteedCategories = Array.Empty<LootCategory>();
    }

    void OnDrawGizmos()
    {
        // These markers exist only for authoring. Loot still snaps to the nearest legal floor cell at runtime.
        var colour = pool == null
            ? new Color(1f, 0.2f, 0.2f, 0.95f)
            : new Color(0.15f, 0.9f, 1f, 0.95f);
        Gizmos.color = colour;
        Gizmos.DrawWireSphere(transform.position, GizmoRadius);
        Gizmos.DrawLine(transform.position + Vector3.left * GizmoRadius,
                        transform.position + Vector3.right * GizmoRadius);
        Gizmos.DrawLine(transform.position + Vector3.down * GizmoRadius,
                        transform.position + Vector3.up * GizmoRadius);
    }
}
