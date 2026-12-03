# Authored exploration loot points (kanban t_6743f076)

Populating an exploration map with food, water, junk and weapons is now a data edit, not a code change.

- **Loot families** — `LootCategory.cs`: `Food`, `Water`, `Junk`, `Weapon`.
- **What can drop, and how often** — a `LootPool` asset. Inspector-editable, weighted, one amount range per entry.
- **Where it drops** — a `LootLayout_<SceneName>` asset: the authored, movable list of spawn positions for one map.
- **Who rolls it** — `LootSpawner`, once per scene load. It materialises one `LootSpawnPoint` per authored position,
  snaps it to a legal floor cell, then spawns the rolled items.

## Where things live

| Asset | Path |
| --- | --- |
| Shared pool | `Assets/ScriptableObjects/Resources/ExplorationLoot.asset` |
| Per-map layout | `Assets/Resources/Loot/LootLayout_<SceneName>.asset` |
| Item definitions | `Assets/Resources/WorldItems/*Definition.asset` |
| World prefabs | `Assets/Resources/WorldItems/*.prefab` |

A scene gets loot **only** if `Resources/Loot/LootLayout_<SceneName>.asset` exists, so the hub, menu and loading
scenes are excluded without a hard-coded list.

## Current weapon rates (weapons and ammunition)

All weights live in **one place**: `Assets/ScriptableObjects/Resources/ExplorationLoot.asset` → `entries`. The table below is a
read of that file (`python3 loot_rates.py` in the verification bundle re-prints it from the asset). `weight` is
relative within the whole table; `chance/roll` is `weight / total weight`, i.e. the odds a single random roll
picks that entry.

| Item | weight | chance per roll | amount |
| --- | --- | --- | --- |
| Baseball bat | 1 | 10.10% | 1 |
| Proto-kinetic accelerator | 0.5 | 5.05% | 1 |
| Double-barrel shotgun | 0.35 | 3.54% | 1 |
| **Shell (.50 buckshot)** | **0.05** | **0.51%** | 2 |

Total table weight is 9.9, so shells are **7x rarer than the rarest other entry** and **20x rarer than the bat**.

**Shells are deliberately super rare.** A shell entry only ever lands on a *random* roll, so at one shell entry
per roll the practical rate per map visit is: DebugArena ≈ 4% of visits, LargeExploreArena ≈ 6%, LargeBattleArena
≈ 5% (≈ 0.08-0.13 shells per visit). To retune, change `weight` on the shell entry in
`ExplorationLoot.asset` — nothing else reads it, and `0` disables shells in loot entirely without touching code.

The bat and the shotgun are already obtainable through the same pool, so there is no second placement path for
them: the bat is also a HomeShip starter item (`BaseballBatSpawner`) and the shotgun has its own authored pickup
with two spare shells (`DoubleBarrelShotgunSpawner`). The pool is what makes them findable **on expedition maps**
as well; it does not duplicate the HomeShip placements.

## Edit an existing map

1. Open `Assets/Resources/Loot/LootLayout_<SceneName>.asset` in the inspector.
2. **Move a point:** change `position` (x, y in map world space). It does not have to be pixel-perfect — the
   spawner snaps each point to the nearest floor cell that is not a wall, is outside the parked HomeShip's
   footprint, and is walkable from the player's arrival cell. `note` is the label you see in the spawner log.
3. **Add a point:** `points` → `+`. Give it `position`, `note`, `minRolls`/`maxRolls` (1–2 is the usual spread).
   Set `spawnChance` to `1` for an always-active point, `0.5` for 50%, or any value from `0` to `1`.
4. **Retune the odds:** open the layout's `defaultPool` (`ExplorationLoot`) and change `weight`, or
   `minAmount`/`maxAmount`, per entry. Weight is relative within the table; `0` disables an entry without
   deleting it. A single point can use a different pool via its `poolOverride`.
5. `guaranteedCoverage` (only the "spawn room, guaranteed coverage" point uses it) spawns **one item of every
   family** in addition to the random rolls. That is what makes all four families provably obtainable on a map
   while the other points stay genuine random rolls.

### Where a point's position actually lives (read this before moving a marker)

**The `LootLayout_<SceneName>.asset` is the source of truth. Nothing is authored in the `.unity` scene files.**
That is deliberate: it keeps the approved map geometry, the HomeShip airlocks and the docking work out of a
loot change, and it means a loot edit can never corrupt a scene.

* The `LootSpawnPoint` GameObjects you see under `[Loot] <SceneName>` while the game is **running** are created by
  `LootSpawner` at scene load. They are a live visualisation of the layout's points (and of the snapped cell each
  one resolved to) — they are **runtime-only**. Dragging one during Play does not persist; it is discarded when
  the scene unloads, exactly like any other runtime-spawned object.
* To **move** a point, change its `position` in the layout asset (drag the x/y fields, or use the asset's vector
  field). The spawner reads that value on the next scene load, snaps it to a legal floor cell and logs the point
  it resolved to.
* To **add** a point, add an entry to `points` (step 3 above). To **remove** one, delete the entry; to temporarily
  disable it without losing its settings, set `spawnChance` to `0`.
* Moving a point does not need pixel-perfect accuracy: the snap step resolves it to the nearest legal cell and
  reports the result in the spawner log (`[Loot] <scene> | point <note> ... world(x,y)`), so if a point lands
  somewhere you did not intend, the log tells you the cell it actually used.

If you want to place points by dragging in the Scene view instead, say so and that can be added as an
`Assets/Editor` tool that writes back into this asset — it is not implemented today, and the runtime markers must
not be treated as a substitute for it.

## Add a new loot item

1. Drop the sprite in `Assets/Resources/WorldItems/` and import it as a **Sprite (2D and UI)**, 32 pixels per
   unit, point filter, no mipmaps (that is how water-bottle.png, canned-meat.png and scrap-metal.png are set).
   Record the source and licence in `Assets/Resources/WorldItems/ATTRIBUTION.txt`.
2. Create an `ItemDefinition` asset in `Assets/Resources/WorldItems/` (`Create > NTExpedition > ...` or duplicate
   an existing one): set `itemName`, `itemIcon` (the sprite), `itemDimensions` and `itemWeight`.
3. Create the world prefab in `Assets/Resources/WorldItems/` with a `SpriteRenderer` plus
   `ItemComponent.definition` pointing at the new definition. `PlayerLoadoutCarry` and `LootSpawner` both resolve
   prefabs from this folder by definition name, so a prefab here is immediately carry-able **and** lootable.
4. Add an entry to the pool: pick the `category`, set `item` to the new definition, and give it a `weight`.

No code change is needed for a new item.

## Rules the spawner enforces (and logs)

* One roll per point **per scene load**. The spawner only subscribes to `SceneManager.sceneLoaded`; there is no
  second "also do it now" call, so enabling/re-entering cannot duplicate items.
* Spawned items are rooted under `[Loot] <SceneName>` **in the map scene**, so `LoadSceneMode.Single` destroys
  leftover loot with the map. Loot left behind never travels; loot you carry (hands, crate, drag) travels through
  the existing `PlayerLoadoutCarry` path. Because the root is not a child of the ship, the HomeShip cargo capture
  ignores it.
* Re-entering a map is a new load, so the points roll again — fresh loot, not a duplicate of the old.
* Every point is checked for: floor tile present, wall tile absent, outside the parked ship, walk-reachable from
  the player's arrival cell. Failures are logged as `AUTHORING ERROR` rather than silently spawning nothing.
* **One point, several items — each one separately collectible.** Item colliders are 0.35-radius circles, so two
  items closer than 0.7 share one pointer target and only the first can ever be hovered (the rest would be
  un-clickable no matter how carefully the cursor is placed). The items rolled for one point are therefore laid
  out on a nearest-first 0.78 grid around it: every copy gets its own legal, separated slot. If a point is boxed
  in and no free slot is left, the nearest legal slot is reused and the point line says
  `sharedSlots=<n>` (0 = every item has its own slot). The line also carries `placed=<n>` so the number of
  physical items a point produced is visible at a glance.

## Deterministic rolls for evidence/tests

Pass `--loot-seed=<int>` on the command line. Each map then rolls as a pure function of `(seed, scene name)`, so
the same seed reproduces the same roster in a different process and different seeds differ. Without the flag the
seed comes from the clock and is logged. There is no player-facing seed UI.

Log lines to grep: `[Loot]` (summary + per-point detail).
