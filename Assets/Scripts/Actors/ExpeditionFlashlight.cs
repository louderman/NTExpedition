using UnityEngine;
using UnityEngine.Rendering.Universal;

[DefaultExecutionOrder(20)]
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerMovement))]
public sealed class ExpeditionFlashlight : MonoBehaviour
{
    [SerializeField] private FlashlightSettings settings;

    private PlayerMovement movement;
    private Light2D halo;
    private Light2D beam;

    private void Awake()
    {
        if (settings == null) return;

        movement = GetComponent<PlayerMovement>();
        halo = CreateLight("Suit halo", new Color(1f, 0.58f, 0.25f));
        beam = CreateLight("Flashlight beam", new Color(1f, 0.7f, 0.38f));
        LateUpdate();
    }

    private void OnEnable()
    {
        if (halo == null) return;
        halo.enabled = true;
        beam.enabled = true;
    }

    private void OnDisable()
    {
        if (halo == null || !gameObject.activeInHierarchy) return;
        halo.enabled = false;
        beam.enabled = false;
    }

    private void LateUpdate()
    {
        if (halo == null) return;

        halo.intensity = settings.circularLightStrength;
        halo.pointLightOuterRadius = settings.circularLightDistance;
        beam.intensity = settings.flashlightStrength;
        beam.pointLightOuterRadius = settings.flashlightDistance;
        beam.pointLightInnerRadius = settings.flashlightDistance * 0.35f;
        beam.pointLightOuterAngle = settings.flashlightAngleSize;
        beam.pointLightInnerAngle = settings.flashlightAngleSize * 0.5f;
        Vector2 headOffset = beam.transform.position - transform.position;
        Vector2 aimFromHead = movement.currentlyFacing - headOffset;
        beam.transform.up = movement.currentlyFacing.sqrMagnitude > 0.0001f &&
            aimFromHead.sqrMagnitude > 0.0001f ? aimFromHead.normalized : movement.AimDirection;
    }

    private Light2D CreateLight(string objectName, Color tint)
    {
        var lightObject = new GameObject(objectName);
        lightObject.transform.SetParent(movement.HelmetTransform, false);
        // The helmet overlay shares the suit's pivot, with the lamp ten sprite pixels above it.
        lightObject.transform.localPosition = Vector3.up * (10f / 32f);
        var light = lightObject.AddComponent<Light2D>();
        light.lightType = Light2D.LightType.Point;
        light.color = tint;
        light.enabled = isActiveAndEnabled;
        return light;
    }
}
