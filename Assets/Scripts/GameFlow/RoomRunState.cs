using UnityEngine;

public static class RoomRunState
{
    public static string LastRoomScene { get; private set; }
    public static int RoomsVisited { get; private set; }
    public static bool AwayTimerStarted { get; private set; }
    public static float AwayTimeRemaining { get; private set; }

    private static string pendingRoomScene;
    private static int pendingEnemyCount;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void InitializeForPlaySession()
    {
        Reset();
    }

    public static void StartAwayTimer(float seconds)
    {
        if (AwayTimerStarted) return;
        AwayTimeRemaining = Mathf.Max(0f, seconds);
        AwayTimerStarted = true;
    }

    public static void ResetAwayTimer()
    {
        AwayTimerStarted = false;
        AwayTimeRemaining = 0f;
    }

    public static void TickAwayTimer(float deltaTime, bool paused)
    {
        if (!AwayTimerStarted || paused || deltaTime <= 0f || AwayTimeRemaining <= 0f) return;
        AwayTimeRemaining = Mathf.Max(0f, AwayTimeRemaining - deltaTime);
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
        AwayTimerStarted = false;
        AwayTimeRemaining = 0f;
    }
}
