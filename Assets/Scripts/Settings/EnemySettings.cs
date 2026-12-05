using UnityEngine;

[CreateAssetMenu(menuName = "Wreckbound/Settings/Enemy Settings")]
public class EnemySettings : ScriptableObject
{
    [Min(0)] public int health = 50;
    [Min(0)] public float movementSpeed = 2.1f;
    [Min(0)] public int attackDamage = 10;
    [Min(0)] public float attackRange = 0.8f;
    [Min(0)] public float attackCooldown = 1f;
    [Range(0f, 1f)] public float knockbackResistance = 0f;
    [Min(0)] public float detectionRange = 6f;
    [Min(0.01f)] public float mass = 0.3f;
    public bool throwsBlockingAllies = false;
    [Min(0f)] public float allyThrowImpulse = 7.5f;
    [Min(0.2f)] public float allyThrowCooldown = 2.5f;
}
