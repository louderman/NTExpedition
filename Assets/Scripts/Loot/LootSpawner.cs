using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

// Kanban t_6743f076 (NTExpedition: authored exploration loot points).
//
// Rolls the authored loot points of an exploration map, exactly once per scene load.
//
// Lifecycle - deliberately hung off the existing scene load, with no new save system:
//   * the spawner ONLY subscribes to SceneManager.sceneLoaded. There is no second "also do it now" call in an
//     AfterSceneLoad initialiser, so one load is one roll: enabling or re-entering can never duplicate items.
//   * spawned items are rooted under "[Loot] <scene>" inside the loaded scene. LoadSceneMode.Single therefore
//     destroys any loot left on the map with the map: leftover loot never travels between maps, and because the
//     root is not a child of the ship, the HomeShip cargo capture (which only adopts items inside the parked
//     deck volume) ignores it.
//   * re-entering the same map is a new load, so the points roll again - that is a fresh spawn, not a duplicate:
//     the previous items died with the previous scene.
//
// Validity: every point is snapped to the nearest floor cell that is (a) not also a wall tile, (b) outside the
// parked HomeShip's footprint when the ship is already staged for this map, and (c) walk-reachable from the
// player's arrival cell. (a)-(c) are logged per point, so "landed in a wall / inside the ship / unreachable" is
// an observable failure rather than an assumption. Every individual item is placed through the same test (see
// SpawnEntry), so a multi-item point cannot scatter a copy into a wall or into a shared pointer target.
//
// Spacing: item colliders are 0.35-radius circles, so two items closer than 0.7 share a pointer target and only
// the one Physics2D.OverlapPoint returns first can ever be hovered - i.e. the others become un-clickable. Items
// rolled for one point are therefore laid out on a nearest-first 0.78 grid around it, nearest legal slot first.
//
// Determinism: pass `--loot-seed=<int>` on the command line and each map's roll is a pure function of
// (seed, scene name). Two runs with the same seed produce the same roster; different seeds differ. Without the
// flag the seed comes from the clock and is logged, so a run is still reproducible after the fact.
public static class LootSpawner
{
    public const string LogTag = "[Loot]";

    const string LayoutFolder = "Loot";       // Resources/Loot/LootLayout_<scene>.asset
    const string PrefabFolder = "WorldItems"; // Resources/WorldItems - the same folder PlayerLoadoutCarry uses
    const int SnapRadius = 8;                 // cells around an authored point that are searched for a legal cell
    const float ShipClearance = 1f;           // margin kept between loot and the parked ship's bounds
    const string SeedFlag = "--loot-seed=";

    public static int Seed { get; private set; }
    public static string LastRollSummary { get; private set; }
    public static string LastScene { get; private set; }
    public static int LastSpawnedItems { get; private set; }
    public static IReadOnlyDictionary<LootCategory, int> LastCategoryCounts => lastCategoryCounts;

    static readonly List<string> lastReport = new List<string>();
    static readonly Dictionary<LootCategory, int> lastCategoryCounts = new Dictionary<LootCategory, int>();
    static Dictionary<string, GameObject> prefabByDefinition;

    static readonly LootCategory[] AllCategories =
        { LootCategory.Food, LootCategory.Water, LootCategory.Junk, LootCategory.Weapon };
    static readonly LootCategory[] NoCategories = new LootCategory[0];

    /// <summary>Per-point detail lines from the most recent roll (empty when the scene had no authored loot).</summary>
    public static IReadOnlyList<string> LastReport => lastReport;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        bool fromCli;
        Seed = SeedFromCommandLine(out fromCli);
        Debug.Log(LogTag + " spawner online; seed " + Seed + (fromCli ? " (from " + SeedFlag + ")" : " (clock-derived)"));
        // With Enter Play Mode Options disabling domain reload, static event subscriptions survive
        // between play sessions. Remove our previous handler first so one scene load stays one loot roll.
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        LastScene = null;
        LastRollSummary = null;
        LastSpawnedItems = 0;
        lastReport.Clear();
        lastCategoryCounts.Clear();
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        var authored = FindAuthoredPoints(scene);
        var layout = Resources.Load<LootLayout>(LayoutFolder + "/LootLayout_" + scene.name);
        if (authored.Count == 0 && layout == null) return; // no authored loot for this scene

        // Scene markers are the editable, authoritative format. Layout assets remain a backwards-compatible
        // fallback for rooms that have not been converted yet; never combine both or every migrated point would
        // roll twice.
        if (authored.Count > 0) layout = null;

        lastReport.Clear();
        lastCategoryCounts.Clear();
        LastScene = scene.name;
        LastSpawnedItems = 0;

        Tilemap wall, floor;
        FindMaps(scene, out wall, out floor);
        if (floor == null)
        {
            LastRollSummary = "'" + scene.name + "' has authored loot but no floor tilemap; nothing spawned";
            Debug.LogError(LogTag + " " + LastRollSummary);
            return;
        }

        var root = new GameObject("[Loot] " + scene.name).transform;
        SceneManager.MoveGameObjectToScene(root.gameObject, scene);

        var points = new List<LootSpawnPoint>(authored);
        if (layout != null) Materialise(layout, root, points);

        var player = UnityEngine.Object.FindFirstObjectByType<PlayerMovement>();
        var arrival = player != null ? player.transform.position : Vector3.zero;
        var reach = Reachable(floor, floor.WorldToCell(arrival));
        Rect ship = ShipBoundsFor(scene, out bool shipStaged);
        int seed = unchecked(Seed ^ StableHash(scene.name));
        var rng = new System.Random(seed);
        int guaranteedFood;
        int guaranteedWater;
        Dictionary<LootSpawnPoint, LootCategory> provisionMarkers = SelectProvisionMarkers(
            points, floor, wall, reach, ship, seed, out guaranteedFood, out guaranteedWater);

        for (int i = 0; i < points.Count; i++)
        {
            var point = points[i];
            if (point == null) continue;
            if (point.Pool == null || point.Pool.IsEmpty)
            {
                lastReport.Add("point " + point.Label + ": AUTHORING ERROR - no pool");
                Debug.LogError(LogTag + " '" + scene.name + "' point " + point.Label + ": no pool assigned");
                continue;
            }
            Vector3Int cell;
            int walk;
            if (!SnapToLegalCell(floor, wall, reach, ship, point.transform.position, out cell, out walk))
            {
                lastReport.Add("point " + point.Label + " at " + Fmt(point.transform.position) +
                               ": AUTHORING ERROR - no legal floor cell within " + SnapRadius + " tiles");
                Debug.LogError(LogTag + " '" + scene.name + "' point " + point.Label + " at " +
                               Fmt(point.transform.position) + ": no legal floor cell within " + SnapRadius + " tiles; skipped");
                continue;
            }

            var origin = floor.GetCellCenterWorld(cell);
            var rolled = new List<string>();
            var placement = new Placement(floor, wall, reach, ship, point.Label);

            if (provisionMarkers.TryGetValue(point, out LootCategory provisionCategory))
            {
                var provision = point.Pool.RollIn(provisionCategory, rng);
                if (provision == null)
                {
                    lastReport.Add("point " + point.Label + ": AUTHORING ERROR - no " +
                                   provisionCategory + " entry for reserved provision marker");
                    Debug.LogError(LogTag + " '" + scene.name + "' point " + point.Label +
                                   ": reserved provision marker has no " + provisionCategory + " entry");
                    continue;
                }

                SpawnEntry(provision, origin, root, rng, placement);
                rolled.Add("PROVISION-" + provisionCategory + ":" + provision.item.name);
                lastReport.Add("point " + point.Label + " cell(" + cell.x + "," + cell.y + ") world" + Fmt(origin) +
                               " walk=" + (walk < 0 ? "UNREACHABLE" : walk + "t") +
                               " placed=" + placement.Taken + " reserved=" + provisionCategory +
                               " snapped=" + Fmt(point.transform.position) + " -> (" + string.Join(", ", rolled) + ")");
                continue;
            }

            float spawnChance = DemoOptions.HighLootSpawns ? 1f : point.SpawnChance;
            if (spawnChance <= 0f || (spawnChance < 1f && rng.NextDouble() >= spawnChance))
            {
                lastReport.Add("point " + point.Label + " cell(" + cell.x + "," + cell.y + ") world" + Fmt(origin) +
                               " chance=" + Mathf.RoundToInt(spawnChance * 100f) + "% -> no spawn");
                continue;
            }

            var guaranteed = point.GuaranteedCategories;
            for (int g = 0; g < guaranteed.Length; g++)
            {
                var entry = point.Pool.RollIn(guaranteed[g], rng);
                if (entry == null)
                {
                    Debug.LogWarning(LogTag + " " + scene.name + " point " + point.Label +
                                     ": pool has no " + guaranteed[g] + " entry, coverage not met here");
                    continue;
                }
                SpawnEntry(entry, origin, root, rng, placement);
                rolled.Add(guaranteed[g] + ":" + entry.item.name);
            }

            float optionalChance = point.Pool.OptionalSpawnProbability;
            int rolls = optionalChance >= 1f || DemoOptions.HighLootSpawns || (optionalChance > 0f && rng.NextDouble() < optionalChance)
                ? Range(rng, point.MinRolls, point.MaxRolls)
                : 0;
            if (DemoOptions.HighLootSpawns) rolls = Mathf.Min(12, rolls * 2);
            for (int r = 0; r < rolls; r++)
            {
                var entry = point.Pool.Roll(rng);
                if (entry == null) break;
                SpawnEntry(entry, origin, root, rng, placement);
                rolled.Add(entry.category + ":" + entry.item.name);
            }

            if (placement.Shared > 0)
                Debug.LogWarning(LogTag + " " + scene.name + " point " + point.Label + ": " + placement.Shared +
                                 " item(s) had no free slot and share a pointer target with a neighbour");

            lastReport.Add("point " + point.Label + " cell(" + cell.x + "," + cell.y + ") world" + Fmt(origin) +
                           " walk=" + (walk < 0 ? "UNREACHABLE" : walk + "t") +
                           " placed=" + placement.Taken + " sharedSlots=" + placement.Shared +
                           " snapped=" + Fmt(point.transform.position) + " -> (" + string.Join(", ", rolled) + ")");
        }

        Physics2D.SyncTransforms();

        LastRollSummary = "'" + scene.name + "' seed " + seed + " shipClearance=" + (shipStaged ? "staged" : "not-yet-staged") +
                          " points " + points.Count + " provisions Food=" + guaranteedFood + " Water=" + guaranteedWater +
                          " items " + LastSpawnedItems + " categories " + CategoryText();
        Debug.Log(LogTag + " " + LastRollSummary);
        for (int i = 0; i < lastReport.Count; i++) Debug.Log(LogTag + "   " + lastReport[i]);
    }

    static Dictionary<LootSpawnPoint, LootCategory> SelectProvisionMarkers(
        List<LootSpawnPoint> points, Tilemap floor, Tilemap wall, Dictionary<Vector3Int, int> reach,
        Rect ship, int sceneSeed, out int selectedFood, out int selectedWater)
    {
        var selected = new Dictionary<LootSpawnPoint, LootCategory>();
        selectedFood = 0;
        selectedWater = 0;

        var settings = GameplaySettings.Expedition;
        if (settings == null || RoomRunState.RoomsVisited <= 0) return selected;

        int foodTarget = settings.RequiredSupplies(settings.requiredFood, RoomRunState.RoomsVisited) +
                         Mathf.Max(0, settings.guaranteedSupplySurplus);
        int waterTarget = settings.RequiredSupplies(settings.requiredWater, RoomRunState.RoomsVisited) +
                          Mathf.Max(0, settings.guaranteedSupplySurplus);

        var candidates = new List<LootSpawnPoint>();
        for (int i = 0; i < points.Count; i++)
        {
            LootSpawnPoint point = points[i];
            if (point == null || point.Pool == null || point.Pool.IsEmpty) continue;
            if (!HasEligibleEntry(point.Pool, LootCategory.Food) &&
                !HasEligibleEntry(point.Pool, LootCategory.Water)) continue;
            if (!SnapToLegalCell(floor, wall, reach, ship, point.transform.position, out _, out _)) continue;
            candidates.Add(point);
        }

        var selectionRng = new System.Random(unchecked(sceneSeed ^ StableHash("provision-markers")));
        for (int i = candidates.Count - 1; i > 0; i--)
        {
            int swap = selectionRng.Next(i + 1);
            LootSpawnPoint temporary = candidates[i];
            candidates[i] = candidates[swap];
            candidates[swap] = temporary;
        }

        // Alternate categories while walking the shuffled list so both supplies are spread around the room.
        bool chooseFood = selectionRng.Next(2) == 0;
        for (int i = 0; i < candidates.Count && (selectedFood < foodTarget || selectedWater < waterTarget); i++)
        {
            LootSpawnPoint point = candidates[i];
            bool canFood = selectedFood < foodTarget && HasEligibleEntry(point.Pool, LootCategory.Food);
            bool canWater = selectedWater < waterTarget && HasEligibleEntry(point.Pool, LootCategory.Water);
            LootCategory category;
            if (canFood && canWater) category = chooseFood ? LootCategory.Food : LootCategory.Water;
            else if (canFood) category = LootCategory.Food;
            else if (canWater) category = LootCategory.Water;
            else continue;

            selected.Add(point, category);
            if (category == LootCategory.Food) selectedFood++;
            else selectedWater++;
            chooseFood = !chooseFood;
        }

        if (selectedFood < foodTarget || selectedWater < waterTarget)
            Debug.LogError(LogTag + " provision guarantee could reserve only Food=" + selectedFood + "/" + foodTarget +
                           " Water=" + selectedWater + "/" + waterTarget +
                           "; add more valid loot markers to this room");

        return selected;
    }

    static bool HasEligibleEntry(LootPool pool, LootCategory category)
    {
        if (pool == null) return false;
        var entries = pool.Entries;
        for (int i = 0; i < entries.Length; i++)
            if (entries[i] != null && entries[i].item != null && entries[i].weight > 0f &&
                entries[i].category == category) return true;
        return false;
    }

    // ------------------------------------------------------------------ authoring -> points

    static List<LootSpawnPoint> FindAuthoredPoints(Scene scene)
    {
        var found = new List<LootSpawnPoint>();
        var roots = scene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++)
        {
            if (roots[i] == null) continue;
            var points = roots[i].GetComponentsInChildren<LootSpawnPoint>(true);
            for (int j = 0; j < points.Length; j++) if (points[j] != null) found.Add(points[j]);
        }
        return found;
    }

    static void Materialise(LootLayout layout, Transform root, List<LootSpawnPoint> into)
    {
        var specs = layout.Points;
        for (int i = 0; i < specs.Length; i++)
        {
            var spec = specs[i];
            var go = new GameObject("LootSpawnPoint " + i + (string.IsNullOrEmpty(spec.note) ? "" : " (" + spec.note + ")"));
            go.transform.SetParent(root, false);
            go.transform.position = new Vector3(spec.position.x, spec.position.y, 0f);
            var point = go.AddComponent<LootSpawnPoint>();
            point.Configure(string.IsNullOrEmpty(spec.note) ? go.name : spec.note,
                spec.poolOverride != null ? spec.poolOverride : layout.DefaultPool,
                spec.minRolls, spec.maxRolls, spec.spawnChance,
                spec.guaranteedCoverage ? AllCategories : NoCategories);
            into.Add(point);
        }
    }

    // ------------------------------------------------------------------ placement validity

    static bool SnapToLegalCell(Tilemap floor, Tilemap wall, Dictionary<Vector3Int, int> reach, Rect ship,
                                Vector3 wanted, out Vector3Int cell, out int walk)
    {
        var start = floor.WorldToCell(wanted);
        cell = start;
        walk = -1;
        bool found = false;
        int bestSq = int.MaxValue;

        for (int r = 0; r <= SnapRadius; r++)
        {
            bool anyThisRing = false;
            for (int dx = -r; dx <= r; dx++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != r) continue;
                    var c = new Vector3Int(start.x + dx, start.y + dy, 0);
                    if (!floor.HasTile(c)) continue;                      // must be floor
                    if (wall != null && wall.HasTile(c)) continue;        // and not a wall tile on top of it
                    if (BlockedByShip(ship, floor.GetCellCenterWorld(c))) continue;
                    if (!reach.ContainsKey(c)) continue;                  // and be connected to the playable map
                    anyThisRing = true;
                    int sq = dx * dx + dy * dy;
                    if (!found || sq < bestSq) { cell = c; bestSq = sq; found = true; }
                }
            }
            if (anyThisRing) break; // nearest legal ring wins
        }

        if (!found) return false;
        int wd;
        walk = reach.TryGetValue(cell, out wd) ? wd : -1;
        return true;
    }

    static bool BlockedByShip(Rect ship, Vector3 world)
    {
        return ship.width > 0f && ship.height > 0f && ship.Contains(new Vector2(world.x, world.y));
    }

    // The ship is only measured once HomeShipStaging has actually staged it for THIS map: measuring earlier
    // would use the hub anchor and wrongly exclude legal floor cells that merely happen to sit over it.
    static Rect ShipBoundsFor(Scene scene, out bool staged)
    {
        staged = HomeShipStaging.Instance != null && HomeShipStaging.Instance.LastStagedScene == scene.name;
        if (!staged) return new Rect();
        var ship = GameObject.Find("[HomeShip]");
        if (ship == null) return new Rect();
        var renderers = ship.GetComponentsInChildren<SpriteRenderer>(true);
        bool first = true;
        Bounds bounds = new Bounds();
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] == null) continue;
            if (first) { bounds = renderers[i].bounds; first = false; }
            else bounds.Encapsulate(renderers[i].bounds);
        }
        if (first) return new Rect();
        return Rect.MinMaxRect(bounds.min.x - ShipClearance, bounds.min.y - ShipClearance,
                               bounds.max.x + ShipClearance, bounds.max.y + ShipClearance);
    }

    static Dictionary<Vector3Int, int> Reachable(Tilemap floor, Vector3Int start)
    {
        var dist = new Dictionary<Vector3Int, int>();
        if (!floor.HasTile(start))
        {
            // Fork starts the player aboard the attached ship, outside the combat map's tilemap.
            // Seed the flood fill from the nearest map floor so loot can still validate its rooms.
            bool found = false;
            int best = int.MaxValue;
            Vector3Int wanted = start;
            var cells = floor.cellBounds.allPositionsWithin;
            while (cells.MoveNext())
            {
                Vector3Int candidate = cells.Current;
                if (!floor.HasTile(candidate)) continue;
                int dx = candidate.x - wanted.x;
                int dy = candidate.y - wanted.y;
                int sq = dx * dx + dy * dy;
                if (found && sq >= best) continue;
                start = candidate;
                best = sq;
                found = true;
            }
            if (!found) return dist;
        }
        dist[start] = 0;
        var queue = new Queue<Vector3Int>();
        queue.Enqueue(start);
        while (queue.Count > 0)
        {
            var c = queue.Dequeue();
            int d = dist[c] + 1;
            for (int i = 0; i < 4; i++)
            {
                var n = c + Steps[i];
                if (dist.ContainsKey(n) || !floor.HasTile(n)) continue;
                dist[n] = d;
                queue.Enqueue(n);
            }
        }
        return dist;
    }

    static readonly Vector3Int[] Steps =
    {
        new Vector3Int(1, 0, 0), new Vector3Int(-1, 0, 0),
        new Vector3Int(0, 1, 0), new Vector3Int(0, -1, 0),
    };

    static void FindMaps(Scene scene, out Tilemap wall, out Tilemap floor)
    {
        wall = null;
        floor = GridPathfinder.FindSceneFloor(scene);
        var roots = scene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++)
        {
            if (roots[i] == null) continue;
            var maps = roots[i].GetComponentsInChildren<Tilemap>(true);
            for (int j = 0; j < maps.Length; j++)
            {
                if (maps[j] == null) continue;
                // An authored attachable ship carries its own child tilemaps, including one also named
                // "floor". Loot belongs to the combat map, so never let the ship's deck replace the
                // scene's navigation floor simply because its root was enumerated later.
                if (maps[j].GetComponentInParent<AttachableHomeShip>(true) != null) continue;
                if (maps[j].name == "wall" && maps[j].GetComponent<TilemapCollider2D>() != null) wall = maps[j];
            }
        }
    }

    // ------------------------------------------------------------------ spawning

    // Item colliders are 0.35-radius circles ("m_Radius: 0.35"), so two items closer than 0.7 overlap and
    // HandSystem's hover (collider.OverlapPoint) can only ever return one of them: the rest are un-clickable no
    // matter how precisely the pointer is placed. Items rolled for one authored point are laid out on this
    // nearest-first grid instead, so each copy is a real, separately collectible physical item.
    const float SlotPitch = 0.78f;
    const float MinSeparation = 0.7f;
    static readonly Vector2[] Slots = BuildSlots();

    static Vector2[] BuildSlots()
    {
        var list = new List<Vector2>();
        for (int dx = -2; dx <= 2; dx++)
            for (int dy = -2; dy <= 2; dy++)
                list.Add(new Vector2(dx * SlotPitch, dy * SlotPitch));
        // Nearest-first, then y, then x: a fixed order, so the same seed places the same item in the same slot.
        list.Sort(delegate (Vector2 a, Vector2 b)
        {
            float da = a.sqrMagnitude, db = b.sqrMagnitude;
            if (da != db) return da < db ? -1 : 1;
            if (a.y != b.y) return a.y < b.y ? -1 : 1;
            if (a.x != b.x) return a.x < b.x ? -1 : 1;
            return 0;
        });
        return list.ToArray();
    }

    // Per-point bookkeeping: which world positions this point already used, and the legality test every
    // candidate slot has to pass (floor tile, no wall tile, outside the parked ship, walk-reachable).
    sealed class Placement
    {
        readonly Tilemap floor, wall;
        readonly Dictionary<Vector3Int, int> reach;
        readonly Rect ship;
        readonly List<Vector2> taken = new List<Vector2>();

        public Placement(Tilemap floor, Tilemap wall, Dictionary<Vector3Int, int> reach, Rect ship, string label)
        {
            this.floor = floor; this.wall = wall; this.reach = reach; this.ship = ship;
        }

        public int Shared;
        public int Taken { get { return taken.Count; } }

        public bool Legal(Vector3 world)
        {
            var cell = floor.WorldToCell(world);
            if (!floor.HasTile(cell)) return false;
            if (wall != null && wall.HasTile(cell)) return false;
            if (BlockedByShip(ship, world)) return false;
            return reach.ContainsKey(cell);          // reachable, not merely walkable-looking
        }

        public bool Clear(Vector3 world)
        {
            var p = new Vector2(world.x, world.y);
            for (int i = 0; i < taken.Count; i++)
                if (Vector2.Distance(taken[i], p) < MinSeparation) return false;
            return true;
        }

        public void Take(Vector3 world) { taken.Add(new Vector2(world.x, world.y)); }
    }

    static void SpawnEntry(LootPool.Entry entry, Vector3 origin, Transform parent, System.Random rng, Placement placement)
    {
        if (entry == null || entry.item == null) return;
        int amount = LootPool.AmountFor(entry, rng);
        for (int i = 0; i < amount; i++)
        {
            // The authored point is the anchor; the copies fan out around it so each one stays a distinct,
            // hoverable item instead of stacking on the exact same pixel.
            Vector3 at = PickSlot(origin, placement);
            var item = SpawnItem(entry.item, at, parent);
            if (item == null) continue;
            placement.Take(at);
            LastSpawnedItems++;
            int have;
            lastCategoryCounts[entry.category] = lastCategoryCounts.TryGetValue(entry.category, out have) ? have + 1 : 1;
        }
    }

    static Vector3 PickSlot(Vector3 origin, Placement placement)
    {
        // Pass 1: a legal cell that is also far enough from everything already placed here.
        for (int i = 0; i < Slots.Length; i++)
        {
            var at = new Vector3(origin.x + Slots[i].x, origin.y + Slots[i].y, origin.z);
            if (placement.Legal(at) && placement.Clear(at)) return at;
        }
        // Pass 2: the point is boxed in - take the nearest legal cell even though a collider is shared, and
        // count it so the roll report says so instead of quietly stacking items.
        for (int i = 0; i < Slots.Length; i++)
        {
            var at = new Vector3(origin.x + Slots[i].x, origin.y + Slots[i].y, origin.z);
            if (placement.Legal(at)) { placement.Shared++; return at; }
        }
        placement.Shared++;
        return origin;      // the snapped point cell is legal by construction
    }

    static ItemComponent SpawnItem(ItemDefinition definition, Vector3 position, Transform parent)
    {
        var prefab = PrefabFor(definition);
        if (prefab == null)
        {
            Debug.LogError(LogTag + " no world prefab in Resources/" + PrefabFolder + " declares definition '" +
                           definition.name + "'; that entry cannot spawn until one exists");
            return null;
        }
        var go = UnityEngine.Object.Instantiate(prefab, position, Quaternion.identity, parent);
        go.name = prefab.name;
        return go.GetComponent<ItemComponent>();
    }

    static GameObject PrefabFor(ItemDefinition definition)
    {
        if (definition == null) return null;
        if (prefabByDefinition == null)
        {
            prefabByDefinition = new Dictionary<string, GameObject>();
            var prefabs = Resources.LoadAll<GameObject>(PrefabFolder);
            for (int i = 0; i < prefabs.Length; i++)
            {
                var item = prefabs[i] != null ? prefabs[i].GetComponent<ItemComponent>() : null;
                if (item != null && item.Definition != null) prefabByDefinition[item.Definition.name] = prefabs[i];
            }
        }
        GameObject found;
        return prefabByDefinition.TryGetValue(definition.name, out found) ? found : null;
    }

    // ------------------------------------------------------------------ small helpers

    static int Range(System.Random rng, int lo, int hi)
    {
        lo = Mathf.Max(0, lo); hi = Mathf.Max(lo, hi);
        return hi == lo ? lo : rng.Next(lo, hi + 1);
    }

    static string CategoryText()
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i <= (int)LootCategory.Weapon; i++)
        {
            var category = (LootCategory)i;
            int count;
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(category).Append('=').Append(lastCategoryCounts.TryGetValue(category, out count) ? count : 0);
        }
        return sb.ToString();
    }

    static string Fmt(Vector3 v)
    {
        return "(" + v.x.ToString("0.##") + "," + v.y.ToString("0.##") + ")";
    }

    // string.GetHashCode() is randomised per process on this runtime, so a stable FNV-1a is used instead - the
    // evidence requirement is that the same seed reproduces the same roster in a different process.
    static int StableHash(string text)
    {
        unchecked
        {
            uint hash = 2166136261u;
            for (int i = 0; i < text.Length; i++) { hash ^= text[i]; hash *= 16777619u; }
            return (int)hash;
        }
    }

    static int SeedFromCommandLine(out bool fromCli)
    {
        fromCli = false;
        var args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == null || !args[i].StartsWith(SeedFlag, StringComparison.Ordinal)) continue;
            int parsed;
            if (int.TryParse(args[i].Substring(SeedFlag.Length), out parsed)) { fromCli = true; return parsed; }
        }
        return unchecked(Environment.TickCount ^ DateTime.UtcNow.Millisecond);
    }
}
