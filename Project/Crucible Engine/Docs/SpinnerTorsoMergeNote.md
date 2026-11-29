# Merge note: the Spinner set and your Spinner torso ability

**For:** the teammate who owns the Spinner torso's ability, and the Claude helping them merge.

**What this is:** information only. How to merge is your call. This note explains what our branch changed around parts and abilities, where that is likely to meet your torso code, and what your torso needs so its ability works as usual after the merge.

## Short version

- **Head and legs:** our branch adds the set's **Shield head** (dome) and **Big Ball legs** (speed boost), with their abilities.
- **Torso:** it adds a **`spinner_torso` part with stats only, and no ability**. The torso's ability is yours. We built a spin prototype and then removed it completely, so nothing of ours runs on Ctrl for this torso.
- **Menu:** two of the main menu's torso slots now pick `spinner_torso`.
- **Hooking yours up:** your ability needs to be reachable from that part id, or the slots need pointing at your id (see "Making your torso ability work after the merge").

Full design notes for our side are in [SpinnerSet.md](SpinnerSet.md).

## What our branch changed

### Part catalogue: `Assets/Scripts/Player/MechLoadout.cs`

- **`MechAbilityKind`** is now `{ None, DamageAmp, Heal, Jump, SpeedBoost, Dome }`. We **appended** `SpeedBoost` and `Dome`, and there is no `Spin` value (ours was removed). If you add your own value, this enum line will probably conflict. Any order is fine: the values are not saved anywhere, and parts refer to them in code only.
- **New `MechPartDef` field `CooldownAfterEffect`** (bool, default false):
  - **false** (Unity's rule, every older part): the cooldown runs during the effect.
  - **true:** the cooldown starts when the effect ends.

  The design for this set says all three parts work this way, including the torso. Whether your torso uses it is up to you.
- **New catalogue entries:**
  - **`spinner_torso`:** `Health = 150`, `Speed = -4`, and no `Ability`, cooldown or duration. Its comment says the ability is a teammate's.
  - **`shield_head`:** Dome, power = 12 m radius, 10 s duration, 10 s cooldown, `CooldownAfterEffect`.
  - **`big_ball_legs`:** SpeedBoost, power 70%, 5 s duration, 4 s cooldown, `CooldownAfterEffect`.
- **`MechAbility` additions** (existing behaviour unchanged):
  - `ActiveRemaining(now)`.
  - `CooldownAfterEffect`.
  - `IsWaitingForEffect(now)`: the effect runs and its cooldown hasn't started.
  - `EndEffect(now)`: stops a running effect. For a `CooldownAfterEffect` part, the cooldown starts from that moment.
  - `ConfirmActivation` sets `readyAt` to `activeUntil + Cooldown` when `CooldownAfterEffect` is on.
- **`MechWeapon.TryAttack`** is unchanged. Our prototype briefly added a "free shot" parameter, and it was removed.

### The player: `MechPlayer.cs` and the new `MechSetAbilities.cs`

`MechSetAbilities.cs` is a new partial of `MechPlayer`. It holds the dome, the speed boost, and the Inspector fields:

- `shieldDomePrefab` and `shieldDomeFollows` (default true);
- `speedBoostSound` / `speedBoostVolume`;
- `domeSound` / `domeVolume`.

`MechPlayer.cs` hooks it in at these points. Edits of yours near them are where conflicts are likely:

- **`RequestAbility`:** after `ConfirmActivation` succeeds and the existing Jump / Heal / DamageAmp handling, one line runs before the `AbilityActivated` event:
  ```csharp
  StartSetAbility(ability);
  ```
  It only handles `SpeedBoost` and `Dome`; any other kind passes through untouched.
- **`OnUpdate`:**
  - Right after the movement block (`if (MechHitStop.IsFrozen(...)) {...} else {...}`) comes `UpdateSetAbilities();`. It moves the dome with the mech and lowers it when it ends.
  - In the dead branch (`if (Health.IsDead) {...}`) comes `EndAbilityEffects(now);`. It calls `EndEffect` on every ability and lowers the dome. If your torso effect should stop on death, it gets that call too: your ability's `IsActive` turns false.
- **`OnDestroy`:** `LowerDome();`.
- **`WalkSpeed`:** now `baseSpeed * speedMultiplier * AbilitySpeedMultiplier`, which is the legs' boost. A torso that changes speed would stack with it.
- **`BuildLoadout` / `StartingPart`:**
  - A menu torso slot can also choose the head and legs (`MenuSetPart`).
  - If the menu set chooses a head, the head part already mounted in the scene is retyped with `MechPart.BecomePart`.
  - The torso still comes from `TorsoSelector.ChosenPartId` as before.
- **`MechRespawn.cs`:** `ClearTemporaryCombatState` calls `EndAbilityEffects(...)` before `ability.Reset()`.
- **Header version note:** a v1.8 line in the history comment.

Nothing in `MechAimModes.cs` or `MechWeaponEffects.cs` changed in the end. The spin prototype edited both, and those edits were reverted. We also left `TryUseWeapon`, `ResolveHit`, `StartMelee`, `UpdateAttacks` and `ConfirmHit` as they were on main.

### HUD: `MechHud.cs`

- **`RefreshPod`, ability branch:** if `ability.IsWaitingForEffect(now)`, the pod is greyed out (`abilityActiveGrey`), with no countdown and no sweep, and the method returns. Otherwise the code is unchanged. A torso with `CooldownAfterEffect = true` gets this for free.
- **`AbilityIcon`:** `shield_head` reuses the head icon and `big_ball_legs` the legs icon. There's no entry for `spinner_torso`, so a torso ability on it would show the faint placeholder until you add an icon case.

### Part swap card: `PartSwapWindow.cs`

The `AbilityName` / `AbilityPower` switches have cases for `SpeedBoost` and `Dome`. If you add your own kind, add a case so the card shows its name.

### Main menu: torso slots

- **`TorsoSlot.cs`:** new optional fields `headPartId` and `legsPartId`. Empty means the mech keeps its own.
- **`TorsoSelector.cs`:** new statics `ChosenHeadPartId` / `ChosenLegsPartId`, set in `Confirm`.
- **Carousel slots** (Main Menu Scene V2, unchanged; only the prefabs changed):

  | Slot | Prefab | Torso | Head | Legs | Set |
  |---|---|---|---|---|---|
  | 1 | `Prefabs/Torsos/Torso Plain` | `golem_torso` | mech's own | mech's own | Specialist |
  | 2 | `Prefabs/Torsos/Torso Ember` | **`spinner_torso`** | mech's own | mech's own | Spinner torso only |
  | 3 | `Prefabs/Torsos/Torso Teal` | **`spinner_torso`** | `shield_head` | `big_ball_legs` | Full Spinner set |
  | 4 | `Prefabs/Torsos/Torso Moss` | `golem_torso` | mech's own | mech's own | Specialist, colour copy |

  The mech's own head and legs are the specialist's: Golem Head and Fast Legs.

### Projectiles and the dome

- **New `Assets/Scripts/Combat/MechProjectileShields.cs`:** a static registry of domes.
- **`MechProjectile.cs`:** a new `shieldable` flag, true for any shot not fired by the player. `Advance` stops such a shot where it crosses a dome.
- **`Enemy/Bolt.cs`:** the same check.
- **The player's own projectiles are never stopped,** so your torso's shots, if it fires any, pass through the dome.

### Assets

- **The dome's look:**
  - `Prefabs/Player/Shield Dome.cprefab`;
  - `Materials/ShieldDome.mat`;
  - `Textures/VFX/ShieldDomeLattice.png` and its compiled `Resources/Textures/VFX/ShieldDomeLattice.bill`.
- **Scenes and prefab:** `shieldDomePrefab` is set on the MechPlayer script in `Prefabs/Mech Player.cprefab` and in Capture, Escort, Liberation (David's mission, added after his merge), PartSwapTestScene, Player Showcase, TutorialMap, VFXTest and Zoo Scene. If your branch also edits the MechPlayer field list in those files, expect small JSON conflicts there. Each is one added field entry.

## Making your torso ability work after the merge

What a torso ability needs in this codebase, so you can check your version against it:

1. **A part id.** The menu's slots 2 and 3 equip `spinner_torso`. Either:
   - give that catalogue entry your ability, or
   - keep your own id and change `partId` in `Prefabs/Torsos/Torso Ember` and `Torso Teal` (their `TorsoSlot`) to it.

   Keep only one `Kind = MechPartKind.Torso` definition for the spinner. `MechPartCatalogue.Find` returns the first match by id.
2. **An `Ability` value on that def.** With `Ability = MechAbilityKind.None` (as ours is now):
   - `RefreshLoadout` gives the socket no `MechAbility`;
   - the HUD hides the Ctrl pod;
   - Ctrl does nothing.

   Once it has a kind, Ctrl calls `RequestAbility(MechSocket.Torso, now)`, which calls `ConfirmActivation` and then your code.
3. **Cooldown / duration.** Set `AbilityCooldown` and `AbilityDuration` on the def. The design sheet says CD 10 s and duration 10 s, with the cooldown starting after the effect. Set `CooldownAfterEffect = true` if you want that rule, and the HUD's grey-while-running behaviour comes with it.
4. **Death and respawn.** `EndAbilityEffects` ends every running ability on death and before a Zoo respawn. If your torso keeps its own state (a spinning visual, timers), reset it when `IsActive` goes false, or hook into the same places.
5. **The QA probe** `Tools/EnemyAIQA/SpinnerSetProbe.cs` **checks that the Spinner torso has no ability** (step 0, "none on the Spinner torso yet"). After your ability lands, that check will fail until it is updated. Change it to expect your kind, or remove it. `TorsoSetsMenuProbe.cs` only checks part ids and isn't affected.

## Optional: what we learned from the removed spin prototype

These are only in case they save you time; your design wins. The prototype was removed and isn't in the repo.

- **Turning the torso.** The torso entity (`"Torso"` under `Legs`) is attached to the legs' `"Hip"` socket, whose frame is Blender's Z-up. Changing its local rotation about Y turns it about the wrong axis. A clean world-up spin that keeps the hip's animation was:
  1. set the local rotation back to rest;
  2. read `Transform.WorldRotation`;
  3. set `WorldRotation = Quaternion.AngleAxis(angle, Vector3.Up) * thatRest`, every frame after movement.

  The head and all weapon mounts are children of `Torso`, so they turn with it. Put the local rotation back when it ends.
- **Hit stop.** Every confirmed hit puts the player in hit stop (`ConfirmHit` → `MechHitStop.Request(Entity, ...)`), and `TryUseWeapon` refuses new attacks during it. Many hits per second, as in a "hit everything around me" mode, would keep the mech frozen unless the player's own stop is skipped for those hits.
- **Lock-on.** Ranged shots aim at `Targeting.CurrentTarget` when there is one (`ResolveHit`). Tesla and Tentacles pick their target from it too (`TryUseWeapon`).
