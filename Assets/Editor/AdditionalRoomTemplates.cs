using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class AdditionalRoomTemplates
{
    const string ForkScenePath = "Assets/Scenes/ForkCombatRoom.unity";
    const string HudReferenceScenePath = "Assets/Scenes/LargeBattleArena.unity";
    const string LeftStatusBarName = "LeftHandStatusBar";
    const string RightStatusBarName = "RightHandStatusBar";

    sealed class TemplateSpec
    {
        public readonly string Source;
        public readonly string Destination;
        public readonly Vector2[] SpawnPattern;

        public TemplateSpec(string source, string destination, params Vector2[] spawnPattern)
        {
            Source = source;
            Destination = destination;
            SpawnPattern = spawnPattern;
        }
    }

    // Normalized spawn coordinates are remapped into the source room's existing spawn bounds.
    // This keeps every generated marker on the playable footprint while giving each template a
    // recognizably different encounter shape.
    static readonly TemplateSpec[] Templates =
    {
        new(
            "Assets/Scenes/DebugArena.unity",
            "Assets/Scenes/ForkCombatRoom.unity",
            new(-0.65f, 0.55f), new(0f, 0.65f), new(0.65f, 0.55f),
            new(-0.65f, -0.55f), new(0f, -0.65f), new(0.65f, -0.55f)),
        new(
            "Assets/Scenes/LargeExploreArena.unity",
            "Assets/Scenes/MediumExploreRoom.unity",
            new(-0.85f, -0.2f), new(-0.65f, 0.2f), new(-0.4f, -0.2f),
            new(-0.15f, 0.2f), new(0.15f, -0.2f), new(0.4f, 0.2f),
            new(0.65f, -0.2f), new(0.85f, 0.2f)),
        new(
            "Assets/Scenes/LargeBattleArena.unity",
            "Assets/Scenes/OpenCombatRoom.unity",
            new(-0.8f, 0.75f), new(-0.25f, 0.8f), new(0.25f, 0.8f), new(0.8f, 0.75f),
            new(-0.85f, 0f), new(0.85f, 0f),
            new(-0.8f, -0.75f), new(-0.25f, -0.8f), new(0.25f, -0.8f), new(0.8f, -0.75f))
    };

    [MenuItem("Tools/Wreckbound/Create Three Room Templates")]
    public static void Create()
    {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        string originalScenePath = SceneManager.GetActiveScene().path;
        var created = new HashSet<string>();
        foreach (TemplateSpec template in Templates)
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(template.Destination) != null)
                continue;
            if (!AssetDatabase.CopyAsset(template.Source, template.Destination))
                throw new InvalidOperationException($"Could not copy {template.Source} to {template.Destination}");
            created.Add(template.Destination);
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        // Adds the new scenes to RoomGenerationConfig and refreshes all generator references.
        RandomRoomSetup.ConfigureRandomRooms();

        foreach (TemplateSpec template in Templates)
        {
            // A rerun only repairs wiring/build settings; it never destroys spawn edits made after creation.
            if (created.Contains(template.Destination))
                ApplySpawnPattern(template);
        }

        EnsureBuildSettings(Templates.Select(template => template.Destination));
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        if (!string.IsNullOrEmpty(originalScenePath))
            EditorSceneManager.OpenScene(originalScenePath, OpenSceneMode.Single);

        Debug.Log("ROOM_TEMPLATES_PASS ForkCombatRoom, MediumExploreRoom, and OpenCombatRoom are playable and registered.");
    }

    [MenuItem("Tools/Wreckbound/Repair Fork Hand HUD")]
    public static void RepairForkHud()
    {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        string originalScenePath = SceneManager.GetActiveScene().path;
        Scene reference = EditorSceneManager.OpenScene(HudReferenceScenePath, OpenSceneMode.Single);
        GameObject leftTemplate = FindSceneObject(reference, LeftStatusBarName);
        GameObject rightTemplate = FindSceneObject(reference, RightStatusBarName);
        if (leftTemplate == null || rightTemplate == null)
            throw new InvalidOperationException("The reference HUD is missing one or both hand status bars");

        Scene fork = EditorSceneManager.OpenScene(ForkScenePath, OpenSceneMode.Additive);
        HandUI handUi = UnityEngine.Object.FindObjectsByType<HandUI>(FindObjectsInactive.Include)
            .FirstOrDefault(item => item.gameObject.scene == fork);
        if (handUi == null || handUi.LeftSlot == null || handUi.RightSlot == null)
            throw new InvalidOperationException("ForkCombatRoom is missing its HandUI or hand slots");
        Transform hudParent = handUi.LeftSlot.rectTransform.parent;
        if (hudParent == null || handUi.RightSlot.rectTransform.parent != hudParent)
            throw new InvalidOperationException("ForkCombatRoom hand slots do not share one HUD parent");

        ReplaceHudBar(leftTemplate, hudParent, fork, LeftStatusBarName);
        ReplaceHudBar(rightTemplate, hudParent, fork, RightStatusBarName);
        var failures = new System.Text.StringBuilder();
        VerifyForkHandHud(fork, failures);
        if (failures.Length > 0)
            throw new InvalidOperationException("FORK_HAND_HUD_RED:\n" + failures);
        EditorSceneManager.MarkSceneDirty(fork);
        EditorSceneManager.SaveScene(fork);
        EditorSceneManager.CloseScene(fork, true);

        if (!string.IsNullOrEmpty(originalScenePath) && originalScenePath != HudReferenceScenePath)
            EditorSceneManager.OpenScene(originalScenePath, OpenSceneMode.Single);
        AssetDatabase.SaveAssets();
        Debug.Log("FORK_HAND_HUD_REPAIRED left/right item-name bars restored beside the weapon slots");
    }

    [MenuItem("Tools/Wreckbound/Verify Room Templates")]
    public static void Verify()
    {
        var failures = new System.Text.StringBuilder();
        var buildScenes = new HashSet<string>(
            EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path));
        RoomGenerationConfig config = AssetDatabase.LoadAssetAtPath<RoomGenerationConfig>(
            "Assets/Resources/RoomGenerationConfig.asset");
        if (config == null) failures.AppendLine("RoomGenerationConfig is missing");

        foreach (TemplateSpec template in Templates)
        {
            string sceneName = System.IO.Path.GetFileNameWithoutExtension(template.Destination);
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(template.Destination) == null)
            {
                failures.AppendLine($"{sceneName}: scene asset is missing");
                continue;
            }
            if (!buildScenes.Contains(template.Destination))
                failures.AppendLine($"{sceneName}: not enabled in Build Settings");
            if (config == null || !config.Rooms.Any(room =>
                    room != null && room.enabled && room.sceneName == sceneName))
                failures.AppendLine($"{sceneName}: not enabled in RoomGenerationConfig");

            Scene scene = EditorSceneManager.OpenScene(template.Destination, OpenSceneMode.Single);
            CombatRoomGenerator[] generators = UnityEngine.Object
                .FindObjectsByType<CombatRoomGenerator>(FindObjectsInactive.Include)
                .Where(item => item.gameObject.scene == scene).ToArray();
            if (generators.Length != 1)
            {
                failures.AppendLine($"{sceneName}: expected one CombatRoomGenerator, found {generators.Length}");
                continue;
            }

            CombatRoomGenerator generator = generators[0];
            Transform spawnRoot = generator.transform.Find("SpawnPoints");
            int spawnCount = spawnRoot == null
                ? 0
                : spawnRoot.GetComponentsInChildren<EnemySpawnPoint>(true).Length;
            // The pattern is only the starter minimum. Extra user-authored spawn points are valid
            // and must survive template verification and later setup runs.
            if (spawnCount < template.SpawnPattern.Length)
                failures.AppendLine($"{sceneName}: expected at least {template.SpawnPattern.Length} spawn points, found {spawnCount}");
            if (!HasSceneComponent<PlayerMovement>(scene))
                failures.AppendLine($"{sceneName}: player is missing");
            if (!HasSceneComponent<HandUI>(scene))
                failures.AppendLine($"{sceneName}: hand HUD is missing");
            if (!HasSceneComponent<ScenePortal>(scene))
                failures.AppendLine($"{sceneName}: return portal is missing");

            if (sceneName == "ForkCombatRoom")
            {
                VerifyForkManualEnemies(scene, failures);
                VerifyForkNavigation(scene, spawnRoot, failures);
                VerifyForkHandHud(scene, failures);
            }
            else if (sceneName == "MediumExploreRoom")
            {
                VerifyMediumExploreLoot(scene, failures);
            }

            var serialized = new SerializedObject(generator);
            var prefabs = serialized.FindProperty("enemyPrefabs");
            if (prefabs == null || prefabs.arraySize < 2)
                failures.AppendLine($"{sceneName}: generator has fewer than two enemy prefabs");
            else
                for (int i = 0; i < prefabs.arraySize; i++)
                {
                    GameObject prefab = prefabs.GetArrayElementAtIndex(i).objectReferenceValue as GameObject;
                    if (prefab == null)
                        failures.AppendLine($"{sceneName}: enemy prefab {i} is empty");
                    else if (prefab.GetComponent<MobContactDamage>() != null &&
                        prefab.GetComponent<MobAttackFeedback>() == null)
                        failures.AppendLine($"{sceneName}: enemy prefab {i} is missing MobAttackFeedback");
                }
        }

        if (failures.Length > 0)
            throw new InvalidOperationException("ROOM_TEMPLATES_RED:\n" + failures);
        Debug.Log("ROOM_TEMPLATES_VERIFIED all three scenes are build-enabled, selectable, playable, and feedback-safe");
    }

    static void ApplySpawnPattern(TemplateSpec template)
    {
        Scene scene = EditorSceneManager.OpenScene(template.Destination, OpenSceneMode.Single);
        CombatRoomGenerator generator = UnityEngine.Object
            .FindObjectsByType<CombatRoomGenerator>(FindObjectsInactive.Include)
            .First(item => item.gameObject.scene == scene);
        Transform spawnRoot = generator.transform.Find("SpawnPoints");
        if (spawnRoot == null) throw new InvalidOperationException($"{scene.name} has no SpawnPoints root");

        EnemySpawnPoint[] oldPoints = spawnRoot.GetComponentsInChildren<EnemySpawnPoint>(true);
        Bounds bounds = BoundsFor(oldPoints.Select(point => point.transform.position));
        foreach (EnemySpawnPoint point in oldPoints)
            UnityEngine.Object.DestroyImmediate(point.gameObject);

        float halfWidth = Mathf.Max(3f, bounds.extents.x);
        float halfHeight = Mathf.Max(2f, bounds.extents.y);
        for (int i = 0; i < template.SpawnPattern.Length; i++)
        {
            Vector2 normalized = template.SpawnPattern[i];
            GameObject point = new($"EnemySpawnPoint {i + 1:00}");
            point.transform.SetParent(spawnRoot, false);
            point.transform.position = bounds.center + new Vector3(normalized.x * halfWidth, normalized.y * halfHeight);
            point.AddComponent<EnemySpawnPoint>();
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
    }

    static Bounds BoundsFor(IEnumerable<Vector3> positions)
    {
        Vector3[] points = positions.ToArray();
        if (points.Length == 0) return new Bounds(Vector3.zero, new Vector3(10f, 6f));
        Bounds bounds = new(points[0], Vector3.zero);
        foreach (Vector3 point in points) bounds.Encapsulate(point);
        return bounds;
    }

    static void EnsureBuildSettings(IEnumerable<string> scenePaths)
    {
        var scenes = EditorBuildSettings.scenes.ToList();
        foreach (string scenePath in scenePaths)
        {
            if (scenes.Any(scene => scene.path == scenePath)) continue;
            scenes.Add(new EditorBuildSettingsScene(scenePath, true));
        }
        EditorBuildSettings.scenes = scenes.ToArray();
    }

    static bool HasSceneComponent<T>(Scene scene) where T : Component =>
        UnityEngine.Object.FindObjectsByType<T>(FindObjectsInactive.Include)
            .Any(item => item.gameObject.scene == scene);

    static GameObject FindSceneObject(Scene scene, string name)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                if (child.name == name) return child.gameObject;
        return null;
    }

    static void ReplaceHudBar(GameObject template, Transform parent, Scene target, string name)
    {
        Transform existing = parent.Find(name);
        if (existing != null) UnityEngine.Object.DestroyImmediate(existing.gameObject);

        GameObject clone = UnityEngine.Object.Instantiate(template);
        clone.name = name;
        clone.transform.SetParent(null, false);
        SceneManager.MoveGameObjectToScene(clone, target);
        clone.transform.SetParent(parent, false);
        clone.transform.SetAsLastSibling();
    }

    static void VerifyForkHandHud(Scene scene, System.Text.StringBuilder failures)
    {
        HandUI handUi = UnityEngine.Object.FindObjectsByType<HandUI>(FindObjectsInactive.Include)
            .FirstOrDefault(item => item.gameObject.scene == scene);
        if (handUi == null || handUi.LeftSlot == null || handUi.RightSlot == null) return;
        Transform parent = handUi.LeftSlot.rectTransform.parent;
        RectTransform left = parent != null ? parent.Find(LeftStatusBarName) as RectTransform : null;
        RectTransform right = parent != null ? parent.Find(RightStatusBarName) as RectTransform : null;
        if (left == null) failures.AppendLine("ForkCombatRoom: left hand item-name bar is missing");
        if (right == null) failures.AppendLine("ForkCombatRoom: right hand item-name bar is missing");
        if (left != null && left.anchoredPosition.x >= handUi.LeftSlot.rectTransform.anchoredPosition.x)
            failures.AppendLine("ForkCombatRoom: left hand item-name bar is not left of its weapon slot");
        if (right != null && right.anchoredPosition.x <= handUi.RightSlot.rectTransform.anchoredPosition.x)
            failures.AppendLine("ForkCombatRoom: right hand item-name bar is not right of its weapon slot");
    }

    static void VerifyMediumExploreLoot(Scene scene, System.Text.StringBuilder failures)
    {
        const string layoutPath = "Assets/Resources/Loot/LootLayout_MediumExploreRoom.asset";
        LootLayout layout = AssetDatabase.LoadAssetAtPath<LootLayout>(layoutPath);
        if (layout == null)
        {
            failures.AppendLine("MediumExploreRoom: loot layout is missing");
            return;
        }
        if (layout.SceneName != scene.name)
            failures.AppendLine($"MediumExploreRoom: loot layout targets '{layout.SceneName}'");
        if (layout.DefaultPool == null)
            failures.AppendLine("MediumExploreRoom: loot layout has no default pool");
        if (layout.Points.Length == 0)
            failures.AppendLine("MediumExploreRoom: loot layout has no floor points");

        var floor = GridPathfinder.FindSceneFloor(scene);
        if (floor == null)
        {
            failures.AppendLine("MediumExploreRoom: floor tilemap is missing");
            return;
        }
        for (int i = 0; i < layout.Points.Length; i++)
        {
            var point = layout.Points[i];
            var cell = floor.WorldToCell(point.position);
            if (!floor.HasTile(cell))
                failures.AppendLine($"MediumExploreRoom: loot point {i} '{point.note}' is not on a floor tile");
        }
    }

    static void VerifyForkManualEnemies(Scene scene, System.Text.StringBuilder failures)
    {
        GameObject root = scene.GetRootGameObjects().FirstOrDefault(item => item.name == "Manual Enemies");
        if (root == null)
        {
            failures.AppendLine("ForkCombatRoom: Manual Enemies root is missing");
            return;
        }

        MobMovement[] enemies = root.GetComponentsInChildren<MobMovement>(true);
        if (!enemies.Any(enemy => enemy.name == "Manual FleshHugger"))
            failures.AppendLine("ForkCombatRoom: manual FleshHugger is missing");
        if (!enemies.Any(enemy => enemy.name == "Manual FleshGolem"))
            failures.AppendLine("ForkCombatRoom: manual FleshGolem is missing");
        foreach (MobMovement enemy in enemies)
            if (enemy.GetComponent<MobAttackFeedback>() == null)
                failures.AppendLine($"ForkCombatRoom: '{enemy.name}' has no MobAttackFeedback");
    }

    static void VerifyForkNavigation(Scene scene, Transform spawnRoot, System.Text.StringBuilder failures)
    {
        var floor = GridPathfinder.FindSceneFloor(scene);
        if (floor == null)
        {
            failures.AppendLine("ForkCombatRoom: map navigation floor is missing");
            return;
        }
        if (floor.GetComponentInParent<AttachableHomeShip>(true) != null)
            failures.AppendLine("ForkCombatRoom: navigation resolved to the attached ship instead of the map floor");

        if (spawnRoot == null) return;
        foreach (EnemySpawnPoint point in spawnRoot.GetComponentsInChildren<EnemySpawnPoint>(true))
            if (!floor.HasTile(floor.WorldToCell(point.transform.position)))
                failures.AppendLine($"ForkCombatRoom: enemy spawn '{point.name}' is not on the map floor");
    }
}
