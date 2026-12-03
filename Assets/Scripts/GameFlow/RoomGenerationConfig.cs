using System;
using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "NTExpedition/Room generation config")]
public class RoomGenerationConfig : ScriptableObject
{
    [Serializable]
    public class RoomOption
    {
        [Tooltip("Exact scene name. The scene must also be enabled in the Build Profile Scene List.")]
        public string sceneName;
        public bool enabled = true;
        [Tooltip("Starting enemies for this room. -1 uses the global value.")]
        public int baseEnemyCount = -1;
        [Tooltip("Enemies added for every previously visited combat room. -1 uses the global value.")]
        public int enemiesAddedPerDifficulty = -1;
        [Tooltip("Maximum enemies for this room. -1 uses the global value.")]
        public int maximumEnemyCount = -1;
    }

    [Header("Rooms eligible from the HomeShip console")]
    [SerializeField] private List<RoomOption> rooms = new();
    [SerializeField] private bool avoidImmediateRepeat = true;

    [Header("Enemy difficulty")]
    [SerializeField, Min(0)] private int baseEnemyCount = 2;
    [SerializeField, Min(0)] private int enemiesAddedPerVisitedRoom = 1;
    [SerializeField, Min(0)] private int maximumEnemyCount = 8;

    public IReadOnlyList<RoomOption> Rooms => rooms;
    public bool AvoidImmediateRepeat => avoidImmediateRepeat;
    public int BaseEnemyCount => GameplaySettings.EnemySpawns?.initialEnemyCount ?? baseEnemyCount;

    public List<RoomOption> GetSelectableRooms(string previousRoom)
    {
        var enabledRooms = new List<RoomOption>();
        foreach (RoomOption room in rooms)
        {
            if (room != null && room.enabled && !string.IsNullOrWhiteSpace(room.sceneName))
                enabledRooms.Add(room);
        }

        if (!avoidImmediateRepeat || enabledRooms.Count <= 1 || string.IsNullOrWhiteSpace(previousRoom))
            return enabledRooms;

        enabledRooms.RemoveAll(room => string.Equals(room.sceneName, previousRoom, StringComparison.Ordinal));
        return enabledRooms;
    }

    public int GetEnemyCount(RoomOption room, int previouslyVisitedRooms)
    {
        int roomBase = room != null && room.baseEnemyCount >= 0
            ? room.baseEnemyCount
            : baseEnemyCount;
        int roomGrowth = room != null && room.enemiesAddedPerDifficulty >= 0
            ? room.enemiesAddedPerDifficulty
            : enemiesAddedPerVisitedRoom;
        int roomMaximum = room != null && room.maximumEnemyCount >= 0
            ? room.maximumEnemyCount
            : maximumEnemyCount;

        // Room offsets preserve the authored difficulty differences while global sliders affect every room.
        var settings = GameplaySettings.EnemySpawns;
        if (settings != null)
        {
            roomBase = Mathf.Max(0, roomBase + settings.initialEnemyCount - baseEnemyCount);
            roomGrowth = Mathf.Max(0, roomGrowth + settings.enemyCountIncreasePerLevel - enemiesAddedPerVisitedRoom);
            roomMaximum = Mathf.Max(0, roomMaximum + settings.maximumEnemyCount - maximumEnemyCount);
        }
        roomMaximum = Mathf.Max(roomBase, roomMaximum);

        int difficulty = Mathf.Max(0, previouslyVisitedRooms);
        return Mathf.Clamp(roomBase + difficulty * roomGrowth, 0, roomMaximum);
    }

    public int GetEnemyCountForScene(string sceneName, int previouslyVisitedRooms)
    {
        RoomOption match = rooms.Find(room => room != null && room.sceneName == sceneName);
        return GetEnemyCount(match, previouslyVisitedRooms);
    }

    void OnValidate()
    {
        baseEnemyCount = Mathf.Max(0, baseEnemyCount);
        enemiesAddedPerVisitedRoom = Mathf.Max(0, enemiesAddedPerVisitedRoom);
        maximumEnemyCount = Mathf.Max(baseEnemyCount, maximumEnemyCount);
        foreach (RoomOption room in rooms)
        {
            if (room == null) continue;
            room.baseEnemyCount = Mathf.Max(-1, room.baseEnemyCount);
            room.enemiesAddedPerDifficulty = Mathf.Max(-1, room.enemiesAddedPerDifficulty);
            room.maximumEnemyCount = Mathf.Max(-1, room.maximumEnemyCount);
        }
    }
}
