using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class EnemyBehaviorSetup
{
    const string SpitTexturePath = "Assets/Sprites/SS14/XenoSpitter/xeno_toxic.png";
    const string SpitClipPath = "Assets/Audio/SS14/Enemies/alien_spitacid.ogg";
    const string ClawClipPath = "Assets/Audio/SS14/Enemies/alien_claw_flesh1.ogg";
    const string HissClipPath = "Assets/Audio/SS14/Enemies/snake_hiss.ogg";
    const string SlashClipPath = "Assets/Audio/SS14/Enemies/slash.ogg";
    const string HealClipPath = "Assets/Audio/SS14/Enemies/staff_healing.ogg";
    const string BiteClipPath = "Assets/Audio/SS14/Enemies/bite.ogg";
    const string ThudClipPath = "Assets/Audio/SS14/Melee/metal_thud1.ogg";
    const string OnPlayerDamagedPath = "Assets/ScriptableObjects/Events/OnPlayerDamaged.asset";

    public static void ConfigureEnemyAssets()
    {
        // 1. Configure xeno_toxic spit sprite matching PKA projectile conventions.
        AssetDatabase.ImportAsset(SpitTexturePath, ImportAssetOptions.ForceUpdate);
        var importer = (TextureImporter)AssetImporter.GetAtPath(SpitTexturePath);
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.spritePixelsPerUnit = 32f;
        importer.filterMode = FilterMode.Point;
        importer.mipmapEnabled = false;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();

        var spitSprite = AssetDatabase.LoadAssetAtPath<Sprite>(SpitTexturePath);
        if (spitSprite == null) throw new System.Exception("Failed to load xeno_toxic sprite");

        // 2. Load imported audio clips & shared player damage event.
        var spitClip = LoadClip(SpitClipPath);
        var clawClip = LoadClip(ClawClipPath);
        var hissClip = LoadClip(HissClipPath);
        var slashClip = LoadClip(SlashClipPath);
        var healClip = LoadClip(HealClipPath);
        var biteClip = LoadClip(BiteClipPath);
        var thudClip = LoadClip(ThudClipPath);
        var damageEvent = FindOnPlayerDamagedEvent();

        // 3. Wire XenoSpitter prefab.
        EditPrefab("Assets/Prefabs/Mobs/XenoSpitter.prefab", root =>
        {
            SetMass(root, 12f);
            var ranged = root.GetComponent<MobRangedAttack>();
            var so = new SerializedObject(ranged);
            so.FindProperty("projectileSprite").objectReferenceValue = spitSprite;
            so.FindProperty("fireClip").objectReferenceValue = spitClip;
            so.ApplyModifiedPropertiesWithoutUndo();
        });

        // 4. Wire Shellback prefab.
        EditPrefab("Assets/Prefabs/Mobs/Shellback.prefab", root =>
        {
            SetMass(root, 18f);
            var shell = root.GetComponent<MobShellback>();
            var so = new SerializedObject(shell);
            so.FindProperty("chargeWarningClip").objectReferenceValue = hissClip;
            so.FindProperty("chargeLaunchClip").objectReferenceValue = slashClip;
            so.FindProperty("impactClip").objectReferenceValue = clawClip;
            so.FindProperty("armorBlockClip").objectReferenceValue = thudClip;
            so.ApplyModifiedPropertiesWithoutUndo();
        });

        // 5. Wire BroodTender prefab.
        EditPrefab("Assets/Prefabs/Mobs/BroodTender.prefab", root =>
        {
            SetMass(root, 10f);
            var tender = root.GetComponent<MobBroodTender>();
            var so = new SerializedObject(tender);
            so.FindProperty("onPlayerDamaged").objectReferenceValue = damageEvent;
            so.FindProperty("healClip").objectReferenceValue = healClip;
            so.FindProperty("attackClip").objectReferenceValue = biteClip;
            so.ApplyModifiedPropertiesWithoutUndo();
        });

        // 6. Wire FleshHugger & FleshGolem masses + Golem ally-throw clip.
        EditPrefab("Assets/Prefabs/Mobs/FleshHugger.prefab", root => SetMass(root, 12f));
        EditPrefab("Assets/Prefabs/Mobs/FleshGolem.prefab", root =>
        {
            SetMass(root, 60f);
            var mov = root.GetComponent<MobMovement>();
            var so = new SerializedObject(mov);
            so.FindProperty("allyThrowClip").objectReferenceValue = thudClip;
            so.ApplyModifiedPropertiesWithoutUndo();
        });

        AssetDatabase.SaveAssets();
        Debug.Log("ENEMY_BEHAVIOR_ASSETS_CONFIGURED");
    }

    public static void BuildDebugArena()
    {
        var report = BuildPipeline.BuildPlayer(
            new[] { "Assets/Scenes/DebugArena.unity" },
            "Build/NTExpeditionDebugArena.x86_64",
            BuildTarget.StandaloneLinux64,
            BuildOptions.Development);
        if (report.summary.result != BuildResult.Succeeded)
            throw new System.Exception("DebugArena build failed: " + report.summary.result);
        Debug.Log("DEBUG_ARENA_BUILD_PASS");
    }

    static AudioClip LoadClip(string path)
    {
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
        if (clip == null) throw new System.Exception("Missing audio clip: " + path);
        return clip;
    }

    static ScriptableObject FindOnPlayerDamagedEvent()
    {
        var direct = AssetDatabase.LoadAssetAtPath<ScriptableObject>(OnPlayerDamagedPath);
        if (direct != null) return direct;
        string path = AssetDatabase.GUIDToAssetPath("5d6cf8fd179d00239b84a72582ba87c6");
        var byGuid = AssetDatabase.LoadAssetAtPath<ScriptableObject>(path);
        if (byGuid == null) throw new System.Exception("Missing OnPlayerDamaged IntGameEvent asset");
        return byGuid;
    }

    static void SetMass(GameObject root, float mass)
    {
        var body = root.GetComponent<Rigidbody2D>();
        if (body == null) return;
        var so = new SerializedObject(body);
        so.FindProperty("m_Mass").floatValue = mass;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static void EditPrefab(string path, System.Action<GameObject> edit)
    {
        var root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            edit(root);
            PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }
}
