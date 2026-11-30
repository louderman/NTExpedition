using UnityEngine;

public class EnemySpawnPoint : MonoBehaviour
{
    const float Radius = 0.35f;

    void OnDrawGizmos()
    {
        Gizmos.color = new Color(1f, 0.25f, 0.15f, 0.9f);
        Gizmos.DrawWireSphere(transform.position, Radius);
        Gizmos.DrawLine(transform.position + Vector3.left * Radius, transform.position + Vector3.right * Radius);
        Gizmos.DrawLine(transform.position + Vector3.down * Radius, transform.position + Vector3.up * Radius);
    }
}
