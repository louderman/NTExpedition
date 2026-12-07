using System;
using UnityEngine;

// Kanban t_6743f076 (NTExpedition: authored exploration loot points).
//
// An inspector-editable, weighted table of loot. One asset is shared by every authored spawn point unless a
// point overrides it. Deliberately small - a weight and an amount range per entry, no nesting, no conditions
// and no procedural framework - because that is all the variety this milestone needs. Adding another item to
// a family is adding one entry here; nothing else has to change.
[CreateAssetMenu(menuName = "NTExpedition/Loot/Loot Pool", fileName = "LootPool")]
public class LootPool : ScriptableObject
{
    [Serializable]
    public class Entry
    {
        public LootCategory category;

        [Tooltip("The shared ItemDefinition. The world prefab is resolved from it through Resources/WorldItems " +
                 "(the same lookup PlayerLoadoutCarry uses), so any item that already travels with the player can " +
                 "be dropped into loot with no code change.")]
        public ItemDefinition item;

        [Tooltip("Relative chance of this entry being picked. 0 disables the entry without deleting it.")]
        [Min(0f)] public float weight = 1f;

        [Tooltip("How many copies of the item a single roll of this entry produces.")]
        [Min(1)] public int minAmount = 1;
        [Min(1)] public int maxAmount = 1;
    }

    public virtual float OptionalSpawnProbability => 1f;

    [SerializeField] private Entry[] entries = new Entry[0];

    public Entry[] Entries => entries ?? Array.Empty<Entry>();
    public bool IsEmpty => Entries.Length == 0;

    /// <summary>Weighted pick over the whole table. Returns null only when the table is empty or all weights are 0.</summary>
    public Entry Roll(System.Random rng)
    {
        return Roll(rng, null);
    }

    /// <summary>Weighted pick restricted to one family, for a point that guarantees coverage of that family.</summary>
    public Entry RollIn(LootCategory category, System.Random rng)
    {
        return Roll(rng, category);
    }

    Entry Roll(System.Random rng, LootCategory? only)
    {
        var all = Entries;
        float total = 0f;
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] == null || all[i].item == null || all[i].weight <= 0f) continue;
            if (only.HasValue && all[i].category != only.Value) continue;
            total += all[i].weight;
        }
        if (total <= 0f) return null;

        double pick = rng.NextDouble() * total;
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] == null || all[i].item == null || all[i].weight <= 0f) continue;
            if (only.HasValue && all[i].category != only.Value) continue;
            pick -= all[i].weight;
            if (pick <= 0d) return all[i];
        }
        // Floating-point tail: fall back to the last eligible entry rather than returning null.
        for (int i = all.Length - 1; i >= 0; i--)
        {
            if (all[i] == null || all[i].item == null || all[i].weight <= 0f) continue;
            if (only.HasValue && all[i].category != only.Value) continue;
            return all[i];
        }
        return null;
    }

    /// <summary>How many copies this entry yields on this roll (inclusive range; swapped bounds are tolerated).</summary>
    public static int AmountFor(Entry entry, System.Random rng)
    {
        int lo = Mathf.Min(entry.minAmount, entry.maxAmount);
        int hi = Mathf.Max(entry.minAmount, entry.maxAmount);
        lo = Mathf.Max(1, lo);
        hi = Mathf.Max(lo, hi);
        return hi == lo ? lo : rng.Next(lo, hi + 1);
    }
}
