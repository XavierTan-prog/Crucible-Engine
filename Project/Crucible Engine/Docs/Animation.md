# Animation from gameplay: the door

Gameplay scripts never name an animator parameter. They say what happened, through one of two
static classes in `Assets/Scripts/Animation`, and those classes know which parameter of which
controller that means. It is the same idea as `CombatVfx` for effects (`Docs/Effects.md`).

| Class | For | Controllers |
|---|---|---|
| `MechAnimation` | the player's mech: legs, torso, head, weapon parts | `Assets/Animation/Set1/AC_*` (made by `Tools/make_controllers.py`; every parameter in `Set1/README.md`) |
| `GolemAnimation` | the golems | `AC_ENEMY_Fodder`, `AC_ENEMY_Elite`, the older `Enemy Fodder` and `Shoulder Cannon` |

Each call takes the part's `Animator` (or, for golems, the array of its animated parts). A null
animator, or a controller without the parameter, means the call does nothing.

## If the combat scripts change: what to connect again

A new combat system makes these calls at the same moments. Nothing in the controllers or in
`Assets/Scripts/Animation` depends on how combat is written.

**The mech** (today in `MechPlayer.cs`, `MechBodyAnimation.cs`, `MechAbilityVfx.cs`,
`MechAxeBoomerang.cs`, `MechPart.cs`):

| When | Call | On |
|---|---|---|
| every frame | `MechAnimation.Legs(legs, pose, speed, strafe, ahead)` | the legs (pose: `MechPlayer.LegPose`; strafe: `MechAnimation.Strafe(velocity, forward)`; ahead: `MechAnimation.Ahead(velocity, forward)`, sent only to a controller with a Float `Forward`) |
| a sword, mace or axe attack is accepted | `MechAnimation.WeaponSide(weaponModel, side)`, then `BodyAttack(torso, kind, side, combo)` and `BodyAttack(head, ...)` (Specialist only: the Spinner's head stays put); for a mace also `MaceSlam(maceModel, combo)` | `kind` = `MechAnimation.WeaponKind(part)` |
| the Spinner's mace, each attack of its combo | `MechAnimation.MaceSpinCombo(torso, maceModel, side, starting)` | |
| ... no attack came in time | `MechAnimation.MaceSpinHeld(torso, false)`, `MaceSpinHeld(maceModel, false)` | |
| the Spinner's sword hit 3 | `MechAnimation.SwordSpinOutward(otherArmModel)` | the blaster on the other arm |
| a shoulder weapon fires (torso at rest) | `MechAnimation.ShoulderRecoil(torso, side)` | |
| Spin starts / ends | `MechAnimation.Spin(torso, armModels, on)` | |
| Damage Amp (not mid-swing) | `MechAnimation.PowerUp(torso)`, `PowerUp(head)` | |
| any accepted attack | `MechAnimation.WeaponFire(weaponModel)` | the part's "Model" child |
| the weapon's idle | `MechAnimation.WeaponIdle(weaponModel, playing)` | |
| the throwing axe is caught | `MechAnimation.AxeCatch(axeModel)` | |
| every frame, after `Legs` | `legsBall.Update(legs, velocity, grounded, deltaTime)` | a `RollingBall` per mech: the ball legs' ball rolls with the ground |

The timing that goes with a melee attack (when its hit lands, when the next may start, one
body move at a time) is still the gameplay's own, in `MechBodyAnimation.cs` (`MoveTiming`,
`MechMaceCombo.cs`, `bodyMoveFreeAt`). Animation plan step 5 moves it onto the clips' events.

**The golems** (today in `EnemyAnimation.cs`, called by `Enemy` and `EnemyWeapon`):

| When | Call |
|---|---|
| every frame | `GolemAnimation.Moving(parts, speed, strafe, elite)` |
| hit | `GolemAnimation.HitReact(parts, direction)` (0 front, 1 back, 2 left, 3 right) |
| an attack winds up | `Slash(parts, attackType)` / `Charge(parts)` / `SpinWindup(parts)`, and for a melee weapon `WeaponFire(weapon)` |
| it is released | `CannonFire(parts)`, or `WeaponFire(weapon)` for a ranged weapon |
| it is called off | `Cancel(parts)` |

## Bones turned by code (the pose hook, 19 Dec 2026)

`Animator.FindBone(name)`, `GetBone(bone, out position, out rotation)`, `SetBoneRotation(bone,
worldRotation)`, `ClearBoneRotation(bone)` (-1 = all). A bone given a world rotation keeps it
after the animation every frame until cleared (its children follow; sockets and drawing see it).
`RollingBall` uses it for the ball legs; foot planting and aiming will too. Local to this
machine.

## Rules

- **Local.** Every call changes this machine's animator only. On a network object the Host's
  parameter writes are synced (`NetAnimator`): call the door where the gameplay runs (the
  Host, or the owner), and a client's copy follows.
- **Not parameters, so not in the door:** the hit stop's freeze and the golems' death freeze
  set `Animator.Speed` (`MechHitStop.cs`, `Enemy.cs`); it is a property every animator has.
- **Other scripts** that animate demo or menu objects keep their own names: the main menu
  (`MainMenuFlow.cs`, `MainMenuIntro.cs`, `MainMenuManager.cs`), the zoo (`Zoo/ZooEnemy.cs`,
  `network_tests/network_gameplay_tests/NetZooEnemy.cs`), the preview scripts
  (`LegAnimationPreview.cs`, `WeaponFirePreview.cs`, `WeaponReloadPreview.cs`) and the network
  test dummies (`NetAnimDummy.cs`, `NetPlayerAnimation.cs`).

## Found while building the door (19 Dec 2026)

- The mech did not set its legs' `Strafe`, so the 12 strafe states of `AC_LEGS_Biped` /
  `AC_LEGS_Ball` never played: a strafing mech played the forward jog. Fixed the same day
  (`MechAnimation.Strafe`), with "Keep the cycle's place" on the walk / run / strafe
  switches (a stride no longer restarts at each speed tier: the start-up stutter).
- The network player (`NetMechPlayer.cs`) animates only its legs and its weapons' own Fire
  and Idle: no torso or head moves for attacks, Spin or the power-up.
