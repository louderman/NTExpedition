using System;
using UnityEngine;

// Kanban t_6743f076 (NTExpedition: authored exploration loot points).
//
// The authored per-map loot layout: the authoritative list of spawn locations for one exploration scene.
//
// Design note - why a data asset instead of points baked into the .unity file. The exploration maps are already
// authored hand-made tilemaps with the HomeShip staged into them, and both are load-bearing for earlier cards.
// Keeping the loot points in their own asset means populating or re-tuning a map never rewrites scene YAML and
// can never disturb that geometry, the airlocks or the docking. The spawner materialises these points at load
// time as real LootSpawnPoint objects, so at play time there is still one physical, movable marker per point.
//
// A scene with no LootLayout_<scene> asset simply has no authored loot: that is how the hub, menu and loading
// scenes are excluded without a hard-coded scene list.
[CreateAssetMenu(menuName = "NTExpedition/Loot/Loot Layout", fileName = "LootLayout")]
public class LootLayout : ScriptableObject
{
    [Serializable]
    public class Point
    {
        [Tooltip("Authored world position, in the same space as the map tilemaps. The spawner snaps it to the " +
                 "nearest walkable, reachable floor cell, so a point nudged near a wall still lands legally.")]
        public Vector2 position;

        [Tooltip("Free-text note used in the spawner log, e.g. 'west corridor'.")]
        public string note = "";

        [Tooltip("Random rolls attempted here (inclusive range).")]
        public int minRolls = 1;
        public int maxRolls = 2;

        [Tooltip("Chance that this point activates when the scene loads. 1 = always, 0.5 = 50%, 0 = never.")]
        [Range(0f, 1f)] public float spawnChance = 1f;

        [Tooltip("One item of EVERY loot family always spawns here, on top of the random rolls. Only the " +
                 "demonstration point on each map uses this, so all four families are provably obtainable while " +
                 "the other points stay genuine random rolls.")]
        public bool guaranteedCoverage;

        [Tooltip("Optional pool used instead of defaultPool for this point only.")]
        public LootPool poolOverride;
    }

    [Tooltip("Must match the scene name: LootSpawner loads 'Loot/LootLayout_<scene>'.")]
    [SerializeField] private string sceneName;

    [Tooltip("Pool every point uses unless it overrides it.")]
    [SerializeField] private LootPool defaultPool;

    [SerializeField] private Point[] points = new Point[0];

    public string SceneName => sceneName;
    public LootPool DefaultPool => defaultPool;
    public Point[] Points => points ?? Array.Empty<Point>();
}
