# Mob attack feedback: wind-up, lunge, single strike, recovery

Reference for the mob melee feedback in `Assets/Scripts/Actors/MobAttackFeedback.cs`.
Written for kanban `t_87ffd067`.

## The problem

Before this card a mob dealt damage by touching the player: `MobContactDamage` raised the shared
`OnPlayerDamaged` channel from `OnCollisionStay2D` every `interval` (1 s), 10 damage each time. HP
dropped with no telegraph, no movement and no beat, so a fight read as "I am standing next to a thing
and bleeding".

The player already had the answer: `UnarmedCombat.Punch` moves the suit/helmet sprites toward the
target over two 0.1 s legs (`PlayShoveAnimation` → `AnimateMoveSprite`) and plays an impact clip only
when something actually took damage. This card reuses that shape rather than inventing an animation
framework.

## Decision: contact stays the trigger, the strike becomes the timing

The card asked us to decide and document whether the lunge replaces contact damage. **It does not.**

`MobContactDamage` remains the single owner of mob damage, with the same value (10), the same channel
(`OnPlayerDamaged` → `IntGameEventListener` → `ExpeditionerStateController.ApplyDamage`) and the same
interval (1 s). What changed is *when* it fires: it no longer fires on its own timer while a
`MobAttackFeedback` sits on the mob. `MobAttackFeedback` calls `MobContactDamage.ApplyBurst()` exactly
once, on its strike frame, and only while the mob is genuinely overlapping the player.

Why that shape and not "the lunge is the hitbox":

| Concern | Contact-gated strike | Lunge-as-hitbox |
|---|---|---|
| Damage numbers / stats | unchanged by construction | would need re-validation |
| Reach | unchanged: the 0.3 u lunge happens inside an overlap that already exists | grows, so a wall could be hit through |
| A whiff | impossible to bank: contact must be present at the strike frame | needs a new hit query to be fair |
| Animation truthfulness | the mob can only lunge at something it is touching | can lunge at empty air |

The only behavioural change is a `windupDuration` (0.22 s) delay between touching and the damage
landing, which is the telegraph the card asks for. Damage per second is unchanged because the 1 s
interval is untouched: a mob standing in the player still costs 10 HP per second.

A mob with no `MobAttackFeedback` (for example one authored later, or a fixture) still damages on
contact exactly as before, because `MobContactDamage` keeps its original path when no feedback
component is present.

## The three phases

| Phase | Duration | What is visible | Damage |
|---|---|---|---|
| Wind-up | `windupDuration` 0.22 s | sprite pulls back 0.09 u along the attack axis and stretches 1.10× vertically | none |
| Strike | forward leg `lungeLegDuration` 0.1 s | sprite lunges 0.3 u toward the player, squash released; swing clip plays | exactly one burst on the frame the lunge arrives |
| Recovery | back leg 0.1 s, then the rest of `interval` | sprite returns to its exact captured resting pose, then idles | none; `ApplyBurst` refuses until the interval elapses |

If the player breaks contact during the wind-up the attack is aborted and deals nothing. `WindupsAborted`
counts those, so an aborted attack is observable rather than silently dropped.

## Why the contact gate is a query, not only a callback

`OnCollisionStay2D` stops being reported once a `Rigidbody2D` inside the player goes to sleep. A mob
resting in the player's face would then stand there doing nothing — which is the bug this card exists to
fix, in a new costume. `MobAttackFeedback.IsTouchingPlayer` therefore falls back to an
`OverlapBoxAll` over the mob's own collider bounds. It asks the same question the collision callback
answers, still requires a real overlap (so a wall still blocks it), and keeps the component working
when the physics bodies are asleep. The callback path is kept as the cheap case.

## What the animation is allowed to touch

Only the child `SpriteRenderer`'s `localPosition` and `localScale`. The baseline is captured at `Awake`
and restored exactly on completion or abort.

- `MobMovement` pathing is untouched — its `linearVelocity` writes are not interfered with, and the
  request to hold still is `HoldPosition`, the existing mechanism.
- Shove recoil rotates the same sprite (`AnimateRotateSprite`), so the baseline is re-captured at the
  start of each attack and a shove interrupts the attack outright (`movement.Interrupted`).
- The mob `Animator` drives only `m_Sprite` (RSI frame animation), so local position/scale are free,
  exactly as the player's suit/helmet renderers are for the punch.

## Audio

| Cue | Clip | Upstream | Licence |
|---|---|---|---|
| Swing / whiff | `Assets/Audio/SS14/Melee/punchmiss.ogg` | Frontier `Resources/Audio/Weapons/punchmiss.ogg` | CC-BY-SA-3.0 (tgstation) |
| Impact set | `Assets/Audio/SS14/Melee/metal_thud1/2/3.ogg` | Frontier `Resources/Audio/Effects/metal_thud*.ogg` | CC-BY-SA-3.0 (CM-SS13 at `84dc4825`) |

Both sets were already imported and attributed for the player's bat in the melee repair card; nothing
new was downloaded. They are referenced from the component's serialized fields, not from a mob item
definition, because mobs carry no `ItemDefinition` (Frontier keeps `SwingSound`/`soundHit` on
`MeleeWeaponComponent`, which a mob does not have).

Ordering follows Frontier's melee contract: the swing clip plays on every attack, hit or miss; the
impact clip plays only when a body actually took damage. A strike that resolves with nothing
damageable is a miss and is silent beyond the swing.

## Verification

`--mob-feedback-self-test` (a `RuntimeInitializeOnLoadMethod`, so it never runs in normal play) drives
the real production chain on a controlled fixture:

- contact starts a wind-up; the telegraph pulls and squashes the sprite and deals nothing;
- one strike lands once, raises the channel once, deals the existing 10 damage, and the player's
  `Health` drops by exactly that one hit through the real `IntGameEventListener` → `ApplyDamage` path;
- the recovery beat starts no second strike and deals no duplicate damage, then the next strike lands
  after the existing interval (two strikes = 20 damage total);
- a target that leaves during the wind-up aborts the attack and takes nothing;
- with the target out of reach no attack begins at all;
- the sprite returns to its exact resting position and scale; the mob stays alive and un-stunned.

`MobAttackFeedbackVerification.CheckAssets` (batchmode) covers what a self-built fixture cannot: it
loads the Hugger prefab and every mob carrying contact damage in the four arena scenes, asserts the
prefab stats are still 10 damage / 1 s / 50 HP / 0.6 speed, that each mob has a `MobAttackFeedback`
and a sprite child to animate, and that the swing and three impact clips are actually assigned.
