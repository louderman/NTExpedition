using UnityEngine;

[RequireComponent(typeof(Health))]
public sealed class EnemyHealthDisplay : MonoBehaviour
{
    private Health health;
    private TextMesh label;

    private void Awake()
    {
        health = GetComponent<Health>();
        var display = new GameObject("Debug health");
        display.transform.SetParent(transform, false);
        display.transform.localPosition = Vector3.up * 0.65f;
        label = display.AddComponent<TextMesh>();
        label.anchor = TextAnchor.MiddleCenter;
        label.alignment = TextAlignment.Center;
        label.fontSize = 32;
        label.characterSize = 0.08f;
        display.GetComponent<MeshRenderer>().sortingOrder = 50;
    }

    private void OnEnable()
    {
        health.HealthChanged += Refresh;
        Refresh(health.CurrentHP, health.MaxHP);
    }

    private void OnDisable() => health.HealthChanged -= Refresh;

    private void Refresh(float current, int maximum)
    {
        label.text = $"{current:0}/{maximum}";
    }
}
