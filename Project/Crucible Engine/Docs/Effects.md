# World effects that run themselves

An explosion, a slash, a shield pop: an effect in the world, which everyone
sees. It is an ordinary **prefab** of meshes, particle emitters and lights, and
nobody has to write a script for it:

- every mesh is told **how long it has been there**, so a shader graph can
  dissolve, grow or fade it over its life;
- a mesh can carry **its own fade**, painted into its vertices, so a slash arc
  thins out at its ends without a texture;
- one ready-made script, **`EffectLife`**, starts the effect when it is spawned
  and removes it when it has finished.

(For effects on one player's own screen, see `ScreenEffects.md`.)

## For whoever makes the effect

### Every mesh has an age and a seed

Three nodes in the shader graph's **Input** menu:

| Node | Gives |
|---|---|
| `EffectAge` | seconds since this object appeared: 0 when it is spawned, counting up |
| `EffectProgress` | how far it is through a life of `seconds` (1 unless you change it): 0 when it appears, 1 at the end, and 1 from then on |
| `EffectSeed` | a number between 0 and 1 picked when the object appeared: the same for its whole life, different for the next object |

Nothing has to be added to the mesh for this. No component, no script: the
engine starts the clock itself when it first draws the object.

- **The age counts Playing time.** In the Editor, outside Play, everything is
  at age 0. Pause holds it. An object placed in the scene starts counting when
  Play starts; a spawned one when it is spawned.
- **Off and on again restarts it.** Switch the entity (or its MeshRenderer) off
  and on again and its age starts from 0, with a new seed.
- **In the Shader Graph window** the preview's age runs from 0 to 5 seconds,
  again and again, so the effect can be watched while it is built.

Things to build with them:

| Effect | Graph |
|---|---|
| Dissolve | a noise into `Erode`'s `mask`, `EffectProgress` into its `amount`; `alpha` to the Output's alpha, `edge` times a colour into the emissive |
| Shockwave | `EffectProgress` times 0.45 into a `Ring`'s `radius`; multiply the ring by `OneMinus` of the progress so it fades as it goes |
| Grow or burst | `WorldNormal` times `EffectProgress` times a distance, into the Output's `vertexOffset` |
| Flash, then fade | `OneMinus` of `EffectProgress` into the emissive |
| No two alike | add `EffectSeed` times 20 to the noise's `uv` or `position` |
| Slash | the ready-made `ShaderGraphs/SlashSweep` graph on `VFX_SlashArc`, with an Additive material (see "A slash that sweeps" below) |

### A fade painted into the mesh (vertex alpha)

The `VertexColour` node has two outputs: `out`, the colour painted on the
mesh's vertices, and **`alpha`**, the alpha painted with it. Alpha is how a mesh
says where it is solid and where it fades out: the tail of a slash, the edge of
a shockwave disc, the end of a beam.

- In a graph, link it (times whatever else fades the effect) into the Output's
  `alpha`. The built-in shader (a material with no graph) multiplies its alpha
  by it already. Either way the alpha only shows on a material with Additive or
  Transparent ticked (see below).
- A mesh with no painted colour has alpha 1 everywhere, and so have the
  built-in shapes (Cube, Plane ...), so a graph that uses it is unchanged on them.
- **`Models/VFX/VFX_SlashArc`** is a ready-made crescent to start from: `u` runs
  along the slash (0 at the tail, 1 at the head), `v` across it (1 at the outer
  edge, the path of the blade's tip), and its alpha builds up from the tail, is
  cut short at the head and falls away towards the inner edge. It is flat, 1.5 m
  to its outer edge, and double-sided. `Tools/VfxMeshGen/make_slash_arc.py`
  makes it; change the numbers at its top for a wider or longer slash.
- **From Blender:** the alpha is the fourth number of the mesh's colour
  attribute, which the glTF exporter writes as `COLOR_0` when it is told to
  export vertex colours. A model needs nothing else: the compiled model
  already keeps all four numbers.

### Make it a prefab

1. Make an empty entity: the effect's top entity. Add the **`EffectLife`** script to it.
2. Under it, add the parts: meshes with their graph materials (tick Additive on
   the material for glows), particle emitters, a light.
3. Set `EffectLife`'s **seconds** to how long the effect lasts. Use the same
   number in the graph's `EffectProgress`, so the mesh has finished dissolving
   when the effect is removed. Leave it at 0 for an effect that is only
   particles: it is then removed when the last particle has gone.
4. Save it as a prefab (the others are in `Assets/Prefabs/VFX`).

| `EffectLife` field | Meaning |
|---|---|
| `seconds` | how long the effect lives. 0 = until its particles have gone |
| `playParticles` | start every emitter on the effect when it appears (on by default) |
| `longestSeconds` | only when `seconds` is 0: remove it after this long anyway, so an emitter left on Loop cannot keep it forever (15 by default; 0 = no limit) |

### A slash that sweeps

A crescent that fades all at once reads as a glowing shape, not as a cut. What
reads as a cut is **movement along the arc**: a bright head that travels from
one end to the other, with the light dying away behind it.
`ShaderGraphs/SlashSweep` does that on any mesh whose `u` runs along the slash
(such as `VFX_SlashArc`):

| Parameter | Meaning |
|---|---|
| `colour` | the slash's colour |
| `seconds` | how long the head takes to cross the arc and the tail to follow it out (0.3). Give `EffectLife` the same number |
| `length` | how much of the arc is lit behind the head (0.6 = a little over half) |
| `streaks` | how strongly streaks along the cut break up the light (0 = smooth) |
| `glow` | extra brightness along the outer edge, for bloom |
| `preview` | **only for looking at it in the Editor.** Nothing ages there, so the slash has not started and is invisible: drag this to see the slash at that point of its life. Put it back to 0 for the game |

Make a material from the graph, tick **Additive (glow)**, and put it on the arc
in an `EffectLife` prefab. Spawn the prefab turned the way the weapon swings.

This is a slash drawn where you put it. A trail that follows the blade through
whatever swing the animation makes is the **Trail** component, next.

### A trail that follows the blade

Add a **Trail** component to an entity that moves with the weapon (a child of
the weapon is easiest: its own Transform can then be used to line it up). The
trail's two edges follow two points in that entity's own space, **Base** and
**Tip**: put them at the blade's base and its tip. Whenever the entity moves,
a ribbon is laid between where the blade was and where it is, and each part
fades and goes after **Lifetime** seconds. A blade that is still leaves nothing.

| Field | Meaning |
|---|---|
| Emitting | lay new ribbon. Off: what is laid finishes fading where it is |
| Base, Tip | the ribbon's two edges, as points in the entity's own space |
| Lifetime | seconds a part of the ribbon lasts (0.25): longer = a longer trail |
| Min Step | metres an edge must move before another point is laid (0.02) |
| Smoothing | extra rows between two points, on a curve through them (3): a fast swing stays an arc, not a row of corners |
| Tail Width | the ribbon's width at its oldest end, as a share of its width at the blade: 1 = the same, 0 = it closes up onto the tip's path |
| Uv Length | 0 = `u` runs from 0 at the oldest end to 1 at the blade (a pattern is stretched over the ribbon). Above 0 = one repeat every that many metres (a pattern stays where it was laid) |
| Colour | the ribbon's vertex colour |
| Material Asset | empty = a built-in glow (additive, both sides, fading with age). Or any material: `ShaderGraphs/TrailGlow` is a starting point (streaks, and a bright edge along the tip's path) |

- **It works in the Editor too.** Drag the entity in the Scene view, or preview
  its animation, and the ribbon is laid. In Pause it is held.
- **What a graph is given:** `v` is 0 on the base edge and 1 on the tip edge;
  `u` as above; `VertexColour`'s `out` is the Colour and its `alpha` is 1 at the
  blade falling to 0 at the oldest end; `EffectSeed` differs from trail to trail.
- **When the entity goes** (a projectile on impact, a weapon put away), the
  ribbon already laid finishes fading instead of being cut off.
- **Multiplayer:** nothing to do. Every machine builds its own ribbon from the
  transforms it already has.
- **For an attack only:** leave Emitting unticked in the prefab and switch it
  from the weapon's script where the swing starts and ends (see "Switching a
  trail from a script" below). Left ticked, the trail is on whenever its entity
  moves.
- A blade that stops leaves nothing once what it laid has faded, and one that
  only sways leaves no more than a hair's width.

### What a see-through material draws

A graph alone does not make a mesh see-through. The **material** does, with one
of two tick boxes, and each uses the Output's pins in its own way:

| Material | What is drawn | So |
|---|---|---|
| neither ticked | a solid, lit surface | the Output's `alpha` does nothing |
| **Additive (glow)** | `albedo` x `alpha`, plus the `emissive`, added to what is behind. Not lit, no shadow. | where `alpha` is 0 the albedo adds nothing; the emissive is added everywhere, whatever the alpha |
| **Transparent (alpha blend)** | the lit surface, laid over what is behind by its `alpha`. No shadow. | where `alpha` is 0 nothing is drawn |

Three things that catch people out on an Additive material:

- **The Output's `albedo` is light grey until you change it**, and its `alpha` is
  1 until you link it. So a graph that only links the emissive adds a solid grey
  shape on top of its glow. Link the fade into `alpha` and pick the colour in
  `albedo`; or set `albedo` to black and put everything into the emissive.
- **The emissive ignores the alpha.** Multiply the emissive by the same fade
  yourself if it should fade too.
- **To fade out, use `OneMinus`** (1 - x), not a multiply by -1: a negative
  emissive takes light away and leaves a dark shape.

The Shader Graph window's preview is a solid material on a shape with alpha 1,
so it shows neither the see-through nor a painted fade: look at the mesh in the
scene.

## For whoever spawns it

```csharp
public Prefab explosion;   // set in the Inspector

explosion.Instantiate(position, Quaternion.Identity);
// nothing else: EffectLife on the prefab plays it and removes it
```

### Switching a trail from a script

```csharp
Trail.SetEmittingAll(weapon, true);     // the swing begins
Trail.SetEmittingAll(weapon, false);    // it ends: what is laid fades out
```

`weapon` can be the weapon's top entity: the call finds every Trail on it and
under it, and returns how many it found.

| Call | Does |
|---|---|
| `Trail.SetEmittingAll(entity, on)` | switches every Trail on the entity and under it |
| `Trail.ClearAll(entity)` | forgets their ribbons at once, without fading (a teleport, a weapon put away mid-swing) |
| `Trail.Of(entity)` | the Trail on that one entity, or null |
| `trail.Emitting`, `trail.Clear()` | the same, for one trail |
| `trail.Lifetime`, `trail.TailWidth`, `trail.Color` | its numbers and colour, to change while playing |

A trail is built on each machine and nothing of it is sent, so switch it where
every machine runs the same code: a script that runs Everywhere, following the
attack's own synced state or event. Switched in code that runs on one machine
only, the trail shows on that machine only.

`Assets/Scripts/TestScripts/TrailTest.cs` flies its entity in a circle and tries
all of this from the keyboard (T, C, X).

### The one rule for multiplayer

An effect is decoration. **Spawn it on every machine, from the thing that
caused it. Never make it a network object.**

- The Host decides that something happened (a hit, an explosion) and sends an
  event with `Network.SendEvent`; a script that runs on every machine spawns the
  prefab when the event arrives.
- Or the effect follows something that is already synced (an Animator
  parameter, a network variable): each machine sees the change and spawns it.

Each machine keeps its own age and seed for its own copy. They are not sent,
so two players can see different cracks in the same dissolve. Nothing in the
game's rules may depend on what an effect looks like.

## Where the code is

| What | Where |
|---|---|
| The effect clock (Playing time) and each proxy's start and seed | `Renderer::GetEffectTime`, `SetRenderProxyEffect` (`Engine/src/Graphics/RenderSystem.h`) |
| Stamping an entity when it first appears | `RenderExtractSystem::BeginEffect` (`Engine/src/Graphics/RenderExtractSystem.cpp`) |
| What the shaders get | `InstanceData::effectAge`, `effectSeed` (`RenderTypes.h`, `Assets/Shaders/ModelVertex.slang`); `SurfaceInput` (`Surface.slang`) |
| The nodes | `Editor/src/ShaderGraph/ShaderGraphNodes.cpp` |
| Vertex colour and alpha | `Vertex::color` (`Engine/src/Graphics/Vulkan/RenderLayouts.h`); `SurfaceInput::vertexColour`, `vertexAlpha` (`Surface.slang`) |
| The script | `Assets/Scripts/VFX/EffectLife.cs` |
| Trails | the `Trail` component (`Engine/src/ECS/Components/Components.h`), `TrailSystem` and `Trails/TrailRibbon` (`Engine/src/Graphics`); tests in `Tools/TrailTests`; from C#: `ManagedScripts/Runtime/Trail.cs`, `Engine/src/Scripting/Bindings/TrailBindings.cpp` |
