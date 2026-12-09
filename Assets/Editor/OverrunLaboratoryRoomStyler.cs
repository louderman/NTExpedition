using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

public static class OverrunLaboratoryRoomStyler
{
    const string ThemeRootName = "Overrun Laboratory Theme";
    const string GeneratedTileFolder = "Assets/Data/Tiles/OverrunLaboratory";
    const string DecorSheetPath = "Assets/Sprites/SS14/DerelictDecor/DerelictDecor.png";
    const string Kudzu11Path = GeneratedTileFolder + "/kudzu_11.asset";
    const string Kudzu22Path = GeneratedTileFolder + "/kudzu_22.asset";
    const string WarningLinePath = "Assets/Data/Tiles/SS13RoomDecor/warning_line.asset";
    const string WarningCornerPath = "Assets/Data/Tiles/SS13RoomDecor/warning_corner.asset";

    sealed class RoomSpec
    {
        public readonly string ScenePath;
        public readonly int Seed;
        public readonly float KudzuDensity;
        public readonly bool KeepCentreClear;
        public readonly Vector2[] ClusterAnchors;

        public RoomSpec(string scenePath, int seed, float kudzuDensity, bool keepCentreClear,
            params Vector2[] clusterAnchors)
        {
            ScenePath = scenePath;
            Seed = seed;
            KudzuDensity = kudzuDensity;
            KeepCentreClear = keepCentreClear;
            ClusterAnchors = clusterAnchors;
        }
    }

    // Anchors are normalized within each room's occupied floor bounds. The generated growth stays
    // connected around these authored points, rather than becoming uniform procedural noise.
    static readonly RoomSpec[] Rooms =
    {
        new("Assets/Scenes/MediumExploreRoom.unity", 4103, 0.30f, false,
            new(.04f, .16f), new(.08f, .52f), new(.12f, .84f),
            new(.20f, .58f), new(.25f, .30f), new(.31f, .70f),
            new(.39f, .16f), new(.43f, .48f), new(.48f, .86f),
            new(.55f, .18f), new(.61f, .82f), new(.72f, .42f),
            new(.77f, .12f), new(.82f, .72f), new(.91f, .22f),
            new(.94f, .88f), new(.97f, .58f)),
        new("Assets/Scenes/LargeExploreArena.unity", 7211, 0.32f, false,
            new(.05f, .14f), new(.08f, .48f), new(.12f, .86f),
            new(.19f, .58f), new(.26f, .30f), new(.31f, .72f),
            new(.38f, .14f), new(.44f, .50f), new(.49f, .88f),
            new(.55f, .16f), new(.61f, .84f), new(.73f, .40f),
            new(.78f, .12f), new(.82f, .70f), new(.91f, .20f),
            new(.94f, .88f), new(.96f, .54f)),
        new("Assets/Scenes/LargeBattleArena.unity", 9323, 0.25f, true,
            new(.04f, .14f), new(.06f, .48f), new(.10f, .86f),
            new(.20f, .52f), new(.28f, .16f), new(.30f, .82f),
            new(.42f, .12f), new(.44f, .88f), new(.56f, .12f),
            new(.58f, .88f), new(.70f, .16f), new(.72f, .84f),
            new(.82f, .48f), new(.88f, .30f), new(.92f, .72f),
            new(.97f, .50f)),
    };

    [MenuItem("Tools/Wreckbound/Rooms/Apply Overrun Laboratory Styling")]
    public static void Apply()
    {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        LoadOrCreateKudzuTile("kudzu_11");
        LoadOrCreateKudzuTile("kudzu_22");
        AssetDatabase.SaveAssets();

        string originalScenePath = SceneManager.GetActiveScene().path;
        foreach (RoomSpec room in Rooms)
            ApplyToRoom(room);

        AssetDatabase.SaveAssets();
        if (!string.IsNullOrEmpty(originalScenePath) && File.Exists(originalScenePath))
            EditorSceneManager.OpenScene(originalScenePath, OpenSceneMode.Single);

        Debug.Log("OVERRUN_STYLE_PASS added isolated red-kudzu and hazard-tape layers to 3 rooms");
    }

    [MenuItem("Tools/Wreckbound/Rooms/Remove Overrun Laboratory Styling")]
    public static void Remove()
    {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        string originalScenePath = SceneManager.GetActiveScene().path;
        foreach (RoomSpec room in Rooms)
        {
            Scene scene = EditorSceneManager.OpenScene(room.ScenePath, OpenSceneMode.Single);
            GameObject themeRoot = FindThemeRoot(scene);
            if (themeRoot == null) continue;
            UnityEngine.Object.DestroyImmediate(themeRoot);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        if (!string.IsNullOrEmpty(originalScenePath) && File.Exists(originalScenePath))
            EditorSceneManager.OpenScene(originalScenePath, OpenSceneMode.Single);

        Debug.Log("OVERRUN_STYLE_REMOVED removed only the isolated theme layers; base rooms are unchanged");
    }

    [MenuItem("Tools/Wreckbound/Rooms/Verify Overrun Laboratory Styling")]
    public static void Verify()
    {
        var failures = new System.Text.StringBuilder();
        foreach (RoomSpec room in Rooms)
        {
            Scene scene = EditorSceneManager.OpenScene(room.ScenePath, OpenSceneMode.Single);
            GameObject root = FindThemeRoot(scene);
            if (root == null)
            {
                failures.AppendLine($"{scene.name}: missing {ThemeRootName}");
                continue;
            }

            Tilemap kudzu = root.transform.Find("Red Kudzu")?.GetComponent<Tilemap>();
            Tilemap tape = root.transform.Find("Hazard Tape")?.GetComponent<Tilemap>();
            if (kudzu == null || OccupiedCells(kudzu).Count < 24)
                failures.AppendLine($"{scene.name}: red kudzu layer is missing or too sparse");
            if (tape == null || OccupiedCells(tape).Count < 4)
                failures.AppendLine($"{scene.name}: hazard tape layer is missing or too sparse");
            if (root.GetComponentsInChildren<Collider2D>(true).Length != 0)
                failures.AppendLine($"{scene.name}: theme must remain visual-only and non-colliding");
        }

        if (failures.Length > 0)
            throw new InvalidOperationException("OVERRUN_STYLE_RED:\n" + failures);
        Debug.Log("OVERRUN_STYLE_VERIFIED all theme layers are populated, removable, and non-colliding");
    }

    static void ApplyToRoom(RoomSpec room)
    {
        Scene scene = EditorSceneManager.OpenScene(room.ScenePath, OpenSceneMode.Single);
        // Opening a scene can unload UnityEngine.Object references held only by editor code. Reload
        // every tile here so all three scenes serialize durable asset references.
        TileBase kudzu11 = AssetDatabase.LoadAssetAtPath<TileBase>(Kudzu11Path);
        TileBase kudzu22 = AssetDatabase.LoadAssetAtPath<TileBase>(Kudzu22Path);
        TileBase warningLine = AssetDatabase.LoadAssetAtPath<TileBase>(WarningLinePath);
        TileBase warningCorner = AssetDatabase.LoadAssetAtPath<TileBase>(WarningCornerPath);
        if (kudzu11 == null || kudzu22 == null || warningLine == null || warningCorner == null)
            throw new InvalidOperationException(
                "Theme tiles are missing. Run Tools/SS13/Build Room Decor Tiles before applying styling.");

        GameObject oldRoot = FindThemeRoot(scene);
        if (oldRoot != null) UnityEngine.Object.DestroyImmediate(oldRoot);

        Grid grid = FindPrimaryGrid(scene);
        Tilemap floor = FindPrimaryFloor(grid);
        if (grid == null || floor == null)
            throw new InvalidOperationException($"{scene.name}: could not find the primary room floor");

        HashSet<Vector3Int> floorCells = OccupiedCells(floor);
        if (floorCells.Count == 0)
            throw new InvalidOperationException($"{scene.name}: primary floor contains no tiles");

        GameObject root = new(ThemeRootName);
        root.transform.SetParent(grid.transform, false);
        Tilemap kudzuMap = CreateLayer(root.transform, "Red Kudzu", floor, 2);
        Tilemap tapeMap = CreateLayer(root.transform, "Hazard Tape", floor, 3);

        BoundsInt bounds = BoundsFor(floorCells);
        HashSet<Vector3Int> candidates = new(floorCells);
        if (room.KeepCentreClear)
        {
            foreach (Vector3Int cell in floorCells)
            {
                Vector2 normalized = Normalize(cell, bounds);
                if (normalized.x > .34f && normalized.x < .66f &&
                    normalized.y > .32f && normalized.y < .68f)
                    candidates.Remove(cell);
            }
        }

        int targetCount = Mathf.Clamp(
            Mathf.RoundToInt(floorCells.Count * room.KudzuDensity), 24, 1200);
        HashSet<Vector3Int> growth = GrowClusters(candidates, bounds, room.ClusterAnchors,
            targetCount, room.Seed);

        foreach (Vector3Int cell in growth)
        {
            int hash = StableHash(cell, room.Seed);
            kudzuMap.SetTile(cell, (hash & 1) == 0 ? kudzu11 : kudzu22);
            kudzuMap.SetTransformMatrix(cell, Matrix4x4.Rotate(
                Quaternion.Euler(0f, 0f, 90f * ((hash >> 2) & 3))));
        }

        int tapeCount = AddHazardBoundary(
            tapeMap, floorCells, growth, warningLine, warningCorner, room.Seed);
        kudzuMap.CompressBounds();
        tapeMap.CompressBounds();

        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene))
            throw new IOException($"Unity could not save {room.ScenePath}");

        Debug.Log($"{scene.name}: styled {growth.Count} kudzu and " +
            $"{tapeCount} hazard-tape cells over {floorCells.Count} floor cells");
    }

    static int AddHazardBoundary(Tilemap tapeMap, HashSet<Vector3Int> floor,
        HashSet<Vector3Int> growth, TileBase warningLine, TileBase warningCorner, int seed)
    {
        int placed = 0;
        Vector3Int[] directions = { Vector3Int.down, Vector3Int.right, Vector3Int.up, Vector3Int.left };
        foreach (Vector3Int cell in floor)
        {
            if (growth.Contains(cell)) continue;
            var adjacentGrowth = new List<int>();
            for (int i = 0; i < directions.Length; i++)
                if (growth.Contains(cell + directions[i])) adjacentGrowth.Add(i);
            if (adjacentGrowth.Count == 0) continue;

            int hash = StableHash(cell, seed + 197);
            // Leave gaps so the tape reads as authored warning segments, not a perfect game outline.
            if ((hash & 3) != 0) continue;

            bool corner = adjacentGrowth.Count >= 2 &&
                Math.Abs(adjacentGrowth[0] - adjacentGrowth[1]) != 2;
            int direction = adjacentGrowth[0];
            tapeMap.SetTile(cell, corner ? warningCorner : warningLine);
            tapeMap.SetTransformMatrix(cell, Matrix4x4.Rotate(
                Quaternion.Euler(0f, 0f, direction * 90f)));
            placed++;
        }
        return placed;
    }

    static HashSet<Vector3Int> GrowClusters(HashSet<Vector3Int> candidates, BoundsInt bounds,
        Vector2[] anchors, int targetCount, int seed)
    {
        var selected = new HashSet<Vector3Int>();
        var frontier = new List<Vector3Int>();
        var random = new System.Random(seed);
        Vector3Int[] directions = { Vector3Int.up, Vector3Int.right, Vector3Int.down, Vector3Int.left };

        foreach (Vector2 anchor in anchors)
        {
            Vector3Int requested = new(
                bounds.xMin + Mathf.RoundToInt(anchor.x * Mathf.Max(1, bounds.size.x - 1)),
                bounds.yMin + Mathf.RoundToInt(anchor.y * Mathf.Max(1, bounds.size.y - 1)), 0);
            Vector3Int start = candidates.OrderBy(cell => (cell - requested).sqrMagnitude).First();
            if (!selected.Add(start)) continue;
            foreach (Vector3Int direction in directions)
                if (candidates.Contains(start + direction)) frontier.Add(start + direction);
        }

        while (selected.Count < targetCount && frontier.Count > 0)
        {
            int index = random.Next(frontier.Count);
            Vector3Int cell = frontier[index];
            frontier.RemoveAt(index);
            if (!candidates.Contains(cell) || !selected.Add(cell)) continue;

            // Re-adding some neighbours weights growth toward thick, organic patches.
            foreach (Vector3Int direction in directions)
            {
                Vector3Int neighbour = cell + direction;
                if (candidates.Contains(neighbour) && !selected.Contains(neighbour))
                {
                    frontier.Add(neighbour);
                    if (random.NextDouble() < .28) frontier.Add(neighbour);
                }
            }
        }
        return selected;
    }

    static Tilemap CreateLayer(Transform parent, string name, Tilemap reference, int orderOffset)
    {
        GameObject layer = new(name, typeof(Tilemap), typeof(TilemapRenderer));
        layer.transform.SetParent(parent, false);
        Tilemap tilemap = layer.GetComponent<Tilemap>();
        tilemap.tileAnchor = reference.tileAnchor;
        tilemap.orientation = reference.orientation;
        tilemap.orientationMatrix = reference.orientationMatrix;

        TilemapRenderer renderer = layer.GetComponent<TilemapRenderer>();
        TilemapRenderer referenceRenderer = reference.GetComponent<TilemapRenderer>();
        if (referenceRenderer != null)
        {
            renderer.sortingLayerID = referenceRenderer.sortingLayerID;
            renderer.sortingOrder = referenceRenderer.sortingOrder + orderOffset;
            renderer.sharedMaterial = referenceRenderer.sharedMaterial;
        }
        return tilemap;
    }

    static Grid FindPrimaryGrid(Scene scene) => scene.GetRootGameObjects()
        .SelectMany(root => root.GetComponentsInChildren<Grid>(true))
        .OrderByDescending(grid => grid.GetComponentsInChildren<Tilemap>(true)
            .Sum(tilemap => tilemap.GetUsedTilesCount()))
        .FirstOrDefault();

    static Tilemap FindPrimaryFloor(Grid grid)
    {
        if (grid == null) return null;
        Transform themeRoot = grid.transform.Find(ThemeRootName);
        Tilemap[] maps = grid.GetComponentsInChildren<Tilemap>(true)
            .Where(map => !map.name.Equals("FloorDecor", StringComparison.OrdinalIgnoreCase) &&
                (themeRoot == null || !map.transform.IsChildOf(themeRoot)))
            .ToArray();
        Tilemap namedFloor = maps
            .Where(map => map.name.IndexOf("floor", StringComparison.OrdinalIgnoreCase) >= 0)
            .OrderByDescending(map => map.GetUsedTilesCount()).FirstOrDefault();
        return namedFloor ?? maps.OrderByDescending(map => map.GetUsedTilesCount()).FirstOrDefault();
    }

    static HashSet<Vector3Int> OccupiedCells(Tilemap tilemap)
    {
        var cells = new HashSet<Vector3Int>();
        foreach (Vector3Int cell in tilemap.cellBounds.allPositionsWithin)
            if (tilemap.HasTile(cell)) cells.Add(cell);
        return cells;
    }

    static BoundsInt BoundsFor(HashSet<Vector3Int> cells)
    {
        int minX = cells.Min(cell => cell.x);
        int minY = cells.Min(cell => cell.y);
        int maxX = cells.Max(cell => cell.x);
        int maxY = cells.Max(cell => cell.y);
        return new BoundsInt(minX, minY, 0, maxX - minX + 1, maxY - minY + 1, 1);
    }

    static Vector2 Normalize(Vector3Int cell, BoundsInt bounds) => new(
        Mathf.InverseLerp(bounds.xMin, bounds.xMax - 1, cell.x),
        Mathf.InverseLerp(bounds.yMin, bounds.yMax - 1, cell.y));

    static GameObject FindThemeRoot(Scene scene) => scene.GetRootGameObjects()
        .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
        .FirstOrDefault(item => item.name == ThemeRootName)?.gameObject;

    static Tile LoadOrCreateKudzuTile(string spriteName)
        => LoadOrCreateThemeTile(spriteName);

    static string ThemeTilePath(string spriteName) => $"{GeneratedTileFolder}/{spriteName}.asset";

    static Tile LoadOrCreateThemeTile(string spriteName)
    {
        EnsureAssetFolder(GeneratedTileFolder);
        string tilePath = ThemeTilePath(spriteName);
        Tile tile = AssetDatabase.LoadAssetAtPath<Tile>(tilePath);
        if (tile == null)
        {
            tile = ScriptableObject.CreateInstance<Tile>();
            AssetDatabase.CreateAsset(tile, tilePath);
        }

        Sprite sprite = AssetDatabase.LoadAllAssetsAtPath(DecorSheetPath)
            .OfType<Sprite>().FirstOrDefault(item => item.name == spriteName);
        if (sprite == null)
            throw new InvalidOperationException($"Could not find sprite {spriteName} in {DecorSheetPath}");

        tile.name = spriteName;
        tile.sprite = sprite;
        tile.color = Color.white;
        tile.transform = Matrix4x4.identity;
        tile.colliderType = Tile.ColliderType.None;
        tile.flags = TileFlags.LockColor;
        EditorUtility.SetDirty(tile);
        return tile;
    }

    static void EnsureAssetFolder(string folder)
    {
        string[] parts = folder.Split('/');
        string current = parts[0];
        for (int i = 1; i < parts.Length; i++)
        {
            string next = current + "/" + parts[i];
            if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);
            current = next;
        }
    }

    static int StableHash(Vector3Int cell, int seed)
    {
        unchecked
        {
            int hash = seed;
            hash = (hash * 397) ^ cell.x;
            hash = (hash * 397) ^ cell.y;
            hash ^= hash >> 16;
            return hash;
        }
    }
}
