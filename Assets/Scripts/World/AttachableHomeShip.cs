using UnityEngine;

/// <summary>
/// Marks a player-free HomeShip layout placed by a map author.
///
/// When a persistent travelling ship exists, HomeShipStaging disables this authored visual copy and
/// parks the real persistent ship at this transform. When a map is opened directly, this authored copy
/// remains active and its console follows the HomeShip console's random-room configuration.
/// </summary>
[DisallowMultipleComponent]
public sealed class AttachableHomeShip : MonoBehaviour
{
    [TextArea]
    [SerializeField] string usage =
        "Place this root beside a map. Do not unpack it or add a Player/Camera. " +
        "Move/rotate this root to set the persistent ship's authored docking position.";
}
