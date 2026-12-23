# Milestone 5: Animator Controller runtime

Controllers select and blend clips on a complete model. They use the existing
CPU pose evaluator, AnimatedModel component, ResourceManager and MeshRenderer
render extraction. No model importer, renderer, shader or bone entities are added.

## Try it in the engine

Build Debug/x64 Editor and open `Scenes/Animator Controller Preview.scene`.
Alternatively, from `build/Editor/Debug`:

```powershell
.\Editor.exe --scene "Scenes/Animator Controller Preview.scene"
```

Two independent golems use `Animation/Golem Demo.animcontroller`. Each cycles
from Heavy_Walk (clip 4) to Fast_Boost (clip 0) with a 0.6-second crossfade;
the right instance runs at 0.7 speed. This is example asset configuration, not
engine policy. The original Animation Preview scene is not required to change.

Select either golem and expand AnimatedModel:

- Controller selects a `.animcontroller` asset; None restores direct clip controls.
- State, destination, fade percentage, sample time and normalized progress show
  that instance's current runtime state.
- Enable **Boost** under Runtime Parameters to enter/hold Boost. Disable it to
  return to Walk when Boost reaches its exit time. **Pulse** requests a transition
  to Boost without changing the bool. A trigger remains pending until a matching
  transition consumes it; requesting Boost while already there does not consume it.
- Pause/Play holds/resumes that instance. Stop resets it and pauses; Restart resets
  defaults and starts it. Global Pause freezes all clocks, fades and transitions.
- Parameters and playback buttons are temporary. Save Scene stores the controller
  GUID and authored playback settings. Controller defaults live in its asset.
- MeshRenderer still owns visibility, All Materials and Material Slots.

The demo switches to Boost after two Walk cycles even without input. It returns
after a Boost cycle when Boost is false. These automatic exits make the feature
visible immediately. Use the Inspector state display to distinguish a blend
from a direct clip change.

## Ownership and runtime flow

```text
.animcontroller GUID -> ResourceManager::GetAnimatorController -> shared const definition
gameplay parameters -> AnimatedModel.controller (per-entity AnimatorInstance)
states/transitions/clocks -> SampleModelLocalPose(source and destination)
local TRS crossfade -> BuildModelPose (one hierarchy/palette build)
AnimatedModel.pose -> RenderExtractSystem + MeshRenderer -> existing render passes
```

The optional `AnimatedModel.controllerAsset` is the only new authored component
field. Zero preserves single-clip behavior. Existing speed is a signed global
controller playback multiplier; loop and clip apply only to direct playback.
Controller states own their individual clip index, speed and loop setting.
Play On Start and Preview In Editor apply to both modes.

Definitions contain no clocks, parameters that mutate during playback, ECS or GPU
handles. Every instance owns its parameter values, clocks and blend buffers by
value. Copies do not share mutable arrays. ResourceManager retains immutable
definitions until shutdown, following the current resource cache policy.

Model/controller reassignment and global Play/Stop reset the instance. Pause and
Resume preserve it, including pending triggers and active fades. Batched Play/Pause
uses the existing PlayMode session revision. Scene/prefab serialization and play
snapshots retain controllerAsset; runtime fields are not reflected or serialized.
Removal/destruction uses the Milestone 4 renderer cleanup. Removing AnimatedModel
still leaves the complete model in rest pose.

A controller whose clip indices do not exist on the assigned model fails clearly,
logs once per assignment and hides its animated parts. A missing controller also
hides stale poses; valid reassignment recovers. It does not silently play another
clip. Clip indices are authoritative, including when names are duplicate/empty.
Using a controller with another compatible index layout is an authoring decision;
the engine cannot infer that an index has the same gameplay meaning on two models.

## Definition format and validation

`.animcontroller` is versioned, engine-owned JSON, analogous to `.mat`. It does not
parse GLB or another source animation format at runtime. Existing .meta GUIDs,
AssetManager indexing and Inspector drag/drop are reused. No dependencies are added.

Required top-level fields are version (1), entryState, parameters, states and
transitions. Arrays use zero-based indices. A minimal definition is:

```json
{
  "version": 1,
  "entryState": 0,
  "parameters": [{"name": "Moving", "type": "Bool", "default": false}],
  "states": [
    {"name": "Idle", "clip": 0, "speed": 1, "loop": true},
    {"name": "Walk", "clip": 1, "speed": 1, "loop": true}
  ],
  "transitions": [
    {"from": 0, "to": 1, "duration": 0.25,
     "conditions": [{"parameter": 0, "mode": "If"}]},
    {"from": 1, "to": 0, "duration": 0.25,
     "conditions": [{"parameter": 0, "mode": "IfNot"}]}
  ]
}
```

The clip indices above are illustrative; choose the actual model's indices.
`4294967295` selects authored rest pose. Names are configurable and must be
nonempty/unique within parameters or states; no name has special engine behavior.

Parameter types are Float, Integer (signed 32-bit), Bool and Trigger. Defaults
must have the matching JSON type. Triggers default false. Float/Integer conditions
use Greater, Less, Equals or NotEqual and a typed `value`; Bool uses If/IfNot;
Trigger uses If. All conditions on a transition must pass. Numeric Equals is an
exact comparison; use thresholds for continuous gameplay values.

Transitions support:

- `from`: a state index, or `"Any"`; `to`: a valid state index.
- `duration`: nonnegative seconds, default 0.2. Zero switches immediately.
- `offset`: destination normalized start offset in [0,1], default 0.
- `hasExitTime`: default false; `exitTime`: nonnegative normalized cycles, default 1.
- `canTransitionToSelf`: default false. Any State ignores its current state unless
  this is enabled. An explicit self edge requires it.
- `conditions`: required array; empty means unconditional once the exit gate passes.

Validation rejects invalid references, types, enum names, duplicate names,
non-finite numbers, unsupported versions and oversized resources. Limits are
4 MiB JSON, 4096 states/parameters, 16384 transitions and 64 conditions per edge.
Decode returns no partial definition. `EncodeAnimatorController` validates and
produces the same format for future graph authoring.

## Timing, blending and transition policy

Transition array order sets priority, including Any State edges. At most one
automatic transition is accepted per update. Accepted triggers are consumed;
unmatched triggers remain pending. Automatic transitions wait until an active
crossfade completes. Parameters can still change during a fade.

Exit progress is entry offset plus clip cycles travelled; it is separate from the
wrapped sample clock. Reverse entry starts at the clip end and progress increases
as it plays backwards. Non-looping clocks clamp. An offset entry can still reach
an exit time of 1 at the clip's end. For a looping exit below 1, the gate opens when
that phase is crossed on each cycle; conditions missed at that gate wait for the
next cycle. Exit times of 1 or more, and non-looping exits, remain eligible once
reached. Long frames can cross multiple cycles. Zero-length/rest states reach
progress 1 when advanced. Exit time 0 is eligible on the first active update.

State clocks advance at `state.speed * AnimatedModel.speed`. Fade time advances
at the absolute global speed, so negative playback reverses clips while fades
still complete. Zero global speed holds clocks/fades. Invalid elapsed time/speed
freezes advancement. Pause also prevents condition evaluation/trigger consumption.
A completed non-looping controller state holds its final pose while the controller
continues checking exits; it does not pause the whole state machine.

On an accepted automatic transition, the source has advanced to this frame's
sample and the destination begins at its offset with blend weight zero. Its fade
advances from the next update. Fade completion commits the destination; another
automatic transition can be accepted on a subsequent update. This is a discrete
frame policy, not sub-frame traversal through arbitrarily many transitions.

Both local poses start from authored defaults, so properties absent from either
clip do not retain stale values. Translation/scale use linear interpolation;
normalized quaternions use shortest-arc slerp. Static matrix nodes retain their
exact authored matrix. Globals and all mesh-local skin palettes are rebuilt once
from the blended locals; matrices/palettes themselves are never interpolated.
Rigid mesh nodes and skeletal joints therefore follow the same blend.

## Gameplay API

Gameplay systems set parameters before PreRender animation evaluation. The ECS
instance is initialized on its first animation update; setters return false before
initialization, for an unknown name, a wrong type or a non-finite float. For example:

```cpp
if (auto* animation = world.Write<AnimatedModel>(entity)) {
    animation->controller.SetFloat("Speed", resolvedSpeed);
    animation->controller.SetBool("Grounded", grounded);
    if (attackAccepted) animation->controller.SetTrigger("Attack");
}
```

These names must be declared by that entity's controller asset. They are not engine
defaults and this milestone does not bind movement/combat inputs automatically.
SetInteger, ResetTrigger and Parameter(index) provide the other typed operations.

`CrossFade(stateIndex, seconds, normalizedOffset, globalSpeed)` lets gameplay
request a state directly. If it interrupts another fade, its source is a frozen
copy of the last displayed blended local pose, preventing a jump back to the
original source clip. Manual requests do not consume unrelated triggers.

The CPU API can also run without Core, ECS, JSON or an editor:

```cpp
AnimatorInstance instance;
std::string error;
if (instance.Reset(definition, model, &error)) {
    instance.SetBool("Moving", true);
    instance.Update(deltaSeconds, 1.0f, true, pose);
}
```

Keep definition/model alive and immutable until Reset. Check Update's return value
before using output. BuildModelPose's finite-transform/failure contract still applies.

## Verification performed

Normal Debug Editor and Game targets build successfully using VS 2022/v143 and
the existing Vulkan SDK. The final build reports no compiler warnings/errors.
Five source models are unchanged and compile successfully through the existing
offline build dependency.

An ignored CPU executable compiles the production AnimatorController, codec,
ModelPose and compiled-model reader without an ECS, renderer or Editor. It uses
the real 38-node, 19-clip golem and checks typed parameters, validation/JSON round
trips, independent instances/copies, blend translation/scale midpoints and
shortest-arc quaternion midpoints, paused/zero-speed holds, explicit interruption,
trigger consumption, AND conditions, Any State priority, looping/reverse/one-shot
exit gates, offset exits and rest/zero-duration states. A 360-frame run evaluates
two independent instances and checks finite output matrices. The run passes
221393 assertions, most of which are per-matrix finite-value checks.

A separate ignored native probe links the actual Engine DLL and drives Core's
ordinary frame loop, ECS, PlayMode, SceneManager and Vulkan renderer. It passes
61 checks including controller startup, global/slot material batching, independent
parameters, held fades, batched Play/Pause resets, pending triggers, Resume/Stop,
component/scene serialization, scene reload, removal/re-addition, direct-clip
fallback, invalid controller/model rejection and recovery, destruction, scene
replacement, snapshot restoration and render proxy cleanup at shutdown.

The Milestone 4 regression probe passes 103 lifecycle/render/material checks and
five fresh-process embedded-texture reload checks against the new DLL. Its local
setup explicitly enables Play On Start so it does not change the existing preview
scene's authored settings. The scratch .mat and .meta are removed afterward.

The normal Editor loads Animator Controller Preview, remains running for eight
seconds, and closes normally with exit code 0. All verification processes exit 0
with empty stderr; runtime logs contain no Vulkan validation errors. Two warnings
in the controller integration probe are deliberate: an incompatible static model
and a missing controller GUID. The regression probe also deliberately requests a
missing model. Inspector interactions have not been manually clicked through;
use the preview checklist above for interactive review. No GPU pixel readbacks or
long-duration stability claims are added in this milestone.

Verification artifacts are ignored under build/setup-tools:
milestone5-build.log, milestone5-verify-build.log, milestone5-verification.log,
milestone5-integration-stdout/stderr.log, milestone5-regression-stdout/stderr.log,
milestone5-regression-reload-stdout/stderr.log and milestone5-editor-stdout/stderr.log.
No permanent test target or test model asset is added.

## Scope and handoff

This is one state-machine layer with clip/rest states. Blend trees, layer masks,
root-motion extraction and automatic transition interruption policies are not added.
Explicit gameplay CrossFade can interrupt. Controller hot reload follows the existing
resource limitation: edit the asset and restart. The runtime has no editor dependency.

Milestone 6 now authors these same definitions and inspects these instances through
the graph panel; see AnimatorGraphEditor.md. Step 1 of the animation plan (below) adds
clips by name, interruptible transitions, triggers that reset on a state change and
the C# questions. Its saves publish definition revisions
safely and layout-only saves preserve playback. Milestone 7 adds sockets and
independent modular/weapon playback; see [ModularAnimation.md](ModularAnimation.md).

## Animation plan, step 1 (18 Dec 2026): clips by name, interruption, questions

Nothing here changes a controller that does not use it: a file without the new keys
loads and plays exactly as before (checked bit for bit, below), and is written back
without them. The file stays `"version": 1`; an Editor built before this step reads
the new files and ignores the new keys (it drops them if it saves).

### Clips by name

A state may name its clip: `"clip": 4, "clipName": "LegsBiped_Idle"`. When the
controller meets its model (`AnimatorInstance::Reset`, `ResolveAnimatorClips`), the
name wins: a re-export that adds or reorders clips keeps every state on its clip.

| The model has | The state plays | Console |
|---|---|---|
| exactly one clip of that name | that clip | a note if the number differs ("save the controller to update the number") |
| none | the number, if it is in the model | a note; if the number is not in the model either, the controller is refused as before |
| several | the number if it is one of them, else the first | a note |
| (no `clipName`) | the number, as before | none |

Notes are said once per controller and model, however many entities use them.

The Animator panel keeps names in step: picking a clip from the list sets both; typing
a number (no model selected) clears the name; Save with a model known fills in the
name of every state that has a number only, and moves the number of a state whose
named clip has moved. The node shows the clip's name, and "Bound by name" under the
clip says when a state has one. `Tools/make_controllers.py` writes names too.

**Existing controllers:** `Tools/animator_clip_names.py "<engine folder>"` reports,
and with `--apply` adds, the names for the clips the numbers play today, using the
scenes and prefabs to find each controller's model. It inserts one line per state and
changes nothing else. A controller whose numbers have already drifted onto the wrong
clips must be put right in the Animator first, or left out with `--skip=<path>`:
naming it would keep the wrong clips. (Run on 18 Dec with three skipped:
`Player/Mech Legs`, `Zoo/Zoo Fodder` and `Enemy Fodder` play wrong clips today.)

### A transition that may interrupt a blend

Until now no transition was looked at while a crossfade ran: a trigger set during a
0.2 s blend waited for its end. **Can interrupt a blend** (`"interruptible": true`) on
a transition lets it start during a crossfade if it leaves Any State or the state being
faded to; its exit time, if any, is then measured on that state's clock. It blends from
the pose on screen (as `CrossFade` from a script always has), so there is no jump.
Transitions from the state being left never interrupt.

### Keep the cycle's place (19 Dec 2026)

**Keep the cycle's place** (`"keepPhase": true`) on a transition starts the destination at the
same fraction of its cycle as the state being left (the state being faded to, if a blend runs)
instead of at its Offset. For switching between walk, run and strafe states: the stride goes
on instead of restarting at frame 0 (the mech's speed tiers stuttered at every switch). The two
clips should share their foot timing (both start on the same foot). `make_controllers.py` sets
it on the legs' walk / jog / strafe switches and the golems' moving states.

### Triggers that reset when the state changes

A trigger stays set until a transition uses it, so one fired when nothing could use it
goes off later, in another state (the Set 1 README's warning). **Reset when the state
changes** (`"resetOnStateChange": true`, Trigger only) clears it whenever a state change
starts (automatic or a script's `CrossFade` / `Play`) if nothing used it by then. A
trigger set after the change started, during the blend, stands.

### C# (`Animator`)

| Call | What it does |
|---|---|
| `Play("State")`, `CrossFade("State", seconds, offset = 0)` | start a state by name; queued, applied before the frame's parameter writes; local only (a network object's state follows its synced parameters) |
| `StateName`, `NextStateName`, `IsInState("State")`, `IsBlending`, `BlendWeight` | where the animator is |
| `NormalizedTime` | cycles of the playing state since it was entered (0.5 half way; a one-shot stays at 1 or more once done) |
| `StateLength("State")` | seconds one pass takes at Speed 1 (clip length / state speed); 0 for the rest pose; -1 for no such state |
| `HasState("State")`, `HasParameter("Name")` | what the controller has |
| `EventTime("State", "Hit")`, `EventEnd("State", "Trail")`, `HasEvent("State", "Hit")` | where the clip a state plays has an event: seconds from the state's start at Speed 1 (and the state's speed) to the first one of that name, or to a window's end; -1 if none (step 5) |

The questions answer what the last update left: a `Play` or a parameter set this frame
shows from the next one. A parameter or state that does not exist is now named in the
Console, once per controller and name (before, the call returned false silently).

### Tests

`Tools/AnimationTests` (a CMake target): `AnimationTests.exe`, and
`AnimationTests.exe Assets` to also read and write back every controller in the
project. Binding by name (re-export, missing, duplicate, by number), the questions,
interruption (both kinds, from the state being left, on the destination's clock),
trigger reset, keep the cycle's place, the pose hook, blend trees (weights, the shared cycle, the mix,
binding, the file), frame-rate independence, and the file. Run after changing the animator
or the controller file.

## Animation plan, step 7b (19 Dec 2026): blend trees

A state can blend several clips by a parameter instead of playing one: **Blend** in the
state's settings in the Animator panel (None, 1D, 2D).

- **1D** (one Float or Integer parameter, e.g. `Speed`): each motion has a **threshold**,
  where it plays alone; between two thresholds the two motions are mixed in proportion;
  below the first or past the last, that one plays alone. Thresholds must increase from
  one motion to the next (**Sort by threshold** puts them in order).
- **2D** (two parameters): each motion has a point (X, Y); the weights are gradient bands
  (Unity's "freeform cartesian"), so a motion right at its point plays alone and the
  weights always add up to 1. For direction and speed together.
- Each motion has its own **Speed** (x its rate; negative plays it backwards).
- **One cycle for all motions.** The state's place is a fraction of a cycle; each motion is
  sampled at that fraction of its own clip, and one cycle lasts the weighted mix of the
  motions' lengths (clip length / |motion speed|). So the feet stay in step across the
  blend, and a change of weight (speeding up) changes the pace without ever jumping.
  This assumes the clips start on the same foot, as the Set 1 walk / jog / strafe clips do.
- A tree's `Speed` and `Loop` work as for a clip; exit times count cycles; "Keep the
  cycle's place" carries the fraction into and out of a tree.
- The panel shows each motion's live weight when the selected entity runs the saved
  controller, and the graph node says "Blend: Speed (6)".

**In the file** (still version 1): a state gains an optional `"blend"`:
`{"type": "1D" | "2D", "parameter": n, "parameterY": n (2D), "motions": [{"clip": n,
"clipName": "...", "threshold": x (1D) | "position": [x, y] (2D), "speed": s}]}`.
Motions are bound by name like states (a re-export keeps them). The state's own
`"clip"` is set to the first motion's on save: an Editor or game built before blend
trees ignores `"blend"` and plays that clip, so mixed versions play something sensible
rather than failing. Files without trees are written exactly as before.

**Engine:** `AnimatorState::blend` (`AnimatorBlendTree`, `AnimatorMotion`),
`AnimatorBlendWeights`, `AnimatorInstance::MotionWeights`; `Time()` on a tree is the
fraction of its cycle; `StateLength` is the cycle at the current weights; `StateClip`
the heaviest motion's clip. Rotations are mixed as a weighted sum turned to one
hemisphere and normalised (the short way round); a node with an authored matrix keeps
the heaviest motion's.

**Set 1 controllers** (`Tools/make_controllers.py`): `AC_LEGS_Biped` and `AC_LEGS_Ball`
replace their six speed copies per direction (`Locomotion Walk / Slow / ... / Sprint`
and the strafes) with one 1D tree by `Speed` each: `Locomotion`, `Strafe Left`,
`Strafe Right` (47 states and 482 transitions became 32 and 77 on the biped). The
motions sit at the middle of each old speed band at that band's rate (walk 1.2 x at
2 m/s; jog 0.95 / 1.25 / 1.6 / 2.0 / 2.4 x at 3.5 / 5.5 / 7.75 / 10.5 / 13 m/s), so at
those speeds the legs step exactly as before, and between them the pace changes
smoothly. `AC_ENEMY_Fodder`: `Move`, `StrafeLeft`, `StrafeRight` blend walk (2 m/s) into
jog (3.8 m/s), where they switched at 2.9 m/s before. The pace still comes from the
clip rates, not from the distance the feet cover: that is step 7c.

## Animation plan, steps 7c and 7d (19 Dec 2026): stride matching and foot planting

**Stride matching (7c).** Each blend tree motion can say how fast its clip's planted feet
move over the ground at rate 1, in model units a second (**Feet speed** in the motions
table; `"groundSpeed"` in the file). `Tools/make_controllers.py` measures it from the
feet of `LEGS_Biped` and `ENEMY_Fodder` (the tip of each lower leg's mesh while that foot
is down), so a re-export re-measures it.

- A tree's **Match stride to** names the parameter holding the real ground speed in m/s
  (the legs' and golems' `Speed`). The cycle then plays at `speed / (feet speed x world
  scale)` times its natural rate, held to the **Cadence** range (for example 0.8..1.6 x).
  The rest of the difference is left to the stride: foot planting lengthens it. Off (the
  default, and in every Set 1 controller so far): the tree plays as in step 7b.
- The world scale is the entity's (set every frame by `AnimatedModelSystem`), so a golem
  drawn at 0.25 x covers a quarter of the ground per step.
- `AnimatorInstance::Cadence(state)`, `GroundSpeed()` (how fast the feet on screen move
  now, model units a second, crossfades mixed by weight, times the playback speed: 0 in a
  hit stop). The panel shows both for the selected entity.
- In the file: a tree's optional `"stride": {"parameter": n, "cadence": [min, max]}`
  and a motion's optional `"groundSpeed"`. Written only when used.

**Foot planting (7d).** On the `AnimatedModel` component (Inspector, saved with the
scene or prefab): **footPlanting** (off by default), **footLegs** (`Upper/Lower` bone
pairs, e.g. `LegUpper.L/LegLower.L, LegUpper.R/LegLower.R`; 1..8 legs), **footPelvis**
(optional, e.g. `Hips`), **footGroundProbe**, **footPlantHeight**, **footMaxStride**,
**footMaxPelvisDrop**. Each frame, after the pose and before the pose hook, sockets and
drawing (`FootPlanter` in `ModelPose.h`):

- the foot is the tip of the lower bone's own meshes (found once, from the rest pose);
- stride: s = the body's ground speed / the animation's feet speed (`GroundSpeed()`),
  held to 1 / footMaxStride .. footMaxStride; each foot's offset from under its hip, along
  the travel, is scaled by s;
- a foot that comes down (below footPlantHeight in the model) is planted there, on the
  ground found by a ray down through it (Play only; the actor itself ignored), and held in
  the world while it stays down: the two-bone solve (`SolveTwoBoneIK`) bends hip and knee
  to reach it, keeping the leg's plane;
- it lets go when it lifts in the animation, or when holding it would stretch the leg
  past 98 % (or the animation's own reach, if that is more): it then blends back over
  0.12 s and plants again (step 7e, below: a foot is down only while also still on the
  ground, the blend back moves with the body, and turning on the spot can take real steps);
- planting stops while the body moves more than about 1.6 x footMaxStride faster than the
  feet (a dash, a leap, a knock-back with still feet), and after a jump of over 5 m (a
  teleport); the pelvis sinks up to footMaxPelvisDrop to keep held feet in reach.

**What it can and cannot do (measured 19 Dec on the real rigs).** A straight biped leg
reaches about 1.36 model units ahead of or behind its hip, so a planted stride can grow
to about 1.5 x the jog's (1.3 looks natural). The characters move much faster than their
clips' feet at their drawn scale: the player mech's biped legs (0.55 x) cover 1.8 m/s
at the jog's own rate against about 10 m/s of movement (5.5 x); melee golems (0.25 x)
1.0 m/s against 6 (6 x); ranged golems (0.5 x) 2.0 against 3.5..5 (1.75..2.5 x); elites
2.5 x. No stride closes gaps like these: either the steps get faster (a wide cadence
range), the feet glide at speed (planting only when slow), or the clips, speeds or scales
change. Which one is a design choice; see the animation plan.

**A per-character cap (20 Dec 2026).** The mech and the elites share `AC_LEGS_Biped`, and
the melee and ranged golems share `AC_ENEMY_Fodder`, so how fast a character may step is
set on its `AnimatedModel`: **strideMaxCadence** (at most this many times the clip's own
rate; 0 = the controller's range, 0.5..5 x). The matched trees now play every motion at
rate 1, so the cadence is "x the clip". The user's choice ("a mix"): 2 x on the player
mech (`Mech Player`, `NetworkedPlayer`, `Player/Legs Rig Biped`, `NetMechPlayer`) and the
melee golems (`Golem Mace`, `Golem Sword`, `Golem Throwing Axe`, `Net Golem Mace`), so
they step at most at the mech's old top-speed pace and glide faster than that (planting
lets go past about 2 x the feet); the elites and ranged golems are matched fully.

**Stride before cadence (20 Dec 2026).** By default the pace follows the speed first.
`AnimatedModel::strideBeforeCadence` (with foot planting on) lets the steps widen up to
that many times the clip's first, and only then raises the pace. The biped mech and the
elites now move at the jog's own pace with 1.25 x steps (Fast Legs 2.3 m/s; elites 2.3 /
1.8), set with `strideBeforeCadence` and `footMaxStride` 1.25; the mech's auto-run
(4.6 m/s) doubles the pace (`strideMaxCadence` 2). Measured on the rig: the jog holds a
1.25 x stretch with no slide to speak of; the walk (feet down 82 % of its cycle) only
about 1.2 x.

## Animation plan, step 3 (20 Dec 2026): events on clips

A clip can carry **events**: a **moment** (`Hit`, `Fire`, `Footstep`) or a **window** with a
start and a length (`Active`, `Trail`, `Cancel`). They belong to the clip, not to a controller
state, so every controller that plays the clip agrees. Each has a name, a time in the clip's own
seconds, an optional length, and a free number, text and asset id for whoever hears it (a
footstep's foot, an effect to play).

**The file.** `<MODEL>.animevents` beside the model, same folder and name
(`Models/Golem model/LEGS_Biped.animevents` for `LEGS_Biped.glb`), JSON, by clip name:

```json
{
  "version": 1,
  "model": "LEGS_Biped",
  "clips": {
    "LegsBiped_Jog": [
      { "name": "Footstep", "time": 0.0, "text": "L", "auto": "feet" },
      { "name": "Footstep", "time": 0.5, "text": "R", "auto": "feet" }
    ]
  }
}
```

Optional keys: `duration` (a window), `number`, `text`, `asset`, `auto` (the tool that made the
event; a tool replaces only its own, so events added by hand survive it). It is a Text asset:
it gets a `.meta`, Cook ships it next to the `.cmodel` (`Tools/Cook/Cook.cpp`), and it hot
reloads (`ResourceManager::GetModelEvents` / `GetModelEventTable`: a new, changed or deleted
file is read again after a refresh; a re-imported model has its events found again by clip
name). A clip the file names that the model does not have, or an event past its clip's end,
is said in the Console; the rest still loads. Code: `Animation/AnimationEvents.h`.

**When an event fires** (`AnimationEventTracker`, tested in `AnimationTests`):

- as the clip's clock passes it, on the clip's own clock: a long frame fires every event it
  passed, in order; a looping clip fires them every cycle (at most 4 cycles in one update); a
  clip played backwards fires them backwards; one entered exactly on an event (an attack's
  frame 0) fires it;
- `Speed` 0 (a hit stop), Pause and an update that does not advance fire nothing; they carry
  on where they stood;
- a window "begins" when the clock enters it (or a state is entered inside it) and "ends"
  when it leaves, when its clip stops being the one that fires, when the file is reloaded,
  or at the clip's end at the latest. Every Began gets its Ended, except when the entity is
  destroyed (its scripts go with it);
- **only the newest state fires**: during a crossfade the state being faded TO fires from the
  moment the fade begins, and the state being faded out fires nothing more (its open windows
  end then). A blend tree fires its heaviest motion's events. A switch that keeps the cycle's
  place (`keepPhase`) does not fire again what is exactly at the place it starts from (the
  state it left has just fired its own there);
- only while Playing: nothing in the Editor (the Timeline's preview will show them there).

> The plan had "each side of a crossfade fires while its weight is above one half" (Unreal's
> way). Changed while building it: the Set 1 clips have events on frame 0 and 1 (the blaster's
> and cannon's `Fire`, the hit reactions' `Impact`), entered with 0.03 to 0.1 s fades, so they
> would never have fired. "The newest state fires" never loses one and never fires one twice.

**The animator's side.** `AnimatorInstance::EventSpans()`: after each `Update`, what the clip on
screen did (its clock before and after, in cycles, counted the way it plays). Each playing of a
state (entered by a transition, `Play` / `CrossFade`, or `Reset`) has its own serial. Reading it
changes nothing: the poses are bit-identical to before (the 720,000-frame comparison).

**Delivery.** `AnimatedModelSystem` runs each entity's tracker after its pose and sends what
fired as `AnimationEventMessage` on the engine bus (`Animation/AnimationEventMessage.h`: the
entity, the kind, name, clip, state, time, length, number, text, asset). Scripts get them as
`EntityScript.OnAnimationEvent(AnimationEvent e)` at the start of the next frame, before
`OnUpdate`, on the entity whose animation it is and on each of its ancestors, nearest first
(`EntityScriptSystem`; `Scripting/Bindings/AnimationEventBindings.cpp`). So a script on the mech
hears its arm's `Hit`, and `e.Source` says which part. A clip played without a controller fires
its events too.

**Making the files.** `Tools/animation_events.py "<project>" [--apply]` writes them for the Set 1
models from two sources, each tagged with `auto`:

- `markers`: the Blender markers in `Assets/Animation/**/<MODEL>.clips.json` (`fire`, `cancel`,
  `impact`, `land`, `release`, `charge_start`, `boost`, `brake`, `takeoff` ... become `Fire`,
  `Cancel`, `Impact`, `Land`, `Release`, `ChargeStart`, `Boost`, `Brake`, `TakeOff`; a trailing
  side goes to the text). A clip whose length changed since the markers were made is skipped.
- `feet`: a `Footstep` at each foot's touchdown in the locomotion clips (the walk / jog / run /
  strafe / back motions of the trees `make_controllers.py` measures the feet of: `LEGS_Biped`,
  `ENEMY_Fodder`), with the foot in its text (`L`, `R`; the golem `FL`, `FR`, `BL`, `BR`). A foot
  comes down at the first frame where it is near its lowest and has (all but) stopped dropping.
  On the 12 clips that also have the artist's `step_` markers it finds exactly the marked
  frames, and on the 20 Dec heavy run clips frame 0 and half way, where their build script
  puts its markers (those are not in a `clips.json`).

Run it again after a re-export. Each copy of a model in `Assets/Models` gets its own file from its
own clips. The files it writes read back in the engine and write out byte-identical.

Editing them in the Animator panel came with step 4 (the Timeline), and gameplay acting on them
with step 5 (below).

## Animation plan, step 4 (20 Dec 2026): the Timeline in the Animator panel

Under the state graph (drag the bar between them; the arrow folds it). Select a state and its
clip is shown on a bar of frames, with its events as tracks: one row per event name, a gold
diamond for a moment, a blue bar for a window. A blend tree shows one motion's clip at a time
(the list next to the title): its events fire while it is the heaviest motion.

- **Edit:** click a mark to select it (its fields are at the top of the properties column:
  name, with the usual names in a list; moment or window; frame; length; number; text; an
  asset dropped from Assets); drag it to move it, drag a window's ends to resize it.
  Double-click a track to add a moment there (on the last row it is called `Event`; rename
  it). Right-click for Delete, Duplicate, and moment / window. **Delete** removes the
  selected event. Times snap to the clip's frames (**Snap**; hold Alt while dragging not to);
  the frame rate is 30 unless changed in the field next to the frame number.
- **Play:** the playhead moves with Play / Pause (Space), the frame buttons, the frame field, or
  a click or drag on the bar of frames or an empty track; **Loop** wraps it. Outside Play,
  **Pose entity** shows the clip at the playhead on the selected entity, if it has the model
  (`AnimatedModelSystem::PreviewClip`, for that frame only: nothing in the scene changes, and
  the entity's own animation carries on when the Timeline lets go).
- **Asset:** a sound or an effect prefab on an event plays by itself in game (step 8, below);
  the properties say what it will do, or that nothing plays it.
- **Save** (the panel's) writes each changed events file (`ResourceManager::SaveModelEvents`),
  in the engine's own layout, so the file stays as the tool wrote it apart from what was
  changed, and the controller only if it changed (when only events changed, its file is left
  as it is). Undo covers the events too, and keeps the selected state selected, so the
  Timeline shows the edit undone. An events file that changed on disk since the panel read
  it is not overwritten (Reload reads it again). Events
  made by `Tools/animation_events.py` are a little dimmer; one changed here loses its `auto`
  tag, so the tool leaves it alone from then on.
- The events belong to the clip (Decision 8): the Timeline says which other states, here and
  in other controllers, play the same clip. A state whose clip has events (a blend tree: any of
  its motions' clips) has a small gold diamond at the top right of its node.

Code: `Editor/src/ImGui/Panels/ImGuiPanel_AnimatorTimeline.cpp`; the document keeps the events
it edits per model (`AnimatorDocument::AdoptEvents`, `Events`, `ChangedEvents`), so an events
file read for the first time is no edit to undo and does not mark the document unsaved.

## Animation plan, step 4b (20 Dec 2026): the preview beside the graph

So the Scene view need not be open beside the Animator panel (the user's request), the panel
shows the animation itself, to the right of the graph and above the Timeline.

- **What it shows:** the clip source model by itself (the model the Timeline uses: the selected
  entity's, or the one remembered from it, or the one chosen under Advanced), posed at the
  Timeline's playhead: scrubbing, Play, Loop and the frame steps all move it. With no state
  selected, or a state with no clip, the model stands in its rest pose. Nothing in the scene is
  made, changed or marked unsaved.
- **Layout:** a bar between the graph and the preview shares the width (drag it); the arrow at
  the preview's top left folds it into a strip at the graph's edge, and opens it again. Play /
  Pause there plays the Timeline's playhead (Space too, when the preview has the focus), so it
  works with the Timeline folded.
- **Mouse:** drag to turn round the model, right or middle drag to move, the wheel to zoom,
  **F** or a double-click (or **Frame**) to frame the whole model again.
- **Over the image:** the clip's events as the playhead reaches them (a moment for 0.4 s,
  fading; a window while the playhead is in it), in the Timeline's colours; the clip's name and
  the frame at the bottom.
- **The floor and grid** are at the model's ground, its y = 0, where the game puts the ground:
  a foot that sinks below them sinks into the game's ground too (the biped's run clips go about
  0.09 model units under it). The grid is a debug drawing in the Grid category: the Scene view's
  Gizmos switch turns it off here too.
- **Off in Play mode**, and not rendered while folded or while the panel is closed or behind
  another tab.

How it is drawn (`Editor/src/Animation/AnimatorPreview.{h,cpp}`): a viewport of its own
(`ViewportPanel`, Scene role) with a camera that turns round the model, and render proxies of the
preview's own, one per primitive of every node with a mesh, as `RenderExtractSystem` draws an
entity's model (the node's pose and skin palette from `EvaluateModelPose`, the model's own
materials). They are parked 5 km above the scene and 1 km from the Shader Graph preview's place
(`AnimatorPreviewSetup::kPlace`), and no preview camera sees farther than 600 m, so neither
preview shows the other or the scene. Their user data is 0 (no entity), so the Scene view never
picks them. The lighting is the open scene's sun and sky, as in the Shader Graph preview: a scene
whose only lights are point or spot lights gives a dark preview (one with no lights at all gets
the renderer's own sun). The sums (the camera, the mouse, the floor, the grid, the
events named) are in `Editor/src/Animation/AnimatorPreviewSetup.h`, tested by `AnimationTests`.
The panel's side (which model and clip, the buttons, the names) is
`Editor/src/ImGui/Panels/ImGuiPanel_AnimatorPreview.cpp`.

## Animation plan, step 5 (21 Dec 2026): gameplay timing from the events

The mech's and the golems' melee no longer carry typed-in clip times: a hit lands when its clip
says `Hit`, the next attack may start when it says `Cancel`, and so on. Retiming a clip in the
Timeline retimes the gameplay, with no script change.

**Asking ahead: `Animator.EventTime`.** Some gameplay has to know before the event comes: the
mace combo's next hit, the HUD's cooldown, when a golem must start its swing. `EventTime(state,
name)` gives the seconds from the start of `state` to the first event `name` on the clip it plays,
at Speed 1 and the state's own speed (a Hit on frame 25 of a state at 1.2 x: 0.694 s);
`EventEnd` a window's end; `HasEvent`. A state played backwards meets its events from the clip's
end; a blend tree uses its heaviest motion's clip over its cycle. From
`AnimatorInstance::EventTime` with the events beside the renderer's model (the table the
animation system fires from), through `ManagedAnimatorEventTime` in
`Scripting/Bindings/AnimatorBindings.cpp`. `AnimationTests` checks it against when the events
really fire.

**The events on the clips.** `Tools/animation_events.py` has a third source, `timing` (its
`TIMINGS` table), with the attack clips' gameplay moments put exactly where the scripts had them,
so nothing plays differently on the day it changed:

| Model | Clips | Events |
|---|---|---|
| `TORSO_Specialist` | `SwordSlash1/2_Attack`, `SwordThrust3_Attack`, `MaceSlam1/2_Attack`, `MaceSlam1_AttackChain` (L and R) | `Hit` and `Cancel` on `MoveTiming`'s frames (22/27, 20/25, 23/28; the slams 25/31), a `Trail` window from 0.22 s of play before the hit to 0.12 s after it (in clip time, so the 1.2 x slams' windows are wider) |
| | `AxeThrow_L/_R` | `Release` on 25 (`axeReleaseSeconds`) |
| `TORSO_Spinner` | `SwordSlash1/2_Attack`, `SwordSpin3_Attack` (L and R) | `Hit` / `Cancel` 21/28, 17/26, 12/40; hit 3 also an `Active` window 12 to 24 (`swordSpinHitSeconds`), and its `Trail` lasts to its end |
| | `MaceSpin_Start`, `MaceSpin_Hit` (L and R) | `Hit` on 30 and 20 (the old `MechMaceCombo` timeline) |
| | `AxeThrow_L/_R`; `SpinStart` | `Release` on 25; `Active` from 14 (when the blade starts to turn: `SpinContactDelay`) |
| `ENEMY_Fodder` | `Fodder_MeleeSlash`, `Fodder_SwordSlash_L/_R`; `Fodder_SwordSlam` | `Hit` on 15 (at 1.19 x: 0.42 s, the 0.7 s / 0.6 Release At); the slam on 21, where its weapon socket stops (no golem plays it yet) |
| `ENEMY_Elite` | `Elite_MeleeSlash` | `Hit` on 17 (the elite move's 1.3 s x 0.44) |

A clip whose length changed is skipped (its frames may not fit any more), and a clip with an
event of the same name made by hand gets none (moving a tool's event in the Timeline makes it
yours). Every copy of a model gets its own file (`Models/TORSO_Spinner.animevents` and
`Models/Golem model/TORSO_Spinner.animevents` are new).

**The mech** (`MechBodyAnimation.cs`, `MechMaceCombo.cs`, `MechAxeBoomerang.cs`): only the
torso's events count, and each attack knows its state's name (`MechAnimation.AttackState`), so an
event goes to the attack whose state sent it.

- A sword or mace swing's damage waits for its state's `Hit`; the other arm and the next attack
  wait for its `Cancel` (the HUD counts down to its time); its trail is lit through its `Trail`
  window; the Spinner's sword hit 3 stays live all round until its `Active` window ends.
- The Spinner's mace combo (`MechMaceCombo` 2.0) keeps no timeline of its own: it reads where the
  torso is every frame (state, `NormalizedTime`, `StateLength`). Each attack accepted is owed the
  next `Hit`; the next attack may come from one frame after a hit until just before the clip in
  play ends, and if none has come by then the combo lets go of `AttackHeld`, so the clip in play
  is the last and no turn plays a smash nobody asked for. The mace waits for the wind-down to
  reach rest. Tested by itself (`MaceComboTest`, a simulated torso: held for ten and more hits,
  let go at every phase from 12 to 240 fps, hit stops, hitches, clips without `Hit`).
- The throwing axe leaves the hand on the throw clip's `Release`; Spin's blade hits from
  `SpinStart`'s `Active` (the torso only enters SpinStart from rest, so a Spin begun mid-swing
  now waits for the swing, as it looks).

**The golems** (`EnemyAnimation.cs`, `EnemyWeapon.cs`): a melee move's damage lands on its slash
clip's `Hit` (`GolemAnimation.SlashState` names the state), and the slash is started late enough
that its `Hit` meets the move's Release At, so the warning lane and the attack sound stay right.
A clip that strikes later than the Release At moves the release, the lane and the sound with it.
Ranged moves keep their own timing; `ContactSeconds` (an equipped weapon's own Fire clip: no Set
1 golem has one) is as it was.

**When the event is not there** (Decision 19): a clip without it keeps the old number
(`MoveTiming`, `swordSpinHitSeconds`, `trailLead/TailSeconds`, `axeReleaseSeconds`,
`SpinContactDelay`, `MechMaceCombo.StartHitFallback` / `LoopHitFallback`, the move's Release At)
and the Console says once which state lacks which event. An event that has not come 0.25 s after
its time (its state was cut short, say by the Damage Amp clip) happens anyway; if the state is
still playing then, the Console says that too.

**Timing.** A state a trigger starts begins at the end of the update that takes the trigger, and an
event reaches the scripts at the start of the frame after the animation passed it. So a hit now
lands one to two frames (at 60 fps, 17 to 33 ms) later than the old timers made it: they counted
from the click and landed about a frame before the strike was on screen; the event lands it the
frame after. A hit stop holds the clips and their events, so it holds the hits that wait for them.
Checked on the real models (`eventsim`, outside the repository): every attack the scripts start
plays the state they name, `EventTime` gives the old numbers, and each event fires from that
state 1 to 2 frames after its time, counted from the update that took the trigger.


## Animation plan, step 7e (21 Dec 2026): weight, and foot planting that keeps time

**Why the player's legs snapped (found 21 Dec, on the real legs and controller).** With foot
planting on (the user had turned it off on `Mech Player`: "not timed well and the legs had
snapping animation when running"):

- a foot counted as down as soon as it was below `footPlantHeight`, so the heavy run's foot was
  held while it was still reaching forward near the ground (at 8 m/s, three frames before it
  touched), 0.45 model units behind and 0.12 above where the clip puts it, for its whole stance;
- a foot that let go blended back to the animation from where it had been held in the WORLD, a
  place the body had left: at a run it was dragged behind for 0.12 s, then snapped forward (at
  the dash, 0.6 m in one frame);
- the biped prefabs' `strideBeforeCadence` 1.25 (set for the old jog-only speeds) slowed every
  clip to 0.8 x with planting on and stretched each step 1.25 x past the clip, beyond the leg's
  reach at touchdown, so the foot let go and waited 0.12 s before planting late;
- the body's speed was read from one frame's movement, but physics moves bodies in whole 1/60 s
  steps: at any other frame rate a frame moves none, one or two of them, so the speed jumped
  between 0 and twice the real one, and planting let go and grabbed again.

**What foot planting does now** (`FootPlanter` in `ModelPose.h/.cpp`):

- a foot is down only while it is low AND still on the ground: it moves slower than 0.3 x the
  body's speed + 0.15 leg lengths a second (`FootPlantingSettings::stillSpeed`, `stillFloor`),
  over the ground and up, with the body's own turning left out (so turning on the spot counts as
  standing). It plants as the clip's foot lands and lets go the first frame it moves on;
- a planted foot is held where it touched from the first frame; only its height eases onto the
  ground the probe found (`plantSeconds`);
- a foot that lets go blends back from where it was drawn last frame, relative to the body, so it
  moves on with the animation at once;
- the stride eases to a new speed over about 0.08 s (a crossfade changes the feet's speed fast),
  and the body's speed is eased from the time between its moves (`EaseFootVelocity`: within 5 %
  at 144 fps, exact at 60);
- `SolveTwoBoneIK` keeps turns under 0.45 mrad (they were dropped: a held foot sat up to a
  millimetre off).

On the biped prefabs `strideBeforeCadence` is back to 1 (the heavy run clips match their speeds,
so planting on or off plays them at the same pace), and `Mech Player` has `footPlanting` on again.
Measured on `LEGS_Biped` with `AC_LEGS_Biped`: start, run, a turn into a strafe, a stop, a dash,
its brake and a run again, at 40, 60 and 144 fps with the body moving in physics steps: planted
feet slide nothing, and a foot's place against the clip's never changes by more than 5 cm in a
frame (before: 0.6 to 0.85 m at the dash, planted feet sliding up to 0.19 m). Every gait at 0.95
to 16 m/s, forward, sideways and back: at most 1 to 4.4 cm.

**Weight.** New on `AnimatedModel` (Inspector, saved; all off by default, so nothing else
changes):

- **footSettleDepth**, **footSettleSeconds**: at each footfall `footPelvis` dips this many model
  units and springs back (lowest at `footSettleSeconds`, back by about three times that, 3 %
  past rest at most). Feet landing within 0.06 s of each other (a trot's diagonal pair) dip it
  once; a pelvis already that low is not pushed further, so quick steps keep it low with a small
  dip at each instead of sinking it. Applied after the feet are read: a planted foot stays put
  and the knee bends; a swinging foot keeps its animated place. Footfalls are the clip's own
  plants and the steps below.
- **footStepDistance**, **footStepHeight**, **footStepSeconds**: while the clip's feet stand (an
  idle, an attack: the controller's feet speed is 0), a planted foot more than
  `footStepDistance` leg lengths from where the pose wants it (the body turned on the spot)
  lifts on an arc `footStepHeight` leg lengths high and lands there after `footStepSeconds`.
  The foot furthest out goes first; neighbours (the same side or end) never step together, so a
  biped steps one foot at a time and four legs in diagonal pairs; a foot held past its reach
  whose neighbour is stepping lets go as before. 0.3 s after the last step, a foot still 0.4 x
  that far out steps home too (the tidying step after a turn). With `footStepDistance` 0 a foot
  is held until out of reach, then glides back, as before. Measured on the golem rig turning
  180 degrees at the golems' 240 degrees/s: before, feet were held until 0.7 to 1.5 leg lengths
  out of place (the legs swept round under the body); now they step in diagonal pairs.
- A step of its own sends `Footstep` from the legs' entity (Play only), with the foot's label
  as its text: `L` / `R` (the model's +X is its left), or `FL` `FR` `BL` `BR` with more than two
  legs (front = the model's +Z), the same as the clips' `Footstep` text. No clip, no state.

Set on the prefabs (the biped legs: `Mech Player`, `NetworkedPlayer`, `Player/Legs Rig Biped`,
`NetMechPlayer`, both elites; the golem body: the six golems and the two network golems, with
`footPelvis` `Hip`):

| | footSettleDepth | footSettleSeconds | footStepDistance | footStepHeight | footStepSeconds |
|---|---|---|---|---|---|
| biped legs (`Hips` at 3.1 model units) | 0.06 | 0.1 | 0.15 | 0.1 | 0.25 |
| golem body (`Hip` at 1.43) | 0.1 | 0.1 | 0.15 | 0.12 | 0.2 |

Scenes that place these prefabs pick the new values up when the Editor opens them (the prefab
changed); save them to keep it.

**Where a foot is.** The legs `footLegs` names are found with foot planting on or off, so
`Animator.FootPosition("L")` (C#; `ManagedAnimatorFootWorld` in `AnimatorBindings.cpp` v1.5,
`FootPlanter::FindLeg` / `FootWorld`) works on the player's legs either way. The sounds and dust
that use it are `FootstepEffects` (`Docs/Animation.md`).

**Tests.** `AnimationTests`: the stance (a low foot still reaching is not planted; it plants as it
stands and lets go the frame it moves on; the drawn foot never jumps), the plant held from its
first frame, the eased body speed (144, 40 and 60 fps physics steps; standing again after a
stop) and a stance held at 144 fps sliding nothing, labels and neighbours, `FindLeg` and
`FootWorld`, steps on the spot (they lift about `footStepHeight` and all land; never two
neighbours; the furthest first; the tidying step; none with `footStepDistance` 0 or while the
feet walk), the spring (depth and time of the dip, two feet once, quick steps not sinking, the
swinging foot kept, none at depth 0, quarter-second frames calm), `Release`, and the stride
easing. The tests of step 7d that moved the body over a still pose now move the clip's foot as a
stance does.


## Animation plan, step 6 (21 Dec 2026): layers, masks and additive animation

**What a layer is.** A controller may have layers above its own states (the base layer). Each is
a state machine of its own (its states, transitions, entry state and clock) on the controller's
parameters. After the base layer's pose is made, each layer, bottom to top, goes on top of it on
the bones of its mask, by its weight (0..1):

- **Override**: the layer's pose replaces the pose below (mixed by the weight).
- **Additive**: what the layer's clip does since its first frame is added to the pose below, in
  each bone's own frame: rotation below x (first^-1 x now), position + (now - first), scale x
  (now / first). A recoil made on the idle stance adds just its kick to a swing. A blend tree's
  first frame is its motions' first frames at the weights now.
- **Mask**: bone names, each by itself. A bone's children move only if they are named too; they
  still follow it as children do. No names: every bone. A name the model lacks is said once in
  the Console; the layer still plays. Nodes with authored matrices never move.
- **A state with no clip shows nothing** on a layer: the pose below shows through. Layers rest in
  such a state ("Empty") and fade into a clip and back. A fade shows as much of each side as it
  has (from Empty: none of the one, then more and more of the other), and a fade interrupted is
  frozen at what showed, by how much of it showed, so a refire mid-fade does not jump.
- **Weight**: the file's (the layer's settings), changed while playing by
  `Animator.SetLayerWeight` or the panel's live slider. At 0 a layer still runs (its states
  change and its clock goes on) but shows nothing and sends no events.
- **Parameters are shared**, bottom first: a layer sees what scripts set and what the layers below
  left; a trigger it uses up is gone for the layers above. A trigger that "resets when the state
  changes" is reset by the layers whose transitions test it, when their states change, and by the
  base layer for all the others. So a controller without layers behaves exactly as before.
- **Events**: each layer's clips send events while its weight is above 0, with
  `AnimationEvent.Layer` (C#) / `AnimationEventMessage::layer` saying which layer (0 the base, 1 the
  first above it ...). Each layer keeps its own windows; at weight 0 they end.
- **Stride matching** in a layer's blend tree uses the same ground as the base layer.

**The file.** An optional `"layers"` list after `"transitions"`, written only when there are
layers (every other file stays byte for byte as it was):

```json
"layers": [{"name": "Recoil", "blend": "Additive", "weight": 1.0, "mask": ["TorsoLower", "TorsoUpper"],
            "entryState": 0, "states": [...], "transitions": [...]}]
```

`blend` is `"Override"` (the default) or `"Additive"`; `weight` defaults to 1, `mask` to every
bone. The states and transitions are as the base layer's, on the controller's parameters. At most
16 layers; names unique, not empty, at most 256 characters and not `"Base Layer"`; a weight in
0..1; at most 4096 bone names of at most 1024 characters; a layer's own mistakes are reported with
its name; a layer has no layers of its own. In memory each layer keeps a copy of the
controller's parameters (`SyncAnimatorLayerParameters` after changing them; validation says when
one is out of step). An engine built before step 6 ignores the list and plays the base layer
alone, and **an Editor built before step 6 drops the layers when it saves the controller**:
rebuild before opening a layered controller in the Animator panel.

**The Animator panel.**

- *The layer bar* above the graph: `Base Layer`, then each layer (bottom to top, left to right),
  `+ Layer` (Additive or Override), and a right-click menu on a layer to move it or delete it.
  The graph, the state and transition details, the Timeline and the preview show the chosen
  layer; the parameters are the controller's for every layer.
- *Layer settings* at the top of the properties: its name, blend, weight and mask. The mask is the
  clip source model's bones as a tree of tick boxes (right-click a bone to tick or untick it with
  its children); names the model does not have are listed in red with an x; without a model, one
  name per line.
- *Live instance*: the chosen layer's state, fade and time on the selected entity, and a slider
  for its weight there (that instance only, until it restarts).
- The editor section of the file keeps each layer's graph layout (`"layers": [{"positions",
  "anyState"}]`), also only when there are layers.
- Fixed on the way: deleting a parameter now also renumbers stride matching's speed parameter in
  a blend tree (it used to keep pointing at the next parameter).

**C#** (`Animator`; layer 0 is the base layer, as in Unity): `LayerCount`, `GetLayerIndex(name)`,
`GetLayerName(layer)`, `GetLayerWeight(layer or name)`, `SetLayerWeight(layer or name, weight)`,
`LayerStateName(layer)`, `LayerNextStateName(layer)`, `IsInLayerState(layer, state)`. A weight set
by a script is kept on the `AnimatedModel` (`layerWeights`) and applied before every update until
the controller changes or play stops; it is local to this machine and is not synced (it is not a
parameter). Before the animator's first update the questions answer from the controller asset.
Through `ManagedAnimatorLayer`, `ManagedAnimatorLayerName` and `ManagedAnimatorSetLayerWeight` in
`Scripting/Bindings/AnimatorBindings.cpp` (v1.6). `AnimationEvent.Layer` comes from
`AnimationEventMessage::layer` through `ScriptRuntime::DispatchAnimationEvent` (one more argument).

**The mech's recoil.** `AC_TORSO_Specialist` and `AC_TORSO_Spinner` play the shoulder recoil on an
Additive layer, `Recoil` (`Tools/make_controllers.py`, `shoulder_recoil`), instead of as base
states: `Empty`, then `CannonFire_L` / `_R` (the Specialist, by `ShoulderSide`) or `ShoulderFire`
(the Spinner) on `ShoulderFire` from any state, again if fired again, back to `Empty` at the
clip's end. The mask is the torso and shoulders (the user's choice): `TorsoLower`, `TorsoUpper`,
and the Specialist's `Shoulder.L` / `Shoulder.R`. The arms keep their swing and get the kick as
children (the Spinner's arms hang from its disc on `TorsoLower`, so they get only that part of
it; add `ArmUpper.L` / `ArmUpper.R` to the mask for the clip's own 7 degrees). `MechBodyAnimation`
now fires the recoil during a swing or the mace combo when the torso has the layer
(`MechAnimation.RecoilOnTop`) and takes the attacks' events from the base layer only. The elite's
recoil is as it was. On the real torsos (`rigcheck`, outside the repository): fired at rest,
the kick is as before (`TorsoUpper` 7.5 degrees against 7.3, at the same moment; Spinner 3.9
against 3.6); fired during a sword slash, it lands 0.13 s after the shot on top of the swing
(before, it would have waited 2.1 s for the swing to end); the swinging arm's own turn does
not change.

**Tests.** `AnimationTests` checks the layers (validation, the file both ways, override and
additive by weight and mask, exactly reproducing an additive clip on the pose it was made on,
the bone's own frame, empty states, fades in and out, a refire frozen mid-fade by its share,
triggers shared bottom first, which machine resets which trigger, a layer's events, copies, a
blend tree on a layer) and the panel's document (layer edits on the chosen layer, parameters
followed into every layer, undo, the order of layers and the chosen one, layouts saved and
loaded), 542 checks; with `Assets`, every project controller. A planted fault in any of 40 places
fails it. Outside the repository: 720,000 frames of 2,000 random controllers without layers give
the same poses, states, clocks and events before and after this step, and every project
controller is written back byte for byte the same by the engine and by the editor.

## Animation plan, step 8 (22 Dec 2026): cues on clips

An event's `asset` (step 3; dropped on it in the Timeline) is played by itself when it is a
sound or an effect prefab: `AnimationCues.Play` (`Assets/Scripts/Animation/AnimationCues.cs`),
called by `MechPlayer` and `Enemy` for every event their parts hear, or by an
`AnimationCuePlayer` on any other actor. The rules (where, how loud, how many, the prefab's
`EffectLife`) are in `Docs/Animation.md`, "Cues on clips". No events file changes: the asset was
already in the format, and no file in the project has one yet, so nothing plays until one is
dropped.

**Engine.** `AnimationEvent.AssetPrefab` / `AssetSound` (C#; `ManagedScripts/Runtime/AnimationEvent.cs`
v1.2) give the asset as a `Prefab` or an `AudioClip`, or null, by asking what it is
(`AnimationEvent::AssetKindInternal`, `Scripting/Bindings/AnimatorBindings.cpp` v1.7: the same
`EntityContext::IsPrefabAsset` and `IsAudioAsset` tests `Prefab.Instantiate` and
`Audio.PlayClipAtPoint` make). `Prefab.FromId` (internal, v1.1) makes the `Prefab`. The
Timeline (`ImGuiPanel_AnimatorTimeline.cpp`) shows under the asset what the game will do with
it, and the list of usual names has `Cue` for an event that is only there to play one.

**Tests** (outside the repository): `AnimationCues.cs`, `AnimationCuePlayer.cs` and the real
`AnimationEvent.cs` against stand-ins for the engine, 103 checks: sounds and effects at the
part, a bone, a foot; the volume and size from Number; moments, windows beginning and ending;
the kinds asked once per asset; repeats; the voice limit and who makes way; the distances; a
prefab without `EffectLife` removed the frame after, warned about once and refused, one with it
looked at once; a new Play session starting afresh. A planted fault in any of 52 places fails
them. The scripts build with and without System.Core; the two C++ files add no warnings
(clang).

## After the review (22 Dec 2026, after the review): whose a controller is, the golems' Cancel, the Timeline

A review of the plan as built (`claude/review-animator-plan.md` in the project's notes) found two faults in the golems'
controllers and several things that made the tools awkward. This section is what changed. No engine (runtime) file
changed: the Editor's Animator panel, `Tools/make_controllers.py`, the Set 1 controllers and one new script.

### Whose a controller is
- `Tools/make_controllers.py` marks every file it writes: `"generatedBy": "Tools/make_controllers.py"` (the engine's
  reader ignores keys it does not know; older Editors too).
- The Animator panel shows a notice under the controller's name when the open file has the mark and no layout of the
  panel's own (`AnimatorDocument::GeneratedBy`).
- A Save in the panel writes the panel's layout (`"editor"`) and never the mark: the controller is then the user's.
  Saving only events (the Timeline) does not write the controller's file, so it stays the script's.
- The script leaves a controller that has an `"editor"` section alone and prints `KEPT`; `--force` writes over it.
- So a controller is changed in the script OR in the panel, not both. `Set1/README.md` still lists what the script
  would write; for a kept controller the file itself is what counts.

### The golems' Cancel, and their hit reactions
- `Cancel` (golems, and the shoulder weapons' charge) is now "Reset when the state changes". `EnemyWeapon.CancelAttack`
  sends it whenever an attack is called off, also before the slash has started (since step 5 a slash can start later
  than its attack) or when a hit reaction has the body. Nothing used it there, it stayed set, and it cut the next slash
  0.08 s in, while the damage still landed at the move's time: a hit with no swing.
- `AC_ENEMY_Fodder`: the hit reactions now come before the cancels in the list and may interrupt a blend. A golem hit in
  mid-slash gets `Hit` and `Cancel` in one frame; with the cancels first it faded to Idle for 0.25 s and the reaction
  began 0.28 s late.
- Checked on the real controllers with the engine's animator: a stale Cancel no longer cuts the next slash (fodder and
  elite); Hit + Cancel mid-slash starts the reaction on that frame; a Cancel mid-slash, and one sent during the 0.05 s
  fade into the slash, still cancel it; a hit during the Idle -> Move fade reacts at once.

### The Timeline
- **Zoom:** the wheel zooms the bar about the mouse (up to 64 x); Shift + wheel or a middle drag moves it; `Fit` shows
  the whole clip; while playing zoomed in, the bar follows the playhead. A new clip starts at the whole clip.
- **The state's speed:** when the state (or the tree's motion) does not play the clip at 1 x, the header says so and
  how long the clip lasts in game.
- **The state's blends on the bar:** orange under the frame numbers, with a line down the tracks: where a transition
  with an exit time starts to blend out, for the fade's length; green: how long the state blends in. In the clip's own
  seconds (a fade of d seconds covers d x the state's speed). Hover for the words. Not for a blend tree.
- **A clip's events as a whole** (right-click an empty track): `Copy this clip's events`, `Paste ... (in place of this
  clip's)`, and `Copy these events to <mirror>` when the model has the mirrored clip (`_L` / `_R`, `.L` / `.R`,
  `Left` / `Right`). A side in an event's Text is swapped for the mirror (L / R, FL / FR, BL / BR, a bone's `.L` / `_L`
  ending). A copy that equals a tool's event already there stays the tool's; the others are the user's. Undo covers it.
- **Events still called "Event"** (the name a double-click gives) are drawn with an orange outline and row name, and a
  line above the tracks counts them, here and on the model's other clips.
- **Sounds:** with `Sound` on, a sound dropped on an event is heard as the playhead passes it while the Timeline plays,
  outside Play: through the Asset Browser's clip preview (`ECSAudioSystem::LoadPreview`), so one sound at a time, at
  full volume, not placed in the world. Effects are not shown.

### One step after a Blender export
`Tools/refresh_animation.py` (or `Tools/refresh_animation.bat`, by double-click) runs `make_controllers.py --apply` and
`animation_events.py --apply` and says whether anything was skipped. `--check` only reports.

### Tests
`AnimationTests`: 557 checks of its own (15 new, for the mark). The Timeline's new helpers (the mirrored clip's name,
the swapped side, putting events on a clip) were run on their own: 23 checks. Not seen on screen by Claude.

### A state's speed parameter ("Speed x", 22 Dec 2026)
- A state may name a Float parameter that multiplies its Speed while it plays (`AnimatorState::speedParameter`; "Speed x"
  under the state's Speed in the Animator panel; `"speedParameter"` in the file, written only when set, so other files
  stay as they were and an engine built before this plays the state at its own Speed).
- Read every update, so it may change while the state plays. 0 holds the state, a negative value plays it backwards; a
  product too big to hold counts as x 1. `AnimatorInstance::StateSpeed(state)` is the state's speed now; `StateLength`,
  `EventTime` (the scripts' `Animator.StateLength` / `EventTime`), the events' direction and stride matching use it.
- Without one, a state's speed is exactly its `speed` as before.
- Removing the parameter in the panel unsets it; so does changing it to another type. Validation: a Float parameter.
- **Set 1:** `Tools/make_controllers.py` (`state(..., speed_by=)`, `attack_speed`) gives every melee state (the swings,
  their recovers, the Spinner's mace combo, the mace's own slams) the Float `AttackSpeed`, 1 by default: nothing plays
  differently until a script sets it. `AC_LEGS_Biped`, `AC_LEGS_Ball`, `AC_TORSO_Specialist`, `AC_HEAD_Specialist`,
  `AC_TORSO_Spinner`, `AC_ARM_CrystalMace`: the parameter added last (no other parameter's number moved) and
  `speedParameter` on those states; nothing else changed (compared as data). The mace chain's 1.2 x stays the states'
  own Speed (`MACE_CHAIN_SPEED`), so the two multiply.
- **The door:** `MechAnimation.AttackSpeed(part, rate)` (0.1 .. 4). Give every part the same value. Nothing calls it yet.
- **In multiplayer** the parameter takes one more of a network object's 64 synced slots per controller that has it.
- **Tests:** `AnimationTests` 584 checks of its own (27 new); 6 of 6 deliberate errors caught. On the real
  `AC_TORSO_Specialist`: at AttackSpeed 1.5 a mace slam and its recover each take 2/3 of their time.

### The old frame table is gone from the scripts (22 Dec 2026)
- `MechBodyAnimation.MoveTiming` (the Set 1 swings' hit and cancel frames, typed in before the clips had events) and
  `MechMaceCombo.ChainSpeed` (a copy of the controllers' 1.2) are removed. The clips' `Hit` and `Cancel` are the only
  place those times are kept; the mace chain's speed is typed once for the game, in `Tools/make_controllers.py`.
- A swing whose clip has no `Hit` or `Cancel` still lands and still frees the next attack: at 70% and 90% of its state's
  length (`MissingHitShare`, `MissingCancelShare`), the same for every move, and the Console says once, as an **error**
  (it was a warning), which clip needs its event. With every event in place nothing plays differently.
- Left as they were: the Inspector numbers that stand in for other events (`swordSpinHitSeconds`, the trail lead and
  tail, `axeReleaseSeconds`, `SpinContactDelay`), the mace combo's shares of a turn, and the golems' Release At (a
  designer's number, not a copy of a clip).
- `Tools/refresh_animation.py` now ends with a check that every melee state's clip has the events gameplay waits for,
  in every copy of the model's events file (`MISSING` lines if not).
- **Events in the same frame: looked at and not done.** Scripts run before the animation each frame, and every engine
  event (physics, UI, network, animation) is handed to them at the start of their next update. Handing animation events
  over in the same frame would mean running scripts a second time, after the animation and just before drawing: a new
  path for damage, spawning and destroying, for one frame (17 ms at 60 fps) of difference. Of the "1 to 2 frames later
  than the old timers", the other frame is a state starting at the end of the update its trigger arrives in, which
  every controller relies on.

### A state's time parameter ("Time from", 22 Dec 2026), and the run's arm swing
- A state may name a Float parameter that GIVES its place in its cycle instead of the clock (`AnimatorState::
  timeParameter`, Unity's "Motion Time"; "Time from" under a state's Speed in the Animator panel; `"timeParameter"` in the
  file, only when set). 0 = the clip's start, 0.5 = half way; a looping state takes the fraction, one that does not is
  held to 0..1. The state's speed and the playback speed do not move it, but a playback speed of 0 (a hit stop) holds it.
  It is entered where the parameter says. Its exit clock only grows (by how far the place moved forward, the short way
  round), so its events fire as the place passes them and none fires going back. Works on a layer's state.
- **The run's arm swing.** `AC_TORSO_Specialist` and `AC_TORSO_Spinner` have an Override layer `RunSwing` under `Recoil`,
  weight 0 in the file, masked to the arms' bones (the Specialist: `TorsoUpper`, `Shoulder.L/R`, `ArmUpper.L/R`; the
  Spinner: `Disc_Spin`, `ArmUpper.L/R`). Four states, `Forward` / `Back` / `Left` / `Right`, each one clip
  (`<Torso>_RunSwing_...`, 22 frames, left foot down on frame 0) with "Time from" = `RunPhase`; `Strafe` and `Forward`
  choose the state (0.15 s fades). New parameters, added last: `RunPhase`, `Strafe`, `Forward`.
- `Assets/Scripts/Animation/RunSwing.cs` (one per mech, called from `MechPlayer.UpdateLegsAnimation`) gives `RunPhase`
  the legs' place in their cycle every frame (one frame ahead, as the torso shows it an update later), and fades the
  layer in over 0.25 s while the mech auto-runs on the ground on legs that step, with the torso free (no swing, mace
  combo, Spin or power-up); out otherwise. Not on the ball legs (`RollingBall.Steps`): a ball has no stride.
- The clips: `Lithomachia/Engine_Import/build_run_swing.py`. The torsos' `.glb` in `Models/Golem model` have 4 more
  clips each (the exporter orders clips by name, so the numbers moved; the controllers bind by name).
- **Tests:** `AnimationTests` 613 checks of its own (29 new); 6 of 6 deliberate errors caught. The real torso
  controllers through the engine's animator: the layer's clip sits at the given phase every frame and changes state with
  Strafe / Forward.
- Not synced: the layer's weight is local, so another player's mech does not swing its arms (the network copy does not
  run `RunSwing`).
