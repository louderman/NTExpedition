using UnityEngine;

[CreateAssetMenu(menuName = "NTExpedition/Items/Item Definition")]
public class ItemDefinition : ScriptableObject
{
    [SerializeField] string itemName;
    [SerializeField] Sprite itemIcon;
    [SerializeField] Vector2Int itemDimensions = Vector2Int.one;
    [SerializeField] Vector2Int[] occupiedCells;
    [SerializeField] float itemWeight;
    [Header("Melee weapon (optional)")]
    [SerializeField] bool isMeleeWeapon;
    [SerializeField] MeleeWeaponSettings meleeSettings;
    [SerializeField, Min(0f)] float meleeDamage = 18f;
    [SerializeField, Min(0.1f)] float meleeRange = 1.5f;
    [SerializeField, Min(0.05f)] float meleeCooldown = 0.55f;
    [SerializeField, Range(10f, 220f)] float meleeSwingArc = 120f;
    [SerializeField, Min(0.05f)] float meleeSwingDuration = 0.24f;
    [SerializeField, Min(0f)] float meleeKnockback = 0.8f;
    [SerializeField] float meleeSpriteAngle = 90f;
    // Frontier keeps melee audio on the weapon prototype, not on the player:
    //   MeleeWeaponComponent.SwingSound  (Content.Shared/Weapons/Melee/MeleeWeaponComponent.cs:143)
    //   MeleeWeaponComponent.soundHit    -> MetalThud for the baseball bat (baseball_bat.yml:16-17)
    // The swing clip plays on every swing including a whiff; the hit clips play once per target that
    // actually took damage.
    [Header("Melee audio (optional)")]
    [SerializeField] AudioClip meleeSwingSound;
    [SerializeField] AudioClip[] meleeHitSounds;
    // Back-slot bag (kanban t_072618ed): a bag item can be equipped in the HUD backpack slot and owns its own
    // storage grid of bagCapacity cells. The grid lives on each bag INSTANCE (an InventoryContainer on the bag's
    // GameObject), so two bags of the same definition never share contents.
    [Header("Bag (optional)")]
    [SerializeField] bool isBag;
    [SerializeField] Vector2Int bagCapacity = new Vector2Int(4, 3);
    // Two-handed wield (kanban t_e3f9cbfe). This is the ONE authoritative flag for "can be gripped with both
    // hands": the hand system reserves the offhand with it, the HUD prints "Wielding <name>" in BOTH status
    // bars from it, and a weapon that requires a grip (the double-barrel shotgun) refuses to fire without it.
    // It is deliberately on the item, not on the weapon component, so a melee item (the baseball bat) is
    // wieldable through exactly the same path as a gun.
    [Header("Two-handed wield (optional)")]
    [SerializeField] bool twoHanded;
    [Tooltip("Name used by the HUD's \"Wielding <name>\" line while this item is gripped two-handed. The authored " +
             "itemName stays the normal held-item label; this exists because an 80 px status bar cannot render " +
             "\"Wielding Double-barrel shotgun\" without ellipsising it. Empty = use itemName.")]
    [SerializeField] string shortName;
    [Tooltip("Extra melee damage applied while this item is wielded two-handed. Frontier's baseball bat gains " +
             "Blunt +5 / Structural +10 on wield (baseball_bat.yml:19-23); this port has a single damage number, " +
             "so the adaptation uses the primary type's +5 and the Structural modifier has no Unity equivalent.")]
    [SerializeField] float wieldedDamageBonus;
    public bool TwoHanded => twoHanded;
    public string ShortName => string.IsNullOrEmpty(shortName) ? itemName : shortName;
    public MeleeWeaponSettings MeleeSettings => meleeSettings;
    public float WieldedDamageBonus => meleeSettings is BatSettings bat
        ? MeleeDamage * (bat.twoHandedDamageMultiplier - 1f)
        : wieldedDamageBonus;
    public bool IsBag => isBag && bagCapacity.x > 0 && bagCapacity.y > 0;
    public Vector2Int BagCapacity => bagCapacity;
    public string ItemName => itemName;
    public Sprite ItemIcon => itemIcon;
    public Vector2Int ItemDimensions => itemDimensions;
    public float ItemWeight => itemWeight;
    public bool IsMeleeWeapon => isMeleeWeapon;
    public float MeleeDamage => meleeSettings?.damage ?? meleeDamage;
    public float MeleeRange => meleeSettings?.attackRange ?? meleeRange;
    public float MeleeCooldown => meleeSettings?.attackCooldown ?? meleeCooldown;
    public float MeleeSwingArc => meleeSwingArc;
    public float MeleeSwingDuration => meleeSwingDuration;
    public float MeleeKnockback => meleeSettings?.knockback ?? meleeKnockback;
    public float MeleeSpriteAngle => meleeSpriteAngle;
    public AudioClip MeleeSwingSound => meleeSwingSound;
    public AudioClip[] MeleeHitSounds => meleeHitSounds;

    // Optional explicit footprint allows L/corner shapes; empty means a rectangle.
    public GridCell[] GetFootprint()
    {
        if (occupiedCells != null && occupiedCells.Length > 0)
        {
            var shape = new GridCell[occupiedCells.Length];
            for (int i = 0; i < shape.Length; i++) shape[i] = new GridCell(occupiedCells[i].x, occupiedCells[i].y);
            return shape;
        }
        if (itemDimensions.x <= 0 || itemDimensions.y <= 0) return new GridCell[0];
        var cells = new GridCell[itemDimensions.x * itemDimensions.y];
        for (int y = 0; y < itemDimensions.y; y++)
            for (int x = 0; x < itemDimensions.x; x++) cells[y * itemDimensions.x + x] = new GridCell(x, y);
        return cells;
    }
}
