# Melee combat: bat swings and charged attacks

Reference for the melee damage path in `Assets/Scripts/Combat/`. Written for kanban `t_6564bdd2`.

## What the source says, and what is ours

The baseball bat itself is ported from Frontier Station 14
(`Resources/Prototypes/Entities/Objects/Weapons/Melee/baseball_bat.yml`, entity `BaseBallBat`):

| Property | Frontier value | Where |
|---|---|---|
| Damage | `Blunt: 10`, `Structural: 5` | `:12-15` |
| `soundHit` | `collection: MetalThud` | `:16-17` |
| `UseDelay.delay` | `1` s | `:43-44` |
| Wield bonus | `Blunt: +5`, `Structural: +10` | `:19-23` |
| Swing sound | `MeleeWeaponComponent.SwingSound`, default `/Audio/Weapons/punchmiss.ogg` | `Content.Shared/Weapons/Melee/MeleeWeaponComponent.cs:143` |

**Charged melee does not exist in Frontier.** A repo-wide grep for `ChargedMelee|ChargeMelee|MeleeCharge`
across `Content.Shared`, `Content.Server` and `Resources/Prototypes` returns zero hits. What Frontier has on
gun frames is `AltFireMelee` — a *right-click* alternate attack with `AltFireAttackType { Light, Heavy, Disarm }`,
not a hold-to-charge. So the charged barrel is Dan's own mechanic, and the numbers below are **project tuning,
not parity**. Nothing here claims otherwise.

Unity also does **not** use Frontier's `Blunt 10 / Structural 5`. The bat is
`Assets/Resources/WorldItems/BaseballBatDefinition.asset` with `meleeDamage: 18`, which is a project-tuned
value chosen for this game's health pools. Do not present 18 as derived from Frontier.

## Ordinary swing

One press of primary attack in combat mode swings the bat over `meleeSwingDuration` (0.24 s) through
`meleeSwingArc` (120°) centred on the aim direction.

Order of events, all in `WeaponController.Swing`:

1. Player sprites are captured and the lunge begins (`AnimatePlayerLunge`).
2. The **swing clip** plays once, immediately, whether or not anything is hit. This matches Frontier, which
   plays `SwingSound` on every melee attack so a whiff is still audible.
3. The bat sprite sweeps from `aim + arc/2` to `aim − arc/2`.
4. At 45 % through the swing the **impact query** runs exactly once (`ApplyMeleeHit`).
5. The **impact clip** plays once if at least one body took damage.

### Why damage is applied exactly once

`ApplyMeleeHit` runs on a single frame per swing, gated by a `hitApplied` flag that is set before the call.
Inside it, `Physics2D.OverlapBoxAll` returns every collider on every body, so a target carrying a
`BoxCollider2D` **and** a `CircleCollider2D` comes back twice. A `HashSet<Rigidbody2D> damagedBodies` makes
the second and later colliders of the same body no-ops. A body that took no damage (dead, or no `Health`) is
never added to the set, so it cannot suppress another body's hit.

The same rule applies to the unarmed punch (`UnarmedCombat.Punch`), which previously had no such set and
therefore dealt a two-collider target double damage. The punch's audio also used to fire whenever *any*
collider overlapped — including the player's own body — so it now requires at least one damaged target.

### Misses

A miss deals no damage and plays no impact clip; only the swing clip is heard. Note that the melee box is
centred on the **player** along the aim vector, not on the cursor — so aiming at empty air beyond the bat's
reach still hits anything inside the box. A genuine miss requires nothing damageable in the box.

## Charged attacks

Both the bat (`WeaponController`) and the fist (`UnarmedCombat`) use the same contract. The values are
`[SerializeField]` so they are editable in the Inspector without a code change.

### Thresholds

| Field | Bat (`WeaponController`) | Punch (`UnarmedCombat`) | Meaning |
|---|---|---|---|
| `minimumChargeTime` | 0.25 s | 0.25 s | below this a release is an ordinary strike |
| `chargeFullTime` | 1.0 s | 1.0 s | at or above this the charge is full |
| `chargedDamageMultiplier` | 2.0 | 2.0 | damage ×1 → ×2 |
| `chargedKnockbackMultiplier` | 2.5 | 2.5 | knockback ×1 → ×2.5 |
| `chargedArcBonus` | 0.3 | — | swing arc ×1 → ×1.3 |
| `chargedLungeBonus` | 0.25 u | 0.18 u | extra sprite translation |
| `chargedEffectScale` | — | 1.6 | punch FX scale ×1 → ×1.6 |

The charge fraction is `clamp01((held − minimumChargeTime) / (chargeFullTime − minimumChargeTime))`, so it is
`0` at or below the threshold and `1` at `chargeFullTime`.

### The threshold lives in two places, and they must agree

`minimumChargeTime` is enforced twice:

- **Input.** The `Primary Attack` action in `Assets/Settings/Input/InputSystem_Actions.inputactions` declares
  `"interactions": "Tap,SlowTap(duration=0.25)"`. `SlowTapInteraction` only reports `performed` (a charged
  release) once its own `duration` has elapsed, and reports a normal `Tap` otherwise.
- **Code.** `ChargeFraction` returns 0 below `minimumChargeTime`.

Before this card the action declared a bare `SlowTap`, which falls back to
`InputSettings.defaultSlowTapTime` = **0.5 s**. So the code documented a 0.25 s threshold while the input
layer silently enforced 0.5 s, and a hold between the two resolved as an ordinary strike. `BaseballBatCombatTest`
now parses the action's interaction string and asserts the two numbers match, so the mismatch cannot silently
return.

### Press / hold / release

| Input | Result |
|---|---|
| Press and release quickly (`Tap`) | ordinary strike, immediately, at full damage ×1 |
| Press and hold past `minimumChargeTime`, release before `chargeFullTime` | charged strike, damage interpolated between ×1 and ×2 |
| Press and hold past `chargeFullTime` | fully charged strike at ×2 damage, ×2.5 knockback |
| Press, hold, and leave combat mode before release | charge is cancelled; the release applies nothing |
| Press and hold, then press secondary (shove) | charge is cancelled by the shove; no charged strike follows |
| Release while the attack cooldown is running | refused — the cooldown already consumed that input |

There is no "weak charge": holding for less than `minimumChargeTime` is an ordinary strike at ×1, not a
partial multiplier. And an early release never stacks a second hit on top of the tap that already resolved.

### Observable effects of a charged attack

The point of a charged attack is that the player can see and hear it is different:

- **Bat:** the swing arc widens by `chargedArcBonus` and the player-sprite lunge travels `chargedLungeBonus`
  further, so a charged swing visibly covers more ground than a jab. The bat sprite itself is still the item
  icon sweeping through the arc.
- **Punch:** the lunge travels further and the impact FX instantiates at `chargedEffectScale` (1.6×) — the
  fist's only visual, so it doubles as the charged tell.
- **Charge build-up:** `ActorFlash` reads `WeaponController.ChargeFraction01` and drives the sprite
  `_FlashAmount` shader property. Below the threshold it shows a slow half-brightness pulse (something is
  winding up); above it the glow locks to the actual charge level, so the player can see the attack has
  become charged before letting go.
- **Movement:** `PlayerMovement` already slows the player to 35 % while `WeaponController.IsCharging`.

### Cooldown and cancellation

`meleeCooldown` (bat 0.55 s, punch `attackCooldown` 1 s) blocks a new attack. The cooldown starts when the
swing begins, not when it ends, so it also prevents a duplicate release from a held-then-jiggled button.

Cancellation happens on:

- leaving combat mode (`ActionManager.OnToggleCombat` passes `CancelCharge`),
- the pointer moving over a UI panel, or the game being paused (`OnPrimaryAttack`'s guard),
- switching hands, releasing or dropping the item (`WeaponController.OnHandChanged` /
  `OnHeldItemChanged` → `CancelWeaponState`), which also stops the swing visual and restores the sprite
  baseline so the player never gets stuck in a lunged pose,
- pressing secondary attack (shove).

Interruption is a clean discard, not a banked charge: after a cancel, a release produces nothing.

## Audio

Clips are Frontier's own, imported byte-identical into `Assets/Audio/SS14/Melee/`:

| File | Upstream | Licence |
|---|---|---|
| `punchmiss.ogg` | `Resources/Audio/Weapons/punchmiss.ogg` | CC-BY-SA-3.0 (tgstation) |
| `metal_thud1/2/3.ogg` | `Resources/Audio/Effects/metal_thud*.ogg` | CC-BY-SA-3.0 (CM-SS13 at `84dc4825`) |

They are referenced from the **weapon definition** (`meleeSwingSound`, `meleeHitSounds`) rather than from the
player, matching Frontier, where both live on `MeleeWeaponComponent`. Per-file provenance and sha256 are in the
`.source-meta.json` files beside each clip, and the attribution notice is appended to
`Assets/Resources/WorldItems/ATTRIBUTION.txt`.

The impact set is three clips; `PlayHitSound` rotates through them per hit so a fight does not machine-gun one
sample, and raises volume slightly for a multi-target swing (capped at 1.0).

`WeaponController.SwingSoundsPlayed` / `HitSoundsPlayed` / `SwingsStarted` are diagnostic counters incremented at
the exact `PlayOneShot` call, so the self-test proves a clip actually started rather than merely that a field
is populated.

## Verification

`--baseball-bat-self-test` (wired through `BaseballBatSpawner`) runs the executable acceptance test in a real
player build. It asserts, among others:

- the input `SlowTap` duration equals `minimumChargeTime`,
- one swing damages a two-collider target exactly once (100 → 82, then still 82 during cooldown, then 64 after),
- a swing with nothing in the box plays the swing clip once and **no** impact clip,
- a full charge deals exactly ×2 once (100 → 64: 36, not 18, not 72),
- an early release is an ordinary 18-damage strike,
- a 0.35 s hold registers as charged (damage strictly between 18 and 36) — the behavioural proof that the
  input threshold is 0.25 s and not a stale 0.5 s,
- leaving combat mid-charge cancels it and applies no damage,
- a fully charged punch deals exactly 20 once, and an early punch release exactly 10,
- shove visuals, sorting order, weapon switching and the unarmed fallback still behave.
