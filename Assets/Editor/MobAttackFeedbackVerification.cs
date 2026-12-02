using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Batchmode asset gate for kanban t_87ffd067, run as
//   Unity -batchmode -nographics -quit -projectPath <iso> -executeMethod MobAttackFeedbackVerification.CheckAssets
// MOB_FEEDBACK_ASSETS_PASS confirms that contact attackers have feedback wired in the scenes
// and that the original melee prefabs retain their stats.
public static class MobAttackFeedbackVerification
{
    public static void CheckAssets()
    {
        var failures = new System.Text.StringBuilder();

        // ---- 1. every prefab the random combat-room generator can choose
        var hugger = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Mobs/FleshHugger.prefab");
        if (hugger == null) failures.AppendLine("Hugger prefab missing");
        else VerifyMob(hugger, "FleshHugger.prefab", 50, failures);
        var golem = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Mobs/FleshGolem.prefab");
        if (golem == null) failures.AppendLine("Golem prefab missing");
        else VerifyMob(golem, "FleshGolem.prefab", 300, failures);

        // ---- 2. both authored and randomly spawned contact attackers need feedback.
        int mobsChecked = 0;
        foreach (var scenePath in new[]
        {
            "Assets/Scenes/LargeBattleArena.unity", "Assets/Scenes/LargeExploreArena.unity",
            "Assets/Scenes/DebugArena.unity", "Assets/Scenes/SampleScene.unity"
        })
        {
            var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            if (!scene.IsValid()) { failures.AppendLine("could not open " + scenePath); continue; }
            foreach (var root in scene.GetRootGameObjects())
            foreach (var mob in root.GetComponentsInChildren<MobContactDamage>(true))
            {
                mobsChecked++;
                if (mob.GetComponentInChildren<MobAttackFeedback>(true) == null)
                    failures.AppendLine($"{scenePath}: mob '{mob.name}' has contact damage but no MobAttackFeedback");
            }

            var generators = new System.Collections.Generic.List<CombatRoomGenerator>();
            foreach (var root in scene.GetRootGameObjects())
                generators.AddRange(root.GetComponentsInChildren<CombatRoomGenerator>(true));
            bool generatedRoom = scenePath != "Assets/Scenes/SampleScene.unity";
            if (generatedRoom && generators.Count != 1)
                failures.AppendLine($"{scenePath}: expected one CombatRoomGenerator, found {generators.Count}");
            foreach (var generator in generators)
            {
                var serialized = new SerializedObject(generator);
                var prefabs = serialized.FindProperty("enemyPrefabs");
                if (prefabs == null || prefabs.arraySize == 0)
                {
                    failures.AppendLine($"{scenePath}: generator has no enemy prefabs");
                    continue;
                }
                for (int i = 0; i < prefabs.arraySize; i++)
                {
                    var prefab = prefabs.GetArrayElementAtIndex(i).objectReferenceValue as GameObject;
                    if (prefab == null)
                        failures.AppendLine($"{scenePath}: generator enemy prefab {i} is empty");
                    else if (prefab.GetComponent<MobContactDamage>() != null &&
                        prefab.GetComponent<MobAttackFeedback>() == null)
                        failures.AppendLine($"{scenePath}: generated prefab '{prefab.name}' has no MobAttackFeedback");
                }
                var spawnRoot = serialized.FindProperty("spawnPointRoot")?.objectReferenceValue as Transform;
                if (spawnRoot == null || spawnRoot.GetComponentsInChildren<EnemySpawnPoint>(true).Length == 0)
                    failures.AppendLine($"{scenePath}: generator has no enemy spawn points");
            }
            EditorSceneManager.CloseScene(scene, true);
        }

        // ---- 3. the generic damage path every mob still goes through
        var contact = AssetDatabase.LoadAssetAtPath<MonoScript>("Assets/Scripts/Actors/MobContactDamage.cs");
        if (contact == null) failures.AppendLine("MobContactDamage.cs missing");

        if (failures.Length > 0)
            throw new System.Exception("MOB_FEEDBACK_ASSETS_RED:\n" + failures);
        Debug.Log($"MOB_FEEDBACK_ASSETS_PASS (both generated prefabs + {mobsChecked} remaining scene-wired mobs)");
    }

    static void VerifyMob(GameObject mob, string label, int expectedMaxHP, System.Text.StringBuilder failures)
    {
        var contact = mob.GetComponent<MobContactDamage>();
        var feedback = mob.GetComponent<MobAttackFeedback>();
        if (contact == null) { failures.AppendLine($"{label}: no MobContactDamage"); return; }
        if (feedback == null) { failures.AppendLine($"{label}: no MobAttackFeedback"); return; }

        // Stats must be untouched by this card.
        if (contact.Damage != 10) failures.AppendLine($"{label}: damage changed to {contact.Damage}");
        if (!Mathf.Approximately(contact.Interval, 1f)) failures.AppendLine($"{label}: interval changed to {contact.Interval}");
        var contactSerialized = new SerializedObject(contact);
        if (contactSerialized.FindProperty("onPlayerDamaged")?.objectReferenceValue == null)
            failures.AppendLine($"{label}: OnPlayerDamaged event is not assigned");
        var health = mob.GetComponent<Health>();
        if (health == null || health.MaxHP != expectedMaxHP)
            failures.AppendLine($"{label}: expected Health with {expectedMaxHP} max HP");
        var death = mob.GetComponent<MobDeath>();
        if (death == null || new SerializedObject(death).FindProperty("mobDeadSprite")?.objectReferenceValue == null)
            failures.AppendLine($"{label}: death component or corpse sprite missing");
        var movement = mob.GetComponent<MobMovement>();
        if (movement == null) failures.AppendLine($"{label}: no MobMovement (pathing)");

        // The animation must find a sprite child to move. SpriteRoot is captured in Awake, which does not
        // run for a persistent asset, so the gate inspects the hierarchy the component will capture.
        if (mob.GetComponentInChildren<SpriteRenderer>(true) == null)
            failures.AppendLine($"{label}: no SpriteRenderer for MobAttackFeedback to animate");

        // Audio comes from the existing Frontier melee clips, already attributed in ATTRIBUTION.txt.
        var serialized = new SerializedObject(feedback);
        var swing = serialized.FindProperty("swingClip")?.objectReferenceValue as AudioClip;
        var impacts = serialized.FindProperty("impactClips");
        if (swing == null) failures.AppendLine($"{label}: no swing clip assigned");
        if (impacts == null || impacts.arraySize != 3)
            failures.AppendLine($"{label}: impact clip set is not the three MetalThud clips");
        else
            for (int i = 0; i < impacts.arraySize; i++)
                if (impacts.GetArrayElementAtIndex(i).objectReferenceValue == null)
                    failures.AppendLine($"{label}: impact clip {i} is empty");

        Debug.Log($"MOB_ASSET_OK {label}: damage={contact.Damage} interval={contact.Interval} " +
            $"hp={health?.MaxHP} speed={movement?.moveSpeed} swing={(swing != null)} impacts={impacts?.arraySize}");
    }
}
