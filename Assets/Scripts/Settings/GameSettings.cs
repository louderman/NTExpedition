using UnityEngine;

[CreateAssetMenu(menuName = "Wreckbound/Settings/Game")]
public sealed class GameSettings : ScriptableObject
{
    public PlayerSettings playerSettings;
    public UnarmedSettings unarmedSettings;

    [Tooltip("Seconds of life support per round. 180 is three minutes, 300 is five minutes.")]
    [Min(1f)] public float roundDurationSeconds = 480f;
}
