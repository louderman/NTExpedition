using UnityEngine;

internal static class GameplaySettings
{
    public static GameSettings Game => Defaults<GameSettings>.Load("Game");
    public static PlayerSettings Player => Game?.playerSettings;
    public static InteractionSettings Interaction => Defaults<InteractionSettings>.Load("Interaction");
    public static DebugSettings Debug => Defaults<DebugSettings>.Load("Debug");
    public static ExpeditionSettings Expedition => Defaults<ExpeditionSettings>.Load("Expedition");
    public static UnarmedSettings Unarmed => Game?.unarmedSettings;
    public static EnemySpawnSettings EnemySpawns => Defaults<EnemySpawnSettings>.Load("Enemy Spawns");

    private static class Defaults<T> where T : ScriptableObject
    {
        private static T asset;

        public static T Load(string path)
        {
            if (asset == null) asset = Resources.Load<T>(path);
            return asset;
        }
    }
}
