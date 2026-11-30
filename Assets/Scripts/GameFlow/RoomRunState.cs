using UnityEngine;

public static class RoomRunState
{
    public static string LastRoomScene { get; private set; }
    public static int RoomsVisited { get; private set; }

    private static string pendingRoomScene;
    private static int pendingEnemyCount;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void InitializeForPlaySession()
    {
        Reset();
    }

    public static void PrepareRoom(string sceneName, int enemyCount)
    {
        pendingRoomScene = sceneName;
        pendingEnemyCount = enemyCount;
        LastRoomScene = sceneName;
        RoomsVisited++;
    }

    public static bool TryConsumeEnemyCount(string sceneName, out int enemyCount)
    {
        if (pendingRoomScene == sceneName)
        {
            enemyCount = pendingEnemyCount;
            pendingRoomScene = null;
            pendingEnemyCount = 0;
            return true;
        }

        enemyCount = 0;
        return false;
    }

    public static void Reset()
    {
        LastRoomScene = null;
        RoomsVisited = 0;
        pendingRoomScene = null;
        pendingEnemyCount = 0;
    }
}
