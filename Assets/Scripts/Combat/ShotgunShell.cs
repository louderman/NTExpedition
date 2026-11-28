using UnityEngine;

// A real inventory item; spent cases deliberately fail the .50 live-shell whitelist.
public class ShotgunShell : MonoBehaviour
{
    [SerializeField] bool spent;
    public bool Spent => spent;
}
