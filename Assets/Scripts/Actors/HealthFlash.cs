using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

internal sealed class HealthFlash : MonoBehaviour
{
    private const float Duration = 0.26f;
    private static readonly Vector2[] OutlineOffsets =
    {
        new(-1, -1), new(0, -1), new(1, -1), new(-1, 0),
        new(1, 0), new(-1, 1), new(0, 1), new(1, 1)
    };

    private readonly List<(SpriteRenderer source, SpriteRenderer fill, SpriteRenderer[] outline)> sprites = new();
    private GameObject visuals;
    private Material material;
    private float endTime;
    private Color color;

    internal void Play(Color flashColor)
    {
        if (visuals == null && !CreateVisuals()) return;
        color = flashColor;
        endTime = Time.unscaledTime + Duration;
        enabled = true;
        visuals.SetActive(true);
        LateUpdate();
    }

    private bool CreateVisuals()
    {
        var shader = Resources.Load<Shader>("PickupOutline");
        if (shader == null) return false;

        var sources = TryGetComponent<ActorFlash>(out var chargeFlash) ? chargeFlash.SpriteRenderers : null;
        if (sources == null || sources.Length == 0)
            sources = GetComponentsInChildren<SpriteRenderer>(true);
        if (sources.Length == 0) return false;

        material = new Material(shader);
        // Keep copies outside the actor's hierarchy so melee animations only move the original sprites.
        visuals = new GameObject("Health flash");
        if (visuals.scene != gameObject.scene)
            SceneManager.MoveGameObjectToScene(visuals, gameObject.scene);
        var healthDisplay = GetComponent<EnemyHealthDisplay>();
        foreach (var source in sources)
        {
            if (source == null) continue;
            if (healthDisplay != null && healthDisplay.OwnsTransform(source.transform)) continue;
            var fill = CreateCopy(visuals.transform);
            var outline = new SpriteRenderer[OutlineOffsets.Length];
            for (int i = 0; i < outline.Length; i++)
                outline[i] = CreateCopy(fill.transform);
            sprites.Add((source, fill, outline));
        }
        return true;
    }

    private SpriteRenderer CreateCopy(Transform parent)
    {
        var copy = new GameObject("Flash sprite").AddComponent<SpriteRenderer>();
        copy.transform.SetParent(parent, false);
        copy.sharedMaterial = material;
        return copy;
    }

    private void LateUpdate()
    {
        if (Time.unscaledTime >= endTime)
        {
            enabled = false;
            return;
        }

        foreach (var (source, fill, outline) in sprites)
        {
            bool visible = source != null && source.enabled && source.gameObject.activeInHierarchy && source.sprite != null;
            fill.gameObject.SetActive(visible);
            if (!visible) continue;

            var pose = source.transform;
            fill.transform.SetPositionAndRotation(pose.position, pose.rotation);
            fill.transform.localScale = pose.lossyScale;
            SyncCopy(fill, source, 1, 0.7f);
            float pixel = 1f / source.sprite.pixelsPerUnit;
            for (int i = 0; i < outline.Length; i++)
            {
                outline[i].transform.localPosition = OutlineOffsets[i] * pixel;
                SyncCopy(outline[i], source, -1, 1f);
            }
        }
    }

    private void SyncCopy(SpriteRenderer copy, SpriteRenderer source, int orderOffset, float opacity)
    {
        copy.gameObject.layer = source.gameObject.layer;
        copy.sprite = source.sprite;
        copy.flipX = source.flipX;
        copy.flipY = source.flipY;
        copy.sortingLayerID = source.sortingLayerID;
        copy.sortingOrder = source.sortingOrder + orderOffset;
        copy.color = new Color(color.r, color.g, color.b, source.color.a * opacity);
    }

    private void OnDisable()
    {
        if (visuals != null) visuals.SetActive(false);
    }

    private void OnDestroy()
    {
        if (visuals != null) Destroy(visuals);
        if (material != null) Destroy(material);
    }
}
