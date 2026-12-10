using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>Session-only switches shown in the Instructions menu. These never modify the settings assets.</summary>
public static class DemoOptions
{
    public static bool Invincible { get; private set; }
    public static bool HighEnemySpawns { get; private set; }
    public static bool HighLootSpawns { get; private set; }
    public static bool FullBright { get; private set; }
    static readonly Dictionary<Light2D, float> originalLightLevels = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetSession()
    {
        Invincible = HighEnemySpawns = HighLootSpawns = FullBright = false;
        originalLightLevels.Clear();
    }

    public static void SetInvincible(bool value) => Invincible = value;
    public static void SetHighEnemySpawns(bool value) => HighEnemySpawns = value;
    public static void SetHighLootSpawns(bool value) => HighLootSpawns = value;
    public static void SetFullBright(bool value)
    {
        FullBright = value;
        ApplyLighting();
    }

    public static void ApplyLighting()
    {
        bool bright = FullBright || GameplaySettings.Debug?.fullBright == true;
        foreach (var light in Object.FindObjectsByType<Light2D>(FindObjectsSortMode.None))
        {
            if (light.lightType != Light2D.LightType.Global) continue;
            if (!originalLightLevels.ContainsKey(light)) originalLightLevels.Add(light, light.intensity);
            light.intensity = bright ? 1f : originalLightLevels[light];
        }
    }

    public static int EnemyCount(int normalCount) => HighEnemySpawns ? Mathf.Max(4, normalCount * 2) : normalCount;
}
