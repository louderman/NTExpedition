using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

public static class SS13RoomDecorImporter
{
    private const string SpriteFolder = "Assets/Sprites/SS13/RoomDecor";
    private const string TileFolder = "Assets/Data/Tiles/SS13RoomDecor";
    private const string PaletteFolder = "Assets/Tile Palettes";
    private const string PalettePath = PaletteFolder + "/SS13 Room Decor.prefab";

    private static readonly string[] ExpeditionScenes =
    {
        "Assets/Scenes/ForkCombatRoom.unity",
        "Assets/Scenes/LargeBattleArena.unity",
        "Assets/Scenes/LargeExploreArena.unity",
        "Assets/Scenes/MediumExploreRoom.unity"
    };

    private static readonly string[] SpriteNames =
    {
        "warning_line",
        "warning_corner",
        "derelict_grime",
        "derelict_damage",
        "cable_bridge",
        "air_vent",
        "air_scrubber",
        "navigation_beacon",
        "cargo_crate",
        "radiation_crate",
        "floodlight",
        "xeno_warning_sign",
        "ore_silo",
        "telecomms_relay",
        "medical_kiosk"
    };

    [MenuItem("Tools/SS13/Build Room Decor Tiles")]
    public static void Import()
    {
        Directory.CreateDirectory(TileFolder);
        AssetDatabase.Refresh();

        foreach (string spriteName in SpriteNames)
        {
            string texturePath = $"{SpriteFolder}/{spriteName}.png";
            ConfigureTexture(texturePath);

            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(texturePath);
            if (sprite == null)
                throw new InvalidOperationException($"Could not load a Sprite from {texturePath}.");

            string tilePath = $"{TileFolder}/{spriteName}.asset";
            Tile tile = AssetDatabase.LoadAssetAtPath<Tile>(tilePath);
            if (tile == null)
            {
                tile = ScriptableObject.CreateInstance<Tile>();
                AssetDatabase.CreateAsset(tile, tilePath);
            }

            tile.name = spriteName;
            tile.sprite = sprite;
            tile.color = Color.white;
            tile.transform = Matrix4x4.identity;
            // These are visual dressing tiles. They should not change room navigation.
            tile.colliderType = Tile.ColliderType.None;
            // Keep the authored colors, but allow the Tile Palette brush to rotate and flip each painted cell.
            tile.flags = TileFlags.LockColor;
            EditorUtility.SetDirty(tile);
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log($"Imported {SpriteNames.Length} SS13 room-decor sprites and tile assets.");
    }

    [MenuItem("Tools/SS13/Set Up Room Decor Palette And Layers")]
    public static void SetupPaletteAndRooms()
    {
        Import();
        CreatePalette();

        Scene originalScene = SceneManager.GetActiveScene();
        string originalScenePath = originalScene.path;
        foreach (string scenePath in ExpeditionScenes)
            AddFloorDecorLayer(scenePath);

        if (!string.IsNullOrEmpty(originalScenePath) && File.Exists(originalScenePath))
            EditorSceneManager.OpenScene(originalScenePath, OpenSceneMode.Single);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log($"Created the SS13 room-decor palette and configured {ExpeditionScenes.Length} expedition scenes.");
    }

    private static void CreatePalette()
    {
        Directory.CreateDirectory(PaletteFolder);
        AssetDatabase.Refresh();

        if (!File.Exists(PalettePath))
        {
            const string templatePath = "Assets/Prefabs/Environment/floor_default.prefab";
            if (!AssetDatabase.CopyAsset(templatePath, PalettePath))
                throw new InvalidOperationException($"Could not create {PalettePath} from {templatePath}.");
        }

        GameObject paletteRoot = PrefabUtility.LoadPrefabContents(PalettePath);
        try
        {
            paletteRoot.name = "SS13 Room Decor";
            Tilemap paletteTilemap = paletteRoot.GetComponentInChildren<Tilemap>(true);
            if (paletteTilemap == null)
                throw new InvalidOperationException("The palette template has no Tilemap.");

            paletteTilemap.gameObject.name = "Room Decor Tiles";
            paletteTilemap.ClearAllTiles();
            for (int index = 0; index < SpriteNames.Length; index++)
            {
                string tilePath = $"{TileFolder}/{SpriteNames[index]}.asset";
                TileBase tile = AssetDatabase.LoadAssetAtPath<TileBase>(tilePath);
                if (tile == null)
                    throw new InvalidOperationException($"Could not load {tilePath}.");

                int column = index % 5;
                int row = -(index / 5);
                paletteTilemap.SetTile(new Vector3Int(column, row, 0), tile);
            }
            paletteTilemap.CompressBounds();
            PrefabUtility.SaveAsPrefabAsset(paletteRoot, PalettePath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(paletteRoot);
        }
    }

    private static void AddFloorDecorLayer(string scenePath)
    {
        Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        Grid targetGrid = FindRoomGrid(scene);
        if (targetGrid == null)
            throw new InvalidOperationException($"No populated Grid was found in {scenePath}.");

        Transform existing = targetGrid.transform.Find("FloorDecor");
        if (existing != null)
            return;

        Tilemap floor = FindFloorTilemap(targetGrid);
        TilemapRenderer floorRenderer = floor != null ? floor.GetComponent<TilemapRenderer>() : null;

        var decorObject = new GameObject("FloorDecor", typeof(Tilemap), typeof(TilemapRenderer));
        decorObject.transform.SetParent(targetGrid.transform, false);
        Tilemap decor = decorObject.GetComponent<Tilemap>();
        TilemapRenderer decorRenderer = decorObject.GetComponent<TilemapRenderer>();

        if (floor != null)
        {
            decor.tileAnchor = floor.tileAnchor;
            decor.orientation = floor.orientation;
            decor.orientationMatrix = floor.orientationMatrix;
        }
        if (floorRenderer != null)
        {
            decorRenderer.sortingLayerID = floorRenderer.sortingLayerID;
            decorRenderer.sortingOrder = floorRenderer.sortingOrder + 1;
        }

        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene))
            throw new IOException($"Unity could not save {scenePath}.");
    }

    private static Grid FindRoomGrid(Scene scene)
    {
        Grid best = null;
        int bestTileCount = -1;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Grid grid in root.GetComponentsInChildren<Grid>(true))
            {
                int tileCount = 0;
                foreach (Tilemap tilemap in grid.GetComponentsInChildren<Tilemap>(true))
                    tileCount += tilemap.GetUsedTilesCount();
                if (tileCount > bestTileCount)
                {
                    best = grid;
                    bestTileCount = tileCount;
                }
            }
        }
        return best;
    }

    private static Tilemap FindFloorTilemap(Grid grid)
    {
        Tilemap best = null;
        int lowestOrder = int.MaxValue;
        foreach (Tilemap tilemap in grid.GetComponentsInChildren<Tilemap>(true))
        {
            TilemapRenderer renderer = tilemap.GetComponent<TilemapRenderer>();
            if (renderer != null && renderer.sortingOrder < lowestOrder)
            {
                best = tilemap;
                lowestOrder = renderer.sortingOrder;
            }
        }
        return best;
    }

    private static void ConfigureTexture(string texturePath)
    {
        TextureImporter importer = AssetImporter.GetAtPath(texturePath) as TextureImporter;
        if (importer == null)
            throw new FileNotFoundException("Missing room-decor texture.", texturePath);

        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.spritePixelsPerUnit = 32f;
        importer.filterMode = FilterMode.Point;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.mipmapEnabled = false;
        importer.alphaIsTransparency = true;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();
    }
}
