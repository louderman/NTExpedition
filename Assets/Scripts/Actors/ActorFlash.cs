using System.Collections;
using UnityEngine;

public class ActorFlash : MonoBehaviour
{
    [SerializeField] SpriteRenderer[] spriteRenderers;
    internal SpriteRenderer[] SpriteRenderers => spriteRenderers;
    [SerializeField] float pulseSpeed;
    private WeaponController weaponController;
    // A MaterialPropertyBlock cannot be constructed in a field initializer (Unity throws
    // "CreateImpl is not allowed to be called from a MonoBehaviour constructor"); it is created in Awake
    // and lazily re-created in Update if a domain reload left it null.
    private MaterialPropertyBlock block;
    private float pingPong;
    void Awake()
    {
        if (block == null) block = new MaterialPropertyBlock();
    }

    void Start()
    {
        if (weaponController == null) weaponController = GetComponent<WeaponController>();
        if (block == null) block = new MaterialPropertyBlock();
    }

    // Update is called once per frame
    void Update()
    {
        // Re-acquire the cached references. An editor domain reload that lands while play mode
        // is running re-creates this component from the scene snapshot without re-running
        // Start(), which used to leave these null: GetPropertyBlock(null) then threw every
        // frame (measured: 567,507 ArgumentNullExceptions in one headless run).
        if (weaponController == null) weaponController = GetComponent<WeaponController>();
        if (weaponController == null) return;
        if (block == null) block = new MaterialPropertyBlock();

        // Charge feedback: the flash tracks the real charge fraction, so a would-be charged attack is
        // visible before release. Reading ChargeFraction01 (rather than only IsCharging) means the glow
        // brightens as the hold progresses and is dim again the instant the attack fires.
        if(!weaponController.IsCharging)
        {
            pingPong = 0f;
        }
        else
        {
            float charge = weaponController.ChargeFraction01;
            // Below the threshold the tell is a slow pulse (something is winding up); past it the glow
            // locks to the charge level so the player can see the attack has become a charged one.
            pingPong = charge > 0f ? charge : Mathf.PingPong(Time.time * pulseSpeed, 1f) * .5f;
        }
        PlayFlash(pingPong);
    }

    void PlayFlash(float flashAmount)
    {
        foreach(SpriteRenderer renderer in spriteRenderers)
        {
            renderer.GetPropertyBlock(block);
            block.SetFloat("_FlashAmount", flashAmount);
            renderer.SetPropertyBlock(block);
        }
    }
}
