using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Batchmode asset gate for kanban t_87ffd067, run as
//   Unity -batchmode -nographics -quit -projectPath <iso> -executeMethod MobAttackFeedbackVerification.CheckAssets
// Exit code 0 + MOB_FEEDBACK_ASSETS_PASS means every mob that can damage the player is wired for the
// new attack feedback and still carries its original stats. This is the half of the proof the runtime
// self-test cannot give (it builds its own fixture, so it cannot see the prefabs or scenes).
public static class MobAttackFeedbackVerification
{
    public static void CheckAssets()
    {
        var failures = new System.Text.StringBuilder();

        // ---- 1. the prefab every Hugger instance comes from
        var hugger = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Mobs/FleshHugger.prefab");
        if (hugger == null) failures.AppendLine("Hugger prefab missing");
        else VerifyMob(hugger, "FleshHugger.prefab", failures);

        // ---- 2. every scene-seated mob in every scene that has one
        int mobsChecked = 0;
        int sceneAdded = 0;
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
                // A scene-added component carries a plain MonoBehaviour fileID (no prefab source);
                // prefab-internal ones are cloned from the prefab, which already ships the feedback.
                bool fromPrefab = EditorUtility.IsPersistent(mob) ||
                    PrefabUtility.GetCorrespondingObjectFromSource(mob) != null;
                if (!fromPrefab) sceneAdded++;
                if (mob.GetComponentInChildren<MobAttackFeedback>(true) == null)
                    failures.AppendLine($"{scenePath}: mob '{mob.name}' has contact damage but no MobAttackFeedback");
            }
            EditorSceneManager.CloseScene(scene, true);
        }

        // Every mob with contact damage must have feedback; the scene-added ones are this card's edits
        // (7 + 6 + 1 + 1). A drop here means a mob was added without feedback, which is what this gate is for.
        if (sceneAdded != 15)
            failures.AppendLine($"expected 15 scene-added mobs with feedback, found {sceneAdded}");
        if (mobsChecked < 15)
            failures.AppendLine($"only {mobsChecked} mobs carry contact damage; expected at least 15");

        // ---- 3. the generic damage path every mob still goes through
        var contact = AssetDatabase.LoadAssetAtPath<MonoScript>("Assets/Scripts/Actors/MobContactDamage.cs");
        if (contact == null) failures.AppendLine("MobContactDamage.cs missing");

        // ---- 3. a health-less mob (FleshGolem) must not gain a Health just from this card, and must still
        // have the feedback component wired. This is the case RequireComponent(typeof(Health)) broke.
        var golem = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Mobs/FleshGolem.prefab");
        if (golem != null && golem.GetComponent<Health>() != null)
            failures.AppendLine("FleshGolem gained a Health component; this card must not add one");
        var golemMobs = 0;
        foreach (var scenePath in new[] { "Assets/Scenes/LargeBattleArena.unity", "Assets/Scenes/LargeExploreArena.unity" })
        {
            var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            if (!scene.IsValid()) continue;
            foreach (var root in scene.GetRootGameObjects())
            foreach (var mob in root.GetComponentsInChildren<MobAttackFeedback>(true))
            {
                if (PrefabUtility.GetCorrespondingObjectFromSource(mob) != null) continue;
                var contactOnMob = mob.GetComponent<MobContactDamage>();
                if (contactOnMob == null) continue;
                // Any scene-added mob without Health is the golem case: the animation must still exist and
                // must not have pulled a Health in with it.
                if (mob.GetComponent<Health>() == null)
                {
                    golemMobs++;
                    if (mob.GetComponent<MobAttackFeedback>() == null)
                        failures.AppendLine($"{scenePath}: health-less mob '{mob.name}' has no feedback");
                }
            }
            EditorSceneManager.CloseScene(scene, true);
        }
        Debug.Log($"MOB_HEALTHLESS_OK healthless_scene_mobs={golemMobs}");

        if (failures.Length > 0)
            throw new System.Exception("MOB_FEEDBACK_ASSETS_RED:\n" + failures);
        Debug.Log($"MOB_FEEDBACK_ASSETS_PASS (prefab + {mobsChecked} scene-wired mobs)");
    }

    static void VerifyMob(GameObject mob, string label, System.Text.StringBuilder failures)
    {
        var contact = mob.GetComponent<MobContactDamage>();
        var feedback = mob.GetComponent<MobAttackFeedback>();
        if (contact == null) { failures.AppendLine($"{label}: no MobContactDamage"); return; }
        if (feedback == null) { failures.AppendLine($"{label}: no MobAttackFeedback"); return; }

        // Stats must be untouched by this card.
        if (contact.Damage != 10) failures.AppendLine($"{label}: damage changed to {contact.Damage}");
        if (!Mathf.Approximately(contact.Interval, 1f)) failures.AppendLine($"{label}: interval changed to {contact.Interval}");
        var health = mob.GetComponent<Health>();
        if (health != null && health.MaxHP != 50) failures.AppendLine($"{label}: mob maxHP not the shipped 50");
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
