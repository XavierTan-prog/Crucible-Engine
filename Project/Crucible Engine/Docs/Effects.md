# World effects that run themselves

An explosion, a slash, a shield pop: an effect in the world, which everyone
sees. It is an ordinary **prefab** of meshes, particle emitters and lights, and
nobody has to write a script for it:

- every mesh is told **how long it has been there**, so a shader graph can
  dissolve, grow or fade it over its life;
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

## For whoever spawns it

```csharp
public Prefab explosion;   // set in the Inspector

explosion.Instantiate(position, Quaternion.Identity);
// nothing else: EffectLife on the prefab plays it and removes it
```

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
| The script | `Assets/Scripts/VFX/EffectLife.cs` |
