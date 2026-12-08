using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public static class InventorySandboxSetup
{
    [MenuItem("NTExpedition/Create inventory sandbox")]
    public static void Create()
    {
        const string folder = "Assets/InventorySandbox";
        if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets", "InventorySandbox");
        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var main = new GameObject("Inventory sandbox");
        var bag = main.AddComponent<InventoryContainer>();
        var demo = main.AddComponent<InventorySandbox>();
        demo.bag = bag;
        EditorSceneManager.SaveScene(scene, folder + "/InventorySandbox.unity");
        AssetDatabase.SaveAssets();
        Debug.Log("Inventory sandbox generated: " + folder + "/InventorySandbox.unity");
    }
    public static void BuildSandbox()
    {
        var report = BuildPipeline.BuildPlayer(new[] { "Assets/InventorySandbox/InventorySandbox.unity" }, "Build/InventorySandbox.x86_64", BuildTarget.StandaloneLinux64, BuildOptions.None);
        if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded) throw new System.Exception("Sandbox build failed: " + report.summary.result);
        Debug.Log("INVENTORY_SANDBOX_BUILD_PASS");
    }
    public static void BuildHomeShip()
    {
        var report = BuildPipeline.BuildPlayer(new[] { "Assets/Scenes/HomeShip.unity" }, "Build/NTExpedition.x86_64", BuildTarget.StandaloneLinux64, BuildOptions.Development);
        if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded) throw new System.Exception("HomeShip build failed: " + report.summary.result);
        Debug.Log("HOMESHIP_BUILD_PASS");
    }
    public static void ConfigureBackpackAndSatchel()
    {
        const string spritePath = "Assets/ThirdParty/FrontierStation14/Satchel/basic-satchel.png";
        const string definitionPath = "Assets/Resources/WorldItems/BasicSatchelDefinition.asset";
        const string scenePath = "Assets/Scenes/HomeShip.unity";

        AssetDatabase.ImportAsset(spritePath, ImportAssetOptions.ForceUpdate);
        var importer = (TextureImporter)AssetImporter.GetAtPath(spritePath);
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.spritePixelsPerUnit = 32;
        importer.mipmapEnabled = false;
        importer.filterMode = FilterMode.Point;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();

        var satchel = MakeItem(definitionPath, "Basic satchel", new Vector2Int(2, 2), null);
        var satchelData = new SerializedObject(satchel);
        satchelData.FindProperty("itemIcon").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Sprite>(spritePath);
        satchelData.FindProperty("itemWeight").floatValue = 1f;
        satchelData.ApplyModifiedPropertiesWithoutUndo();

        var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        var handUi = Object.FindFirstObjectByType<HandUI>();
        var inventory = Object.FindFirstObjectByType<InventorySandbox>();
        if (handUi == null || handUi.LeftSlot == null || inventory == null)
            throw new System.Exception("HomeShip is missing its hand UI or storage interface.");

        var uiRoot = handUi.LeftSlot.transform.parent;
        var status = uiRoot.Find("LeftHandStatusBar");
        if (status == null) status = uiRoot.Find("LeftHandSlot (1)");
        if (status == null) throw new System.Exception("HomeShip is missing the left-hand status bar.");
        status.name = "LeftHandStatusBar";

        var backpack = uiRoot.Find("BackpackSlot");
        if (backpack == null)
        {
            var go = new GameObject("BackpackSlot", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            backpack = go.transform;
            backpack.SetParent(uiRoot, false);
        }
        var backpackRect = (RectTransform)backpack;
        backpackRect.anchorMin = new Vector2(.5f, 0f);
        backpackRect.anchorMax = new Vector2(.5f, 0f);
        // The status bar has a 12 px end cap outside its main RectTransform.
        // Keep the backpack clear of that visible cap, not only the bar's body.
        backpackRect.anchoredPosition = new Vector2(-156f, 21f);
        backpackRect.sizeDelta = new Vector2(32f, 32f);
        backpackRect.pivot = new Vector2(.5f, .5f);
        var backpackImage = backpack.GetComponent<Image>();
        backpackImage.sprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Sprites/SS14/HandUI/back.png");
        backpackImage.raycastTarget = false;
        backpackImage.preserveAspect = true;

        var handUiData = new SerializedObject(handUi);
        handUiData.FindProperty("backpackSlot").objectReferenceValue = backpackImage;
        handUiData.ApplyModifiedPropertiesWithoutUndo();
        var inventoryData = new SerializedObject(inventory);
        var items = inventoryData.FindProperty("startingItems");
        items.arraySize = 1;
        items.GetArrayElementAtIndex(0).objectReferenceValue = satchel;
        inventoryData.ApplyModifiedPropertiesWithoutUndo();

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        Debug.Log("BACKPACK_SATCHEL_SETUP_PASS");
    }

    public static void ConfigureBaseballBat()
    {
        const string spritePath = "Assets/ThirdParty/FrontierStation14/BaseballBat/baseball-bat.png";
        const string definitionPath = "Assets/Resources/WorldItems/BaseballBatDefinition.asset";
        const string prefabPath = "Assets/Resources/WorldItems/BaseballBat.prefab";

        AssetDatabase.ImportAsset(spritePath, ImportAssetOptions.ForceUpdate);
        var importer = (TextureImporter)AssetImporter.GetAtPath(spritePath);
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.spritePixelsPerUnit = 32;
        var textureSettings = new TextureImporterSettings();
        importer.ReadTextureSettings(textureSettings);
        textureSettings.spriteAlignment = (int)SpriteAlignment.Custom;
        // Frontier's icon points northeast; pivot at the lower-left handle.
        textureSettings.spritePivot = new Vector2(.08f, .08f);
        importer.SetTextureSettings(textureSettings);
        importer.mipmapEnabled = false;
        importer.filterMode = FilterMode.Point;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();

        var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(spritePath);
        var bat = MakeItem(definitionPath, "Baseball bat", new Vector2Int(1, 3), null);
        var data = new SerializedObject(bat);
        data.FindProperty("itemIcon").objectReferenceValue = sprite;
        data.FindProperty("itemWeight").floatValue = 1.2f;
        data.FindProperty("isMeleeWeapon").boolValue = true;
        data.FindProperty("meleeDamage").floatValue = 18f;
        data.FindProperty("meleeRange").floatValue = 1.55f;
        data.FindProperty("meleeCooldown").floatValue = 1.33f;
        data.FindProperty("meleeSwingArc").floatValue = 120f;
        data.FindProperty("meleeSwingDuration").floatValue = .24f;
        data.FindProperty("meleeKnockback").floatValue = .8f;
        data.FindProperty("meleeSpriteAngle").floatValue = 45f;
        data.ApplyModifiedPropertiesWithoutUndo();

        var root = new GameObject("BaseballBat");
        var renderer = root.AddComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        renderer.sortingOrder = 5;
        var collider = root.AddComponent<CapsuleCollider2D>();
        collider.isTrigger = true;
        collider.direction = CapsuleDirection2D.Vertical;
        collider.size = new Vector2(.45f, 1.65f);
        root.AddComponent<ItemComponent>().Initialize(bat);
        PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        Object.DestroyImmediate(root);
        AssetDatabase.SaveAssets();
        Debug.Log("BASEBALL_BAT_SETUP_PASS");
    }

    public static void ConfigureProtoKineticAccelerator()
    {
        const string assetFolder = "Assets/ThirdParty/FrontierStation14/ProtoKineticAccelerator/";
        const string baseSpritePath = assetFolder + "pka-icon.png";
        const string glowSpritePath = assetFolder + "pka-icon-unshaded.png";
        const string projectileSpritePath = assetFolder + "pka-projectile-chronobolt.png";
        const string inhandLeftPath = assetFolder + "inhand-left.png";
        const string inhandRightPath = assetFolder + "inhand-right.png";
        const string wieldedLeftPath = assetFolder + "wielded-inhand-left.png";
        const string wieldedRightPath = assetFolder + "wielded-inhand-right.png";
        const string muzzleFlashSpritePath = assetFolder + "pka-muzzle-bullet.png";
        const string fireSoundPath = assetFolder + "pka-kinetic-accel.ogg";
        const string definitionPath = "Assets/Resources/WorldItems/ProtoKineticAcceleratorDefinition.asset";
        const string prefabPath = "Assets/Resources/WorldItems/ProtoKineticAccelerator.prefab";

        foreach (string spritePath in new[] { baseSpritePath, glowSpritePath, projectileSpritePath, muzzleFlashSpritePath })
            ConfigureSingleSprite(spritePath);
        ConfigureAudioClip(fireSoundPath);
        ConfigureDirectionalSheet(inhandLeftPath, "inhand-left");
        ConfigureDirectionalSheet(inhandRightPath, "inhand-right");
        ConfigureDirectionalSheet(wieldedLeftPath, "wielded-inhand-left");
        ConfigureDirectionalSheet(wieldedRightPath, "wielded-inhand-right");

        var baseSprite = AssetDatabase.LoadAssetAtPath<Sprite>(baseSpritePath);
        var glowSprite = AssetDatabase.LoadAssetAtPath<Sprite>(glowSpritePath);
        var projectileSprite = AssetDatabase.LoadAssetAtPath<Sprite>(projectileSpritePath);
        var muzzleFlashSprite = AssetDatabase.LoadAssetAtPath<Sprite>(muzzleFlashSpritePath);
        var fireSound = AssetDatabase.LoadAssetAtPath<AudioClip>(fireSoundPath);
        var definition = MakeItem(definitionPath, "Proto-kinetic accelerator", new Vector2Int(3, 2), null);
        var definitionData = new SerializedObject(definition);
        definitionData.FindProperty("itemIcon").objectReferenceValue = baseSprite;
        definitionData.FindProperty("itemWeight").floatValue = 1.5f;
        definitionData.FindProperty("isMeleeWeapon").boolValue = false;
        definitionData.ApplyModifiedPropertiesWithoutUndo();

        var root = new GameObject("ProtoKineticAccelerator");
        var renderer = root.AddComponent<SpriteRenderer>();
        renderer.sprite = baseSprite;
        renderer.sortingOrder = 5;
        var glow = new GameObject("Unshaded detail");
        glow.transform.SetParent(root.transform, false);
        var glowRenderer = glow.AddComponent<SpriteRenderer>();
        glowRenderer.sprite = glowSprite;
        glowRenderer.sortingOrder = 6;
        var collider = root.AddComponent<BoxCollider2D>();
        collider.isTrigger = true;
        collider.size = new Vector2(1f, .5f);
        root.AddComponent<ItemComponent>().Initialize(definition);
        var ranged = root.AddComponent<RangedWeapon>();
        var rangedData = new SerializedObject(ranged);
        rangedData.FindProperty("damage").floatValue = 5f;
        rangedData.FindProperty("fireCooldown").floatValue = .65f;
        rangedData.FindProperty("range").floatValue = 8f;
        rangedData.FindProperty("projectileSpeed").floatValue = 12f;
        rangedData.FindProperty("glowSprite").objectReferenceValue = glowSprite;
        rangedData.FindProperty("projectileSprite").objectReferenceValue = projectileSprite;
        rangedData.FindProperty("supportsTwoHandedUse").boolValue = true;
        rangedData.FindProperty("oneHandedSpreadDegrees").floatValue = 12f;
        rangedData.FindProperty("wieldedSpreadDegrees").floatValue = 1f;
        AssignSprites(rangedData.FindProperty("oneHandedLeftSprites"), LoadDirectionalSprites(inhandLeftPath));
        AssignSprites(rangedData.FindProperty("oneHandedRightSprites"), LoadDirectionalSprites(inhandRightPath));
        AssignSprites(rangedData.FindProperty("wieldedLeftSprites"), LoadDirectionalSprites(wieldedLeftPath));
        AssignSprites(rangedData.FindProperty("wieldedRightSprites"), LoadDirectionalSprites(wieldedRightPath));
        rangedData.FindProperty("muzzleFlashSprite").objectReferenceValue = muzzleFlashSprite;
        rangedData.FindProperty("fireSound").objectReferenceValue = fireSound;
        rangedData.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        Object.DestroyImmediate(root);
        AssetDatabase.SaveAssets();
        Debug.Log("PKA_SETUP_PASS");
    }

    static void ConfigureSingleSprite(string path)
    {
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.spritePixelsPerUnit = 32;
        importer.mipmapEnabled = false;
        importer.filterMode = FilterMode.Point;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();
    }

    // Same import shape as the project's existing SS14 gun sound (punch3.ogg): decompress on load,
    // Vorbis 100%, 44.1 kHz preserved, single channel kept from the source file.
    static void ConfigureAudioClip(string path)
    {
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        var importer = (AudioImporter)AssetImporter.GetAtPath(path);
        var settings = importer.defaultSampleSettings;
        settings.loadType = AudioClipLoadType.DecompressOnLoad;
        settings.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
        settings.sampleRateOverride = 44100;
        settings.compressionFormat = AudioCompressionFormat.Vorbis;
        settings.quality = 1f;
        settings.preloadAudioData = false;
        importer.defaultSampleSettings = settings;
        importer.forceToMono = false;
        importer.loadInBackground = false;
        importer.ambisonic = false;
        importer.SaveAndReimport();
    }

    static void ConfigureDirectionalSheet(string path, string name)
    {
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Multiple;
        importer.spritePixelsPerUnit = 32;
        importer.mipmapEnabled = false;
        importer.filterMode = FilterMode.Point;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.spritesheet = new[]
        {
            DirectionalSprite(name + "-south", 0, 32),
            DirectionalSprite(name + "-north", 32, 32),
            DirectionalSprite(name + "-east", 0, 0),
            DirectionalSprite(name + "-west", 32, 0)
        };
        importer.SaveAndReimport();
    }

    static SpriteMetaData DirectionalSprite(string name, int x, int y)
    {
        return new SpriteMetaData
        {
            name = name,
            rect = new Rect(x, y, 32, 32),
            alignment = (int)SpriteAlignment.Center,
            pivot = new Vector2(.5f, .5f)
        };
    }

    static Sprite[] LoadDirectionalSprites(string path)
    {
        var sprites = new Sprite[4];
        foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path))
        {
            if (asset is not Sprite sprite) continue;
            if (sprite.name.EndsWith("-south")) sprites[0] = sprite;
            else if (sprite.name.EndsWith("-north")) sprites[1] = sprite;
            else if (sprite.name.EndsWith("-east")) sprites[2] = sprite;
            else if (sprite.name.EndsWith("-west")) sprites[3] = sprite;
        }
        return sprites;
    }

    static void AssignSprites(SerializedProperty property, Sprite[] sprites)
    {
        property.arraySize = sprites.Length;
        for (int i = 0; i < sprites.Length; i++) property.GetArrayElementAtIndex(i).objectReferenceValue = sprites[i];
    }

    static ItemDefinition MakeItem(string path, string name, Vector2Int dimensions, Vector2Int[] footprint)
    {
        var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(path);
        if (item == null) { item = ScriptableObject.CreateInstance<ItemDefinition>(); AssetDatabase.CreateAsset(item, path); }
        var data = new SerializedObject(item);
        data.FindProperty("itemName").stringValue = name;
        data.FindProperty("itemDimensions").vector2IntValue = dimensions;
        var cells = data.FindProperty("occupiedCells"); cells.arraySize = footprint == null ? 0 : footprint.Length;
        if (footprint != null) for (int i=0; i<footprint.Length; i++) cells.GetArrayElementAtIndex(i).vector2IntValue = footprint[i];
        data.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(item); return item;
    }
}
