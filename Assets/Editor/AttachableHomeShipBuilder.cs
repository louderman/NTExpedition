using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

public static class AttachableHomeShipBuilder
{
    const string SourceScene = "Assets/Scenes/HomeShip.unity";
    const string PrefabPath = "Assets/Prefabs/Environment/AttachableHomeShip.prefab";
    const string TemplateScenePath = "Assets/Scenes/AttachableHomeShipTemplate.unity";

    [MenuItem("Tools/Wreckbound/Build Attachable Home Ship")]
    public static void Build()
    {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        Scene sourceScene = EditorSceneManager.OpenScene(SourceScene, OpenSceneMode.Single);
        GameObject sourceGrid = sourceScene.GetRootGameObjects().FirstOrDefault(root => root.name == "Grid");
        if (sourceGrid == null) throw new InvalidOperationException("HomeShip has no root named Grid.");

        GameObject wrapper = new("Attachable Home Ship");
        SceneManager.MoveGameObjectToScene(wrapper, sourceScene);
        CloneUnder(sourceGrid, wrapper.transform);

        // Some ship fixtures may be authored as separate roots. Include only ship-specific roots, never scene
        // managers, loose player equipment, cameras, UI, or the player itself.
        foreach (GameObject root in sourceScene.GetRootGameObjects())
        {
            if (root == sourceGrid || root == wrapper) continue;
            bool shipFixture = root.GetComponentInChildren<StorageCrate>(true) != null ||
                               root.GetComponentInChildren<ScenePortal>(true) != null ||
                               root.GetComponentInChildren<ProximityAirlock>(true) != null;
            if (shipFixture && !ContainsForbiddenComponent(root)) CloneUnder(root, wrapper.transform);
        }

        wrapper.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        wrapper.transform.localScale = Vector3.one;
        wrapper.AddComponent<AttachableHomeShip>();
        StripForbiddenObjects(wrapper);
        StripEmptyTilemaps(wrapper);
        ConfigurePortals(wrapper);

        if (wrapper.GetComponentInChildren<ScenePortal>(true) == null)
            throw new InvalidOperationException("Extracted ship has no ScenePortal console.");
        if (wrapper.GetComponentInChildren<StorageCrate>(true) == null)
            throw new InvalidOperationException("Extracted ship has no StorageCrate.");

        PrefabUtility.SaveAsPrefabAsset(wrapper, PrefabPath);
        UnityEngine.Object.DestroyImmediate(wrapper);

        Scene template = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        PrefabUtility.InstantiatePrefab(prefab, template);
        EditorSceneManager.SaveScene(template, TemplateScenePath);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Debug.Log("ATTACHABLE_SHIP_BUILD_PASS prefab + template scene created without player/camera/AI objects");
    }

    [MenuItem("Tools/Wreckbound/Verify Attachable Home Ship")]
    public static void Verify()
    {
        var failures = new System.Text.StringBuilder();
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (prefab == null) failures.AppendLine("AttachableHomeShip prefab is missing");
        else
        {
            if (ContainsForbiddenComponent(prefab)) failures.AppendLine("prefab contains a player/camera/input/UI/enemy component");
            if (prefab.GetComponent<AttachableHomeShip>() == null) failures.AppendLine("prefab marker is missing");
            if (prefab.GetComponentInChildren<StorageCrate>(true) == null) failures.AppendLine("ship storage crate is missing");
            if (prefab.GetComponentInChildren<ProximityAirlock>(true) == null) failures.AppendLine("ship airlocks are missing");
            if (prefab.GetComponentsInChildren<Tilemap>(true).Any())
                failures.AppendLine("prefab still contains an empty floor/wall tilemap");
            ScenePortal[] portals = prefab.GetComponentsInChildren<ScenePortal>(true);
            if (portals.Length == 0) failures.AppendLine("ship travel console is missing");
            foreach (ScenePortal portal in portals) VerifyPortal(portal, failures);
        }

        SceneAsset sceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(TemplateScenePath);
        if (sceneAsset == null) failures.AppendLine("template scene is missing");
        else
        {
            Scene scene = EditorSceneManager.OpenScene(TemplateScenePath, OpenSceneMode.Single);
            if (scene.GetRootGameObjects().Count(root => root.GetComponent<AttachableHomeShip>() != null) != 1)
                failures.AppendLine("template scene must contain exactly one attachable ship root");
            if (UnityEngine.Object.FindObjectsByType<PlayerMovement>(FindObjectsInactive.Include).Any(item => item.gameObject.scene == scene))
                failures.AppendLine("template scene contains PlayerMovement");
            if (UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsInactive.Include).Any(item => item.gameObject.scene == scene))
                failures.AppendLine("template scene contains a Camera");
            if (UnityEngine.Object.FindObjectsByType<MobMovement>(FindObjectsInactive.Include).Any(item => item.gameObject.scene == scene))
                failures.AppendLine("template scene contains enemy AI");
        }

        if (failures.Length > 0) throw new InvalidOperationException("ATTACHABLE_SHIP_RED:\n" + failures);
        Debug.Log("ATTACHABLE_SHIP_VERIFIED portal, storage, and airlocks retained; player, camera, input, UI, and enemy AI absent");
    }

    static void CloneUnder(GameObject source, Transform parent)
    {
        GameObject clone = UnityEngine.Object.Instantiate(source);
        clone.name = source.name;
        clone.transform.SetParent(parent, true);
    }

    static void ConfigurePortals(GameObject root)
    {
        foreach (ScenePortal portal in root.GetComponentsInChildren<ScenePortal>(true))
        {
            var serialized = new SerializedObject(portal);
            // Keep the HomeShip console's destination and RoomGenerationConfig so this copy follows
            // exactly the same random-room rules. Only scene-object references must be cleared.
            serialized.FindProperty("enterToTravel").boolValue = false;
            serialized.FindProperty("player").objectReferenceValue = null;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    static void VerifyPortal(ScenePortal portal, System.Text.StringBuilder failures)
    {
        var serialized = new SerializedObject(portal);
        if (serialized.FindProperty("randomRoomConfig").objectReferenceValue == null)
            failures.AppendLine("portal is missing the HomeShip random-room config");
        if (serialized.FindProperty("player").objectReferenceValue != null)
            failures.AppendLine("portal has an authored player reference");
    }

    static void StripForbiddenObjects(GameObject root)
    {
        var remove = new HashSet<GameObject>();
        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
            if (child != root.transform && ContainsForbiddenComponent(child.gameObject)) remove.Add(child.gameObject);
        foreach (GameObject item in remove.OrderByDescending(item => Depth(item.transform)))
            if (item != null) UnityEngine.Object.DestroyImmediate(item);
    }

    static void StripEmptyTilemaps(GameObject root)
    {
        // HomeShip retains empty authoring placeholders named "floor" and "wall". They contain no
        // tiles or ship art, but copying them into an expedition scene creates a second Floor-layer
        // tilemap and can hijack AI/loot navigation. Never include empty tilemaps in the reusable ship.
        foreach (Tilemap tilemap in root.GetComponentsInChildren<Tilemap>(true))
        {
            if (tilemap == null || tilemap.GetUsedTilesCount() > 0) continue;
            UnityEngine.Object.DestroyImmediate(tilemap.gameObject);
        }
    }

    static int Depth(Transform transform)
    {
        int depth = 0;
        while (transform.parent != null) { depth++; transform = transform.parent; }
        return depth;
    }

    static bool ContainsForbiddenComponent(GameObject root) =>
        root.GetComponentInChildren<PlayerMovement>(true) != null ||
        root.GetComponentInChildren<ExpeditionerStateController>(true) != null ||
        root.GetComponentInChildren<HandSystem>(true) != null ||
        root.GetComponentInChildren<ItemDragSystem>(true) != null ||
        root.GetComponentInChildren<WeaponController>(true) != null ||
        root.GetComponentInChildren<PlayerInput>(true) != null ||
        root.GetComponentInChildren<Camera>(true) != null ||
        root.GetComponentInChildren<AudioListener>(true) != null ||
        root.GetComponentInChildren<Canvas>(true) != null ||
        root.GetComponentInChildren<EventSystem>(true) != null ||
        root.GetComponentInChildren<ExpeditionFlow>(true) != null ||
        root.GetComponentInChildren<MobMovement>(true) != null;
}
