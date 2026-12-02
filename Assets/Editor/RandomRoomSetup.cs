using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class RandomRoomSetup
{
    const string ConfigPath = "Assets/Resources/RoomGenerationConfig.asset";
    const string HuggerPath = "Assets/Prefabs/Mobs/FleshHugger.prefab";
    const string GolemPath = "Assets/Prefabs/Mobs/FleshGolem.prefab";
    const string ShellbackPath = "Assets/Prefabs/Mobs/Shellback.prefab";
    const string BroodTenderPath = "Assets/Prefabs/Mobs/BroodTender.prefab";
    const string XenoSpitterPath = "Assets/Prefabs/Mobs/XenoSpitter.prefab";
    const string DamageEventPath = "Assets/Data/Events/OnPlayerDamaged.asset";
    const string SwingClipPath = "Assets/Audio/SS14/Melee/punchmiss.ogg";
    static readonly string[] ImpactClipPaths =
    {
        "Assets/Audio/SS14/Melee/metal_thud1.ogg",
        "Assets/Audio/SS14/Melee/metal_thud2.ogg",
        "Assets/Audio/SS14/Melee/metal_thud3.ogg"
    };

    static readonly string[] RoomScenePaths =
    {
        "Assets/Scenes/DebugArena.unity",
        "Assets/Scenes/LargeExploreArena.unity",
        "Assets/Scenes/LargeBattleArena.unity",
        "Assets/Scenes/ForkCombatRoom.unity",
        "Assets/Scenes/MediumExploreRoom.unity"
    };

    static readonly int[] RoomBaseEnemyCounts = { 2, 6, 10, 10, 7 };
    static readonly int[] RoomEnemyGrowthRates = { 1, 2, 2, 5, 2 };
    static readonly int[] RoomMaximumEnemyCounts = { 8, 18, 14, 26, 18 };

    static readonly Vector3[] DebugArenaPoints =
    {
        new(-5f, 3f), new(-2f, 3f), new(1f, 3f), new(4f, 3f),
        new(-5f, -3f), new(-2f, -3f), new(1f, -3f), new(4f, -3f)
    };

    [MenuItem("Tools/Wreckbound/Configure Random Rooms")]
    public static void ConfigureRandomRooms()
    {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        string originalScenePath = SceneManager.GetActiveScene().path;
        RoomGenerationConfig config = LoadOrCreateConfig();
        ConfigureGolemPrefab();
        ConfigureHomeShip(config);
        foreach (string scenePath in RoomScenePaths)
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) != null)
                ConfigureCombatRoom(scenePath, config);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        if (!string.IsNullOrEmpty(originalScenePath))
            EditorSceneManager.OpenScene(originalScenePath, OpenSceneMode.Single);

        Debug.Log("Random rooms configured. Edit RoomGenerationConfig and each scene's SpawnPoints children to customize the system.");
    }

    static RoomGenerationConfig LoadOrCreateConfig()
    {
        RoomGenerationConfig config = AssetDatabase.LoadAssetAtPath<RoomGenerationConfig>(ConfigPath);
        bool created = config == null;
        if (created)
        {
            config = ScriptableObject.CreateInstance<RoomGenerationConfig>();
            AssetDatabase.CreateAsset(config, ConfigPath);
        }

        var serialized = new SerializedObject(config);
        SerializedProperty rooms = serialized.FindProperty("rooms");
        for (int i = 0; i < RoomScenePaths.Length; i++)
        {
            string sceneName = System.IO.Path.GetFileNameWithoutExtension(RoomScenePaths[i]);
            SerializedProperty room = null;
            for (int roomIndex = 0; roomIndex < rooms.arraySize; roomIndex++)
            {
                SerializedProperty candidate = rooms.GetArrayElementAtIndex(roomIndex);
                if (candidate.FindPropertyRelative("sceneName").stringValue == sceneName)
                {
                    room = candidate;
                    break;
                }
            }

            // Existing entries are player-authored tuning and must not be overwritten on reruns.
            if (room != null) continue;
            rooms.InsertArrayElementAtIndex(rooms.arraySize);
            room = rooms.GetArrayElementAtIndex(rooms.arraySize - 1);
            room.FindPropertyRelative("sceneName").stringValue = sceneName;
            room.FindPropertyRelative("enabled").boolValue = true;
            room.FindPropertyRelative("baseEnemyCount").intValue = RoomBaseEnemyCounts[i];
            room.FindPropertyRelative("enemiesAddedPerDifficulty").intValue = RoomEnemyGrowthRates[i];
            room.FindPropertyRelative("maximumEnemyCount").intValue = RoomMaximumEnemyCounts[i];
        }
        if (created)
        {
            serialized.FindProperty("avoidImmediateRepeat").boolValue = true;
            serialized.FindProperty("baseEnemyCount").intValue = 2;
            serialized.FindProperty("enemiesAddedPerVisitedRoom").intValue = 1;
            serialized.FindProperty("maximumEnemyCount").intValue = 8;
        }
        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(config);
        return config;
    }

    static void ConfigureHomeShip(RoomGenerationConfig config)
    {
        Scene scene = EditorSceneManager.OpenScene("Assets/Scenes/HomeShip.unity", OpenSceneMode.Single);
        ScenePortal portal = Object.FindObjectsByType<ScenePortal>(FindObjectsInactive.Include)
            .FirstOrDefault(item => item.gameObject.scene == scene);
        if (portal == null)
        {
            Debug.LogError("HomeShip has no ScenePortal to configure.");
            return;
        }

        var serialized = new SerializedObject(portal);
        serialized.FindProperty("randomDestinations").arraySize = 0;
        serialized.FindProperty("randomRoomConfig").objectReferenceValue = config;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(portal);
        EditorSceneManager.SaveScene(scene);
    }

    static void ConfigureCombatRoom(string scenePath, RoomGenerationConfig config)
    {
        Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        CombatRoomGenerator generator = Object.FindObjectsByType<CombatRoomGenerator>(FindObjectsInactive.Include)
            .FirstOrDefault(item => item.gameObject.scene == scene);

        GameObject player = Object.FindObjectsByType<PlayerMovement>(FindObjectsInactive.Include)
            .FirstOrDefault(item => item.gameObject.scene == scene)?.gameObject;
        GameObject enemies = FindRoot(scene, "Enemies") ?? new GameObject("Enemies");
        if (enemies.scene != scene) SceneManager.MoveGameObjectToScene(enemies, scene);

        if (generator == null)
        {
            List<Vector3> authoredEnemyPositions = Object
                .FindObjectsByType<MobMovement>(FindObjectsInactive.Include)
                .Where(item => item.gameObject.scene == scene)
                .Select(item => item.transform.position)
                .Distinct()
                .ToList();

            RemoveOldEnemySystem(scene);

            GameObject roomRoot = new("Combat Room Generator");
            SceneManager.MoveGameObjectToScene(roomRoot, scene);
            generator = roomRoot.AddComponent<CombatRoomGenerator>();

            GameObject pointRoot = new("SpawnPoints");
            pointRoot.transform.SetParent(roomRoot.transform, false);
            IReadOnlyList<Vector3> positions = scene.name == "DebugArena" ? DebugArenaPoints : authoredEnemyPositions;
            for (int i = 0; i < positions.Count; i++)
            {
                GameObject point = new($"EnemySpawnPoint {i + 1:00}");
                point.transform.SetParent(pointRoot.transform, false);
                point.transform.position = positions[i];
                point.AddComponent<EnemySpawnPoint>();
            }
        }

        Transform spawnPointRoot = generator.transform.Find("SpawnPoints");
        var prefabs = new[] { HuggerPath, GolemPath, ShellbackPath, BroodTenderPath, XenoSpitterPath }
            .Select(path => AssetDatabase.LoadAssetAtPath<GameObject>(path));
        generator.Configure(config, player, spawnPointRoot, enemies.transform, prefabs,
            new[] { 13f, 12f, 25f, 25f, 25f });
        EditorUtility.SetDirty(generator);
        EditorSceneManager.SaveScene(scene);
    }

    static void RemoveOldEnemySystem(Scene scene)
    {
        var rootsToRemove = new HashSet<GameObject>();
        foreach (MobMovement movement in Object.FindObjectsByType<MobMovement>(FindObjectsInactive.Include))
        {
            if (movement.gameObject.scene != scene) continue;
            GameObject root = PrefabUtility.GetOutermostPrefabInstanceRoot(movement.gameObject);
            rootsToRemove.Add(root != null ? root : movement.gameObject);
        }

        foreach (MobSpawner spawner in Object.FindObjectsByType<MobSpawner>(FindObjectsInactive.Include))
        {
            if (spawner.gameObject.scene == scene) rootsToRemove.Add(spawner.gameObject);
        }

        foreach (GameObject root in rootsToRemove)
            Object.DestroyImmediate(root);
    }

    static void ConfigureGolemPrefab()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(GolemPath);
        try
        {
            MobContactDamage damage = root.GetComponent<MobContactDamage>();
            if (damage == null) damage = root.AddComponent<MobContactDamage>();
            var serialized = new SerializedObject(damage);
            serialized.FindProperty("damage").intValue = 10;
            serialized.FindProperty("interval").floatValue = 1f;
            serialized.FindProperty("onPlayerDamaged").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<IntGameEvent>(DamageEventPath);
            serialized.ApplyModifiedPropertiesWithoutUndo();

            // Main originally added this feedback to each authored Golem instance. Random room
            // generation replaces those instances, so keep the behavior on the prefab instead.
            MobAttackFeedback feedback = root.GetComponent<MobAttackFeedback>();
            if (feedback == null) feedback = root.AddComponent<MobAttackFeedback>();
            var feedbackSerialized = new SerializedObject(feedback);
            feedbackSerialized.FindProperty("windupDuration").floatValue = 0.22f;
            feedbackSerialized.FindProperty("windupPullBack").floatValue = 0.09f;
            feedbackSerialized.FindProperty("windupStretch").floatValue = 1.1f;
            feedbackSerialized.FindProperty("lungeDistance").floatValue = 0.3f;
            feedbackSerialized.FindProperty("lungeLegDuration").floatValue = 0.1f;
            feedbackSerialized.FindProperty("swingClip").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<AudioClip>(SwingClipPath);
            SerializedProperty impactClips = feedbackSerialized.FindProperty("impactClips");
            impactClips.arraySize = ImpactClipPaths.Length;
            for (int i = 0; i < ImpactClipPaths.Length; i++)
                impactClips.GetArrayElementAtIndex(i).objectReferenceValue =
                    AssetDatabase.LoadAssetAtPath<AudioClip>(ImpactClipPaths[i]);
            feedbackSerialized.FindProperty("swingVolume").floatValue = 0.45f;
            feedbackSerialized.FindProperty("impactVolume").floatValue = 0.8f;
            feedbackSerialized.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(root, GolemPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    static GameObject FindRoot(Scene scene, string name)
    {
        return scene.GetRootGameObjects().FirstOrDefault(root => root.name == name);
    }
}
