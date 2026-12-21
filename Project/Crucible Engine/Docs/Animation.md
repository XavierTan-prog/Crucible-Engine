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
| a shoulder weapon fires | `MechAnimation.ShoulderRecoil(torso, side)` | the Specialist's and the Spinner's torsos play it at once, over a swing, on their `Recoil` layer; a torso without one only from rest (`MechAnimation.RecoilOnTop(torso)` says which) |
| Spin starts / ends | `MechAnimation.Spin(torso, armModels, on)` | |
| Damage Amp (not mid-swing) | `MechAnimation.PowerUp(torso)`, `PowerUp(head)` | |
| any accepted attack | `MechAnimation.WeaponFire(weaponModel)` | the part's "Model" child |
| the weapon's idle | `MechAnimation.WeaponIdle(weaponModel, playing)` | |
| the throwing axe is caught | `MechAnimation.AxeCatch(axeModel)` | |
| every frame, after `Legs` | `legsBall.Update(legs, velocity, grounded, deltaTime)` | a `RollingBall` per mech: the ball legs' ball rolls with the ground |
| every frame, last (after the camera is placed) | `part.UpdateAim(on, point, deltaTime)` on each mounted weapon part, with the point its shot would go to (`MechPlayer.FreeAimPoint`); `part.ReleaseAim()` when the mech dies | the ranged weapons' barrels follow the crosshair (`MechWeaponAim.cs`; below) |

**A mech that `MechPlayer` does not run** (the network copy, `NetMechPlayer`; 22 Dec 2026: ready
for it, not yet in it, the hand-off "Network body moves") makes the same body calls through
`MechBodyMoves` (`Assets/Scripts/Animation/MechBodyMoves.cs`):
`MechBodyMoves.Combo.Next(kind, side, interval, now)` gives the hit of a combo by
`MechBodyAnimation`'s rule (decided once, where the attacks are, and sent with the attack);
`MechBodyMoves.Attack(torso, head, weaponModel, socket, kind, hit)` makes the calls of the rows
above for a shoulder's recoil and an arm's sword, mace or axe (the weapon told its side only if
its controller has `Side`, and `MaceSlam` only for a mace whose controller has `Combo`); and
`MechBodyMoves.PowerUp(torso, head)` the Damage Amp row's. Not the Spinner's rows. On a network
object the torso's parameters are the host's (NetAnimator), so the host's calls are what every
torso plays; a part's model (the head, the weapons) is every machine's own, so every machine
calls these for it, with the hit the host decided.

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
`e.Asset`; `e.Layer` (step 6) is the controller layer whose clip it was (0 the base layer). They
arrive at the start of the frame after the animation passed them, before `OnUpdate`, only while
Playing; `Speed` 0 (the hit stop) and Pause hold them with the pose.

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

## Cues on clips: a sound or an effect on an event (animation plan step 8, 22 Dec 2026)

A sound or an effect prefab dropped on an event in the Animator panel's Timeline (the event's
asset) plays by itself, in game, when the clip passes the event. Nothing to write: the mech
(`MechPlayer`) and the golems (`Enemy`) hand every event their parts hear to
`AnimationCues.Play` (`Assets/Scripts/Animation`). Any other animated actor (a prop, a door)
needs an `AnimationCuePlayer` on its top entity; one on the mech or a golem as well is
harmless.

- **Asset:** a sound (an audio file: `.wav`, `.ogg` ...), or an effect prefab (`.cprefab`,
  played with `Effect.Play`). The prefab needs an `EffectLife` on its top entity, as every
  pooled effect does: it ends each copy and, with its **Play Particles** on (the default),
  starts its particles. One without it is removed the frame after its first copy and is not
  played again that Play session, and the Console says why. In `Prefabs/VFX` today
  `GroundImpact_Burst` and `Explosion_VFX` have one (and `Prefabs/Shield Hit`); most others
  have none (their own scripts start and remove them: the fire and ability effects,
  `Footstep_Dust`), and the muzzle flashes have Play Particles off (the weapons start their
  particles), so as cues they show only their meshes. Any other asset is left to the scripts
  (`e.Asset`; `e.AssetPrefab` and `e.AssetSound` give it as a prefab or a sound, or null).
- **Text:** where it plays. A bone (node) of the part's model by name (`Marker_Muzzle`,
  `TorsoUpper` ...), else a foot by its label (`L`, `R`, `FL` ...: `Animator.FootPosition`),
  else the part itself. An effect is turned as the bone is (a marker's +Y is the way a weapon
  fires), or as the part is.
- **Number:** the sound's volume (0 to 1) or the effect's size (`Effect.Play`'s: the copy's
  scale, so particles start over a bigger area but are not bigger themselves); 0 is 1.
- **When:** a moment when the clip passes it, a window when it begins (nothing at its end); only
  in Play, as every event.

Sounds play in 3D on the SFX bus, where the cue was (they do not follow the part): full volume
within `AnimationCues.SoundMinDistance` (8 m) of the camera, quieter out to `SoundMaxDistance`
(40 m), none from beyond `SoundWithin` (45 m). At most `AnimationCues.MostVoices` (8) cue sounds
at once from every actor (apart from the footsteps' 8); when all are taken, the quietest makes
way for a cue that will be heard louder, as the footsteps do. Effects: none beyond
`EffectWithin` (80 m). The same asset from the same part within `SameCueSeconds` (0.05 s) plays
once, so two listeners, or two events at the same moment, give one. `AnimationCues.Enabled =
false` silences them all; `SoundsPlayed` and `EffectsPlayed` count them (QA).

The Timeline says what an event's asset will do ("Plays this sound at the part", "... at the
bone or foot in Text", "..., when the window begins"), or, in orange, that it is not a sound or
a prefab and nothing plays it by itself.

**Multiplayer.** Decoration, as the footsteps: every machine plays its own, from its own
animators. Not for anything that takes part in the game (a shot, a pickup, an enemy): the
script that owns the gameplay spawns those. The network copies (`NetMechPlayer`, `NetEnemyView`)
play no cues yet (the hand-off for the networking owner says how).

## Bones turned by code (the pose hook, 19 Dec 2026)

`Animator.FindBone(name)`, `GetBone(bone, out position, out rotation)`, `SetBoneRotation(bone,
worldRotation)`, `ClearBoneRotation(bone)` (-1 = all). A bone given a world rotation keeps it
after the animation every frame until cleared (its children follow; sockets and drawing see it).
`RollingBall` uses it for the ball legs, `WeaponAim` for the ranged weapons' barrels (below).
Local to this machine.

## Weapons following the crosshair (21 Dec 2026)

Every frame each mounted ranged weapon's barrel turns toward the point its shot would go to
(`MechWeaponAim.cs`). The point is the shot's own (`MechPlayer.FreeAimPoint`, which `ResolveHit`
fires at too): the locked-on enemy's aim point, else what is under the screen centre, else the
end of the screen-centre ray at the weapon's range. Shots are unchanged: past its limit a barrel
stops there, and the shot still goes to the crosshair, from the muzzle, which turns with the
barrel.

`WeaponAim.cs` (one per weapon part) turns the bones through the pose hook. It needs the art
contract's bones on the weapon's model: `<Part>_AimYaw`, which turns about its own Y (sideways),
with `<Part>_AimPitch` under it, which turns about its own X (up and down), and `Marker_Muzzle`
on the barrel (its +Y is the way the shot goes). `<Part>` comes from the model's file name
(`ARM_Blaster.glb`: `Blaster_AimYaw`); `MechPart.aimBones` names them for a model that differs.
A model without them (the sword, the mace, the axe) is left alone.

On each weapon part (`MechPart`, in the Inspector):

| Field | Default | Means |
|---|---|---|
| `aimAtCrosshair` | ticked | the barrel follows the crosshair |
| `aimYawLimit` | 35 | the most it turns to either side of where it rests (degrees) |
| `aimUpLimit` / `aimDownLimit` | 35 / 35 | the same, up / down |
| `aimCatchUpSeconds` | 0.1 | how long it takes to cover 90% of a change (0 = at once) |
| `aimBones` | empty | `"YawBone,PitchBone"`, for a model whose bones are named otherwise |

The barrel lets go (eases back to rest, then its clips have it): in about 0.04 s while the
weapon's own clip swings it (`MechAnimation.WeaponSwingsBarrel`: the blaster's Spin and its swing
for the Spinner's sword hit 3); every weapon during Spin; the arm weapons during the Spinner's
mace combo (the disc they hang from spins); at once when the part comes off the mech or the mech
dies. The Fire, charge and reload clips still play on top (they move the bones below the pitch
bone), so a shot's recoil shows.

On the real rigs (the Specialist's idle, the camera 9 m behind the mech), pointing at the
crosshair 20 m or more from the camera (about 11 m in front of the mech) takes at most about 15
degrees either way; nearer than that some barrels reach their limits.

Local to this machine, like the pose hook.

**In multiplayer** (21 Dec 2026: ready for the network copy, not yet in it). `NetMechPlayer`'s
weapons do not aim yet; their owner has the change (the hand-off "Multiplayer aim"). The pieces
it needs are in `Assets/Scripts/Animation/WeaponAimRig.cs`, so `NetMechPart` and the engine need
nothing:

- `WeaponAimRig`: one per mech; every frame, on every machine that draws it,
  `rig.Aim(part.Entity, on, point, deltaTime)` for each weapon part on it, then `rig.Sweep()`
  (parts that left go back to their clips); `ReleaseAll()` when the mech dies. Its limits and
  catch-up are `MechPart`'s defaults.
- Where to point, the same on every machine: `WeaponAimRig.Look(yaw, pitch)` (a `NetInput`'s
  angles as a direction, as the host's shot builds it) and `AimPoint(eye, look, reach, mech)`
  (this machine's ray from the Camera Pivot: the hit, or the end at the range).
- The look reaches the machines that are neither the player's nor the host through one network
  variable: `PackAim(yaw, pitch)` / `UnpackAim` (16 + 15 bits, never 0 once written), resent by
  the host when it has moved more than about half a degree (`LookAngle`).

## Layers (animation plan step 6, 21 Dec 2026)

A controller can have layers above its own states (the Animator panel's layer bar): each runs
its own states on the same parameters and goes on top of the pose below it, on the bones of its
mask. An **Additive** layer adds what its clips do (a recoil, a flinch) to whatever plays below;
an **Override** layer replaces the pose on its bones. The mech's torsos have one, `Recoil`
(`MechAnimation.RecoilLayer`), so a shoulder shot kicks the torso and shoulders during a sword
swing or the mace combo instead of waiting for it. Gameplay still only calls
`ShoulderRecoil`; nothing else changes for it.

From a script, layers are numbered as in Unity: 0 is `"Base Layer"`, 1 the first layer above it.

```csharp
int recoil = animator.GetLayerIndex("Recoil");     // -1 if the controller has none
animator.SetLayerWeight(recoil, 0.5f);             // half as strong, from the next frame
```

`LayerCount`, `GetLayerName`, `GetLayerWeight`, `LayerStateName` / `LayerNextStateName` /
`IsInLayerState` too. A weight set by a script is local to this machine (it is not a parameter,
so it is not synced) and lasts until the controller changes or play stops; at 0 the layer still
runs but shows nothing and sends no events. A layer's events arrive like the base layer's, with
`e.Layer` set: the mech's attack timing (`MechBodyAnimation.cs`) only takes the base layer's.
The rules and the file format: `Docs/AnimatorController.md`, step 6.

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

## After the review (22 Dec 2026, after the review)

- A Blender re-export: copy the `.glb` into `Assets/Models`, then run `Tools/refresh_animation.bat` (controllers and the
  tools' events in one step).
- A Set 1 controller can now be changed in the Animator panel: the panel says when a file is the script's, and a Save
  makes it yours (`Docs/AnimatorController.md`, "Whose a controller is").
- The golems' `Cancel` no longer waits for a later attack, and their hit reactions no longer wait for a cancel's blend.
- Left and right clips: right-click an empty track in the Timeline, `Copy these events to <the mirrored clip>`.
- Attack speed: `MechAnimation.AttackSpeed(part, rate)` plays a part's melee states that much faster (the controllers'
  `AttackSpeed`, 1 by default). Set it on the legs, torso, head and the arm weapons' models alike. Hits and cancels
  follow by themselves, as they come from the clips' events.
- The run's arm swing: `RunSwing.cs` + the torsos' `RunSwing` layer (`MechAnimation.RunSwingLayer`, `RunSwingWeight`,
  `RunSwingPlace`). It plays while the mech auto-runs on biped legs with the torso free; change `FadeSeconds` there, the
  clips in Blender (`build_run_swing.py`), and when it plays in `MechPlayer.UpdateLegsAnimation`.
