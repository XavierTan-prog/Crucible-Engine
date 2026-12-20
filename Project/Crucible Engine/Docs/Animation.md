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

## Footsteps: sound and dust (animation plan step 7e, 21 Dec 2026)

`FootstepEffects` (`Assets/Scripts/Animation`) on an actor's top entity plays every `Footstep`
it hears: the clips' own (every walk, jog, run, strafe and back clip has one where each foot
lands; the golems' idle at its foot taps) and those foot planting sends when a planted foot
steps on the spot (the body turned while the clip's feet stood: AnimatedModel **Foot Step
Distance**), whose `Text` is the foot's label too. At the foot (`Animator.FootPosition(e.Text,
out position)`; the legs' own place if the foot is not known) it plays one of up to four
sounds (random, at **Pitch**, a little higher or lower each time; 3D; not beyond **Sound
Within** of the camera; feet landing together sound once), a dust puff and, if **Shake** is
above 0, a camera shake that fades to nothing at **Shake Within** metres (none of the prefabs
shakes: the user's choice). Decoration only, on every machine from its own animators.

- **Sounds:** at most `FootstepEffects.MostVoices` (8) at once in the whole game. When all are
  taken, a step that will be heard louder than the quietest one playing (nearer the camera, or
  set louder) takes its place, so golems further off never drown out the steps nearest the
  player. The camera hears (its AudioListener), about 10 m from the player's feet: `Mech
  Player`'s **Sound Min Distance** is 12, so its own steps are heard in full; the golems' 4.
- **Dust:** each actor makes one copy of the **Dust** prefab the first time it needs it, as a
  child of its top entity, and every footstep moves that copy to the foot and `Emit`s one puff
  (the prefab's **Burst Count** particles). Nothing is spawned for a step, and the copy goes
  with the actor. `Prefabs/VFX/Footstep_Dust` is a single ParticleEmitter saved stopped (no
  `EffectLife`): 8 particles 0.8 to 1.3 m across with the `smoke` texture, thrown out along the
  ground, for 0.6 to 1 s. **Dust Size** scales the particles' size and speed and the puff's
  spread, and below 1 their number (Burst Count x Dust Size, at least 2): the mech and elites
  1, ranged golems 0.75, melee golems 0.45. (`Effect.Play`'s size scales only where particles
  start: the first version, played through `Effect.Play`, gave every actor the same 0.35 to
  0.7 m soft dots, and kept a pooled copy for every puff playing at once, about 110 in a
  Liberation run.)

Set on `Mech Player` and the eight golem prefabs (elites, melee and ranged golems), with
`Audio/SFX/Footsteps/Footstep_Heavy_1..4.wav` (one step each, cut from the 15 s
`837389__artem_zaitsev__heavy-robot-footsteps.wav`) and `Prefabs/VFX/Footstep_Dust`. The mech's
looping walk sound (`MechPlayer.movementVolume`, `Golem1Legs_Move.wav`, four steps baked into
1.5 s that never matched the feet) is 0 on `Mech Player`: the steps' own sounds replace it
(volume 0.4; the loop was 0.3).

A mech placed in a scene (the missions, the test scenes) keeps what was saved with it until the
scene is opened in the Editor (which brings it up to date with the prefab) and saved. Playing
from the main menu loads the scenes as saved.

`Animator.FootPosition(foot, out position)`: where the foot labelled `foot` is in the world,
as last drawn (planting included). The labels: `L` / `R` (the model's +X is its left), or
`FL` `FR` `BL` `BR` with more than two legs (front = the model's +Z): the same as the clips'
`Footstep` text. The legs are those the AnimatedModel's **Foot Legs** names, with foot
planting on or off.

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
