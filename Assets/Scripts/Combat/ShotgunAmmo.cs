using UnityEngine;

// Frontier BallisticAmmoProvider for NFWeaponShotgunDoubleBarreled.
//
// Source: Resources/Prototypes/_NF/Entities/Objects/Weapons/Guns/Shotguns/shotguns.yml L33-48
//         "capacity: 2", proto NFShellShotgunBuckshot, whitelist tag ShellShotgun.
// Parent chain:
//   NFBaseWeaponShotgunChamber50       -> per-shot proto NFShellShotgunBuckshot (7-pellet spread)
//   NFBaseWeaponFrameShotgunWieldable  -> GunRequiresWield (cannot fire unwielded)
//
// Genuinely upstream behaviour (not invented here):
//   * two preloaded cartridges and no break-action: SharedGunSystem.Ballistic.cs OnBallisticTakeAmmo
//     consumes a cartridge and nothing is retained in the chamber afterwards.
//   * inserting is refused at capacity (GetBallisticShots(component) >= component.Capacity -> return),
//     so a third shell can never be loaded.
//   * cycling (UseInHand / the "Cycle" verb) racks the gun and ejects the LIVE round.
//   * firing ejects a SPENT casing.
//   * Gun.soundGunshot shotgun.ogg, Gun.soundEmpty empty.ogg (NFBaseWeaponFrameShotgun);
//     BallisticAmmoProvider SoundRack smg_cock.ogg / SoundInsert bullet_insert.ogg.
public class ShotgunAmmo : MonoBehaviour
{
    // NFWeaponShotgunDoubleBarreled BallisticAmmoProvider capacity: 2
    public const int Capacity = 2;

    // NFBasePelletShotgunSpread (Ammunition/Projectiles/shotgun.yml L102-109): count 7, spread 7.5.
    public const int PelletCount = 7;

    // NFWeaponShotgunDoubleBarreled GunSpreadModifier spread: 0.5 halves the 7.5 degree ammo spread
    // (GunSpreadModifierSystem.OnGunGetAmmoSpread: args.Spread *= comp.Spread).
    public const float PelletSpreadDegrees = 7.5f * .5f;

    [SerializeField, Range(0, Capacity)] int shells = Capacity;
    [SerializeField] GameObject liveShellPrefab;
    [SerializeField] GameObject spentShellPrefab;
    [SerializeField] AudioClip insertSound;
    [SerializeField] AudioClip rackSound;
    [SerializeField] AudioClip emptySound;
    [SerializeField] AudioClip ejectSound;

    float nextEmptySoundTime;

    public int Shells => shells;
    public bool IsEmpty => shells == 0;
    public bool IsFull => shells >= Capacity;

    // Observable empty-feedback state, so the runtime test does not have to guess from audio objects that
    // the fire sound also creates. Incremented once per throttled empty trigger.
    public int EmptyClicks { get; private set; }
    public AudioClip InsertClip => insertSound;
    public AudioClip RackClip => rackSound;
    public AudioClip EmptyClip => emptySound;
    public AudioClip EjectClip => ejectSound;

    /// <summary>Loads one live shell into the chamber. A third shell is refused at capacity.</summary>
    public bool TryInsert(ShotgunShell shell, Vector2 position)
    {
        if (Time.timeScale == 0f || shell == null || shell.Spent || IsFull) return false;
        shells++;
        FiringSoundEffect.Play(insertSound, position);
        return true;
    }

    /// <summary>Consumes one cartridge for a shot. An empty trigger plays empty.ogg (throttled).</summary>
    public bool TrySpend(Vector2 position)
    {
        if (Time.timeScale == 0f) return false;
        if (shells == 0)
        {
            if (Time.unscaledTime >= nextEmptySoundTime)
            {
                EmptyClicks++;
                FiringSoundEffect.Play(emptySound, position);
                nextEmptySoundTime = Time.unscaledTime + .25f;
            }
            return false;
        }
        shells--;
        Eject(spentShellPrefab, position);
        FiringSoundEffect.Play(ejectSound, position);
        return true;
    }

    /// <summary>
    /// Manual cycle (upstream "Cycle" verb): rack the gun and eject the live round instead of firing it.
    /// Upstream marks the verb Disabled at zero rounds (`SharedGunSystem.Ballistic.cs:207-213`), so an empty
    /// chamber must not rack at all — check the count BEFORE playing the rack.
    /// </summary>
    public bool Cycle(Vector2 position)
    {
        if (Time.timeScale == 0f || shells == 0) return false;
        FiringSoundEffect.Play(rackSound, position);
        shells--;
        Eject(liveShellPrefab, position);
        FiringSoundEffect.Play(ejectSound, position);
        return true;
    }

    /// <summary>
    /// Unloads every remaining cartridge as a live shell on the floor. Upstream has no separate
    /// unload verb for a cyclic BallisticAmmoProvider, so this repeats the ManualCycle ejection
    /// until the chamber is empty: it never invents ammo, it only ejects what is loaded.
    /// Returns how many shells came out.
    /// </summary>
    public int Unload(Vector2 position)
    {
        if (Time.timeScale == 0f) return 0;
        int ejected = 0;
        while (shells > 0)
        {
            shells--;
            Eject(liveShellPrefab, position + new Vector2(.22f * ejected, -.1f * ejected));
            ejected++;
        }
        if (ejected > 0)
        {
            FiringSoundEffect.Play(rackSound, position);
            FiringSoundEffect.Play(ejectSound, position);
        }
        return ejected;
    }

    static void Eject(GameObject prefab, Vector2 position)
    {
        if (prefab != null) Instantiate(prefab, position + new Vector2(.25f, -.3f), Quaternion.identity);
    }
}
