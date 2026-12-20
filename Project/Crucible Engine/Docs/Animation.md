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

The timing that goes with a melee attack comes from the torso clips' events since animation
plan step 5 (21 Dec 2026): a new combat system listens for the same ones (`OnAnimationEvent`,
from the torso, matched to the attack by `e.State`; `MechAnimation.AttackState` names the state
an attack plays, and `Animator.EventTime` says ahead where in it an event is):

| Event (torso) | Means |
|---|---|
| `Hit` | the swing's damage lands (each hit of the Spinner's mace combo too) |
| `Cancel` | the body is free: the next sword, mace or axe attack may start |
| `Trail` (window) | the weapon's trail is lit |
| `Active` (window) | the Spinner's sword hit 3 hits all round while it lasts; on `SpinStart`, Spin's blade hits from its start |
| `Release` | the throwing axe leaves the hand (`AxeThrow_L` / `_R`) |

`MechBodyAnimation.cs` does this today; the old numbers (`MoveTiming` ...) are only used for a
clip that lacks the event, with a warning. `Docs/AnimatorController.md`, step 5, has the rules.

**The golems** (today in `EnemyAnimation.cs`, called by `Enemy` and `EnemyWeapon`):

| When | Call |
|---|---|
| every frame | `GolemAnimation.Moving(parts, speed, strafe, elite)` |
| hit | `GolemAnimation.HitReact(parts, direction)` (0 front, 1 back, 2 left, 3 right) |
| an attack winds up | `Slash(parts, attackType)` / `Charge(parts)` / `SpinWindup(parts)`, and for a melee weapon `WeaponFire(weapon)`; a melee slash's damage then waits for its clip's `Hit` (from the body, state `GolemAnimation.SlashState(body, attackType)`) |
| it is released | `CannonFire(parts)`, or `WeaponFire(weapon)` for a ranged weapon |
| it is called off | `Cancel(parts)` |

## Events from the clips (animation plan step 3, 20 Dec 2026)

The clips say back when things happen in them: a foot comes down (`Footstep`), a shot leaves
(`Fire`), a move may be cut (`Cancel`) ... A script hears every event of its entity's animation
and of every entity below it:

```csharp
public override void OnAnimationEvent(AnimationEvent e)
{
    if (e.Is(MechAnimation.Events.Footstep)) Thud(e.Source, e.Text);   // the part, and "L" / "R"
}
```

`e.Name`, `e.Kind` (`Moment`, or a window's `Began` / `Ended`; `e.Is(name)` is true for a moment
or a window beginning), `e.Source` (the part whose animation it is), `e.Clip`, `e.State`,
`e.Time` and `e.Duration` (in the clip, seconds), and the event's own `e.Number`, `e.Text`,
`e.Asset`. They arrive at the start of the frame after the animation passed them, before
`OnUpdate`, only while Playing; `Speed` 0 (the hit stop) and Pause hold them with the pose.

The names are in the doors: `MechAnimation.Events` (`Footstep`, `Fire`, `Cancel`, `ChargeStart`,
`Release`, `Boost`, `Brake`, `TakeOff`, `Land`) and `GolemAnimation.Events` (`Footstep` with
`FL` / `FR` / `BL` / `BR`, `Fire`, `ChargeStart`, `Impact`, `Land`, `Cancel`, and the idle's
`Look`, `FootTap`, `Sag`, `JerkUp`). They come from the files beside the models
(`<MODEL>.animevents`, made by `Tools/animation_events.py` from the Blender markers and the
legs' feet; the rules are in `Docs/AnimatorController.md`). Since step 5 the attack clips also
carry `Hit`, `Cancel`, `Trail`, `Active` and `Release` (`MechAnimation.Events`; the golems'
`GolemAnimation.Events.Hit`), and the melee timing follows them (above).

To see them: add `AnimationEventLogger` (`Assets/Scripts/Animation`) to a mech or a golem and
watch the Console while playing.

**Multiplayer.** Every machine runs its own animators, so every machine hears the events. A
cosmetic one (a sound, dust) can be played wherever it is heard; one that changes gameplay (a
hit lands) should be acted on only where that actor's gameplay runs (the Host, or the owner),
as damage is today.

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
