using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class LootSpawnPointEditor
{
    const string PrefabPath = "Assets/Prefabs/World/LootSpawnPoint.prefab";
    const string RootName = "[Loot Spawn Points]";

    static readonly LootCategory[] AllCategories =
        { LootCategory.Food, LootCategory.Water, LootCategory.Junk, LootCategory.Weapon };

    [MenuItem("GameObject/NTExpedition/Loot Spawn Point", false, 20)]
    static void CreateMarker(MenuCommand command)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        GameObject marker = prefab != null
            ? (GameObject)PrefabUtility.InstantiatePrefab(prefab)
            : new GameObject("Loot Spawn Point", typeof(LootSpawnPoint));

        Undo.RegisterCreatedObjectUndo(marker, "Create loot spawn point");
        var parent = ResolveParent(command.context as GameObject);
        Undo.SetTransformParent(marker.transform, parent, "Parent loot spawn point");

        Vector3 position = SceneView.lastActiveSceneView != null
            ? SceneView.lastActiveSceneView.pivot
            : Vector3.zero;
        position.z = 0f;
        marker.transform.position = position;
        Selection.activeGameObject = marker;
        EditorGUIUtility.PingObject(marker);
    }

    [MenuItem("Tools/NTExpedition/Loot/Convert Active Scene Layout To Markers")]
    static void ConvertActiveScene()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid() || string.IsNullOrEmpty(scene.path))
        {
            EditorUtility.DisplayDialog("Loot markers", "Save the scene before converting its loot layout.", "OK");
            return;
        }

        var existing = FindSceneMarkers(scene);
        if (existing.Length > 0)
        {
            EditorUtility.DisplayDialog("Loot markers",
                scene.name + " already has " + existing.Length + " scene marker(s). No changes were made.", "OK");
            return;
        }

        var layout = Resources.Load<LootLayout>("Loot/LootLayout_" + scene.name);
        if (layout == null || layout.Points.Length == 0)
        {
            EditorUtility.DisplayDialog("Loot markers", "No saved loot layout exists for " + scene.name + ".", "OK");
            return;
        }

        var root = new GameObject(RootName);
        Undo.RegisterCreatedObjectUndo(root, "Convert loot layout to markers");
        SceneManager.MoveGameObjectToScene(root, scene);

        var specs = layout.Points;
        for (int i = 0; i < specs.Length; i++)
        {
            var spec = specs[i];
            string note = string.IsNullOrWhiteSpace(spec.note) ? "Point " + (i + 1) : spec.note;
            var marker = new GameObject("Loot Spawn Point - " + note, typeof(LootSpawnPoint));
            Undo.RegisterCreatedObjectUndo(marker, "Create loot spawn point");
            Undo.SetTransformParent(marker.transform, root.transform, "Parent loot spawn point");
            marker.transform.position = new Vector3(spec.position.x, spec.position.y, 0f);
            marker.GetComponent<LootSpawnPoint>().Configure(note,
                spec.poolOverride != null ? spec.poolOverride : layout.DefaultPool,
                spec.minRolls, spec.maxRolls, spec.spawnChance,
                spec.guaranteedCoverage ? AllCategories : Array.Empty<LootCategory>());
        }

        EditorSceneManager.MarkSceneDirty(scene);
        Selection.activeGameObject = root;
        EditorUtility.DisplayDialog("Loot markers",
            "Converted " + specs.Length + " loot locations in " + scene.name +
            ". Save the scene to keep them. The old asset remains as a fallback but will not spawn while markers exist.",
            "OK");
    }

    static Transform ResolveParent(GameObject context)
    {
        if (context != null)
        {
            var scene = context.scene;
            if (scene.IsValid())
            {
                var existing = FindRoot(scene);
                if (existing != null) return existing;
            }
        }

        Scene active = SceneManager.GetActiveScene();
        var root = FindRoot(active);
        if (root != null) return root;

        var created = new GameObject(RootName);
        Undo.RegisterCreatedObjectUndo(created, "Create loot spawn point root");
        if (active.IsValid()) SceneManager.MoveGameObjectToScene(created, active);
        return created.transform;
    }

    static Transform FindRoot(Scene scene)
    {
        if (!scene.IsValid()) return null;
        foreach (var root in scene.GetRootGameObjects())
            if (root != null && root.name == RootName) return root.transform;
        return null;
    }

    static LootSpawnPoint[] FindSceneMarkers(Scene scene)
    {
        if (!scene.IsValid()) return Array.Empty<LootSpawnPoint>();
        foreach (var root in scene.GetRootGameObjects())
        {
            if (root == null) continue;
            var points = root.GetComponentsInChildren<LootSpawnPoint>(true);
            if (points.Length > 0) return points;
        }
        return Array.Empty<LootSpawnPoint>();
    }
}
