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
- **For an attack only:** switch it from the weapon's script where the swing
  starts and ends (see "Switching a trail from a script" below). Left alone and
  ticked, the trail is on whenever its entity moves.
- **On the mech's weapons this is already done.** A ribbon under a melee weapon
  part (an entity with a Trail, anywhere under the part) is off while the game
  runs, whatever its Emitting tick says, and on only for the fast part of each
  swing (and for the whole of the Spinner's Spin). See "The mech's melee
  trails" below. The tick still decides what the Editor shows while the game is
  not running, so leave it on to see the ribbon when lining it up.
- A blade that stops leaves nothing once what it laid has faded, and one that
  only sways leaves no more than a hair's width.

### A beam between two points

Add a **Beam** component to an entity: a strip of light from the entity to a
far end - a laser, a tether, a lightning arc. It always shows its full width to
whoever is looking: the Scene view, the Game view and every player's own camera
each see it full on.

Put the entity where the beam starts (a child on the weapon's muzzle is
easiest). The far end is **End**, a point in the entity's own space, so the
beam moves and turns with the entity: by default 5 m forward. A script can put
the far end on a point of the world or on another entity instead (see
"Switching a beam from a script" below).

| Field | Meaning |
|---|---|
| On | draw it. Switching it on starts its Effect Age from 0 |
| Start, End | the two ends, as points in the entity's own space. Forward is -Z |
| Width | metres across, at the start (0.3) |
| End Width | the far end's width as a share of Width: 1 = the same, 0 = it closes to a point, above 1 = it flares |
| Segments | pieces along the beam (8). More only matter to a graph that bends the beam with the Output's vertex offset |
| Uv Length | 0 = `u` runs from 0 at the start to 1 at the end (a pattern is stretched over the beam). Above 0 = one repeat every that many metres (a pattern keeps its size as the beam gets longer) |
| Colour | the strip's vertex colour |
| Material Asset | empty = a built-in glow (additive, plain white strip tinted by Colour). Or any material: `ShaderGraphs/BeamGlow` is a starting point (a bright core, soft edges, streaks flowing along the beam, and a flash when it is switched on) |

- **It works in the Editor too:** the beam is drawn as soon as the component is
  added, and follows the entity as you drag or turn it.
- **What a graph is given:** `u` along the beam as above; `v` across it, 0 on
  one edge and 1 on the other (0.5 down the middle); `VertexColour` is the
  Colour (its `alpha` is 1); `EffectAge` is seconds since the beam was switched
  on, so a material can flash when it fires and settle; `EffectSeed` differs
  from beam to beam.
- **The flash when it fires** is the material's doing, from `EffectAge`. In
  `BeamGlow`: the beam is four times as bright the moment it is switched on and
  settles over **flash** seconds (0.25). The built-in material has no flash.
- **A beam for one shot** is easiest as a prefab: an entity with a Beam and the
  `EffectLife` script (Seconds = how long the shot shows). Its material fades
  with `EffectProgress`. Spawn it at the muzzle, give it its far end, and it
  removes itself.
- **Use an Additive or Transparent material.** A beam is a flat strip turned to
  the camera; a solid (opaque) material works but looks like a card.
- **Multiplayer:** each machine draws its own beams. Nothing of a beam is sent.

### What a see-through material draws

A graph alone does not make a mesh see-through. The **material** does, with its
tick boxes, and each uses the Output's pins in its own way:

| Material | What is drawn | So |
|---|---|---|
| neither ticked | a solid, lit surface | the Output's `alpha` does nothing |
| **Additive (glow)** | `albedo` x `alpha`, plus the `emissive`, added to what is behind. Not lit, no shadow. | where `alpha` is 0 the albedo adds nothing; the emissive is added everywhere, whatever the alpha. It can only make things brighter |
| **Transparent (alpha blend)** | the lit surface, laid over what is behind by its `alpha`. No shadow. | where `alpha` is 0 nothing is drawn. Its colour changes with the sun, the shade and the toon bands |
| **Transparent** + **Unlit** | `albedo` + `emissive`, exactly as given, laid over what is behind by its `alpha`. Not lit, no shadow. | the colour you chose is the colour you see, in sun and in shade, dark colours included |

**Which one.** Light that adds up (a glow, a beam, sparks): Additive. A thing
that should sit in the world's light (smoke, dust, glass): Transparent. A shape
in chosen colours that covers what is behind it (a dark core, a toon flame with
dark edges, a warning on the ground): Transparent with Unlit.

For a Transparent material, lit or not:

- **The object's opacity** is its `MaterialParams` Emissive Scale (0 = gone,
  1 = as the material says); it does not scale the emissive.
- **The emissive is covered by the alpha too**, unlike on an Additive material.
  A colour above 1 still blooms.
- **Fog** covers it like anything else.
- **On a closed shape (a ball, a dome) leave Double-Sided off.** One object's
  own faces are not sorted, so with both sides drawn, patches of the far side
  come out on top of the near side. (An Additive material does not care.)

### Which see-through thing is drawn over which

See-through meshes write no depth, so the one drawn later lies over the one
drawn earlier. The sequence, after everything solid and the sky:

1. by the material's **Draw Order**, lowest number first (-8 to 8; 0 unless
   you set it);
2. within one number: the Transparent ones, farthest object first; then the
   Additive ones.

With every Draw Order at 0 that is how it always was. The number is for the
pieces of **one effect**, which sit on the same spot and so cannot be sorted by
distance: give the piece that must be on top the higher number. A dark core
inside a glowing ball is Transparent + Unlit with Draw Order 1; the ball stays
at 0.

- **The number comes before the distance.** Where two effects overlap on
  screen, a far piece of order 1 is drawn over a near piece of order 0. Use it
  for the layers of an effect, not for sorting the level.
- **Materials that read the scene's depth** (Depth Fade, Scene Depth) are drawn
  in a later group than those that do not. To put a piece over one of them,
  give it a Draw Order above 0: it then joins that group, in its order. The one
  thing the number cannot do is draw a depth-reading material *before* a
  material of order 0 or below that is not one.
- **Particles** are drawn after all of this, whatever the numbers.

`Materials/ExplosionCoreMat_Dark` is an example to try: the explosion's core as
a Transparent, Unlit material of Draw Order 1 in dark colours. Put it on the
Core of `Prefabs/VFX/Explosion_VFX` in place of `ExplosionCoreMat`.

Three things that catch people out on an Additive material:

- **The Output's `albedo` is light grey until you change it**, and its `alpha` is
  1 until you link it. So a graph that only links the emissive adds a solid grey
  shape on top of its glow. Link the fade into `alpha` and pick the colour in
  `albedo`; or set `albedo` to black and put everything into the emissive.
- **The emissive ignores the alpha.** Multiply the emissive by the same fade
  yourself if it should fade too.
- **To fade out, use `OneMinus`** (1 - x), not a multiply by -1: a negative
  emissive takes light away and leaves a dark shape.

The Shader Graph window's preview starts as a solid material on a Sphere, which
shows neither the see-through nor a painted fade. Set it to the kind of material
the graph is for, and to the effect's own mesh: see "The preview: seeing a graph
as its material will draw it", next.

### The preview: seeing a graph as its material will draw it

The picture at the top right of the Shader Graph window is the real renderer
looking at one mesh wearing the open graph. Under it:

| Control | What it is for |
|---|---|
| The mesh box (left) | What the graph is shown on. Pick any built-in shape or any model of the project, or drop a model on it from the Asset Browser: a slash arc, a dome, the weapon the material is for. A model of several parts shows its first. Starts as the Sphere |
| **Preview setup** (click to open) | The four settings below |
| Blend | The kind of material the preview wears. **Solid** (how it starts): lit, and the Output's `alpha` is not used. **Additive**: `albedo x alpha + emissive` is added to what is behind. **Transparent**: lit, laid over what is behind by the alpha. **Transparent, Unlit**: the graph's colours as they are, laid over by the alpha. Set it to what the graph's material will tick |
| Double sided | Draws the back faces too, as a material with Double Sided ticked does. Wanted for a flat mesh seen from both sides |
| Backdrop | What stands behind the mesh: the scene's **Sky**, or a sheet of one grey (**Dark**, **Grey**, **Light**). Dark shows a glow as it looks over a dark scene; Light shows what a see-through material covers and how dark colours read |
| One row for each texture parameter | The texture the preview gives that parameter: pick one or drop one from the Asset Browser. `(default)` = what the parameter's "When empty" says |

Things to know:

- **Only the preview changes.** None of this is saved in the graph or in any
  material: a material's own tick boxes and textures are in its Inspector.
- **It is remembered for each graph while the Editor is open**, and starts over
  (Sphere, Solid, Sky, default textures) when the Editor is started again.
- **A texture parameter's row appears once the graph has compiled** with that
  parameter in it (a moment after it is added).
- **Depth Fade, Scene Depth, Scene Colour and Projection** have only the
  backdrop behind them here. Judge those in a scene, or in View > Effect
  Preview.
- Drag the picture to turn the mesh; the wheel zooms. Effect Age runs from 0 to
  5 seconds, again and again.

### Seeing what one node gives ("Show selected node")

When a graph does not look right, the question is which node it goes wrong at.
Under the preview, tick **Show selected node** and click a node: the preview
shows what THAT node gives, as plain colour with no lighting, in place of the
whole graph. Click the next node along to see what it does with it.

| Control | What it is for |
|---|---|
| Show selected node | Ticked: the preview follows the selected node. Unticked (how it starts): the whole graph |
| Hold | Keeps the preview on the node it shows while you select other nodes: to watch one node while you change the ones before it |
| Pin | For a node with several outputs: which one is shown |

How to read it:

- **A single number** is shown as grey: 0 black, 1 white. Above 1 it glows
  (bloom); below 0 it is black, like 0.
- **Two numbers** (a UV) are red and green. **Three** are the colour. **Four**:
  the first three.
- **It is shown on the preview's mesh, with Preview setup's Blend and
  textures**, and a graph that moves its vertices still moves them. Set Blend to
  Solid for the plainest reading: black where the value is 0.
- **Constants still follow at once.** Drag a number on the shown node, or on
  one before it, and the preview changes with no wait. Clicking another node
  takes the usual moment (the shader is compiled again).
- **A problem elsewhere in the graph does not matter.** The node can be shown
  as long as everything on the way INTO it is fine, even while the graph as a
  whole cannot be made into a shader. The line under the tick says what is
  being shown, and why not when a node cannot be (the Output, a node with a
  problem, a texture).
- **Only the preview changes.** The scene's materials keep showing the whole
  graph, and nothing is saved. Opening another graph unticks it.

### Where an effect meets the scene

A glow, a puff of smoke or a shield that cuts into the ground ends there in a
hard line. Three nodes let a see-through material ask what is behind it:

| Node | Gives |
|---|---|
| **Depth Fade** | 0 where the surface meets the solid scene behind it, rising to 1 once it is **Distance** metres in front of it (0.5) |
| **Scene Depth** | how far in front of the camera the solid scene behind the pixel is, in metres (very far where there is only sky) |
| **View Depth** | how far in front of the camera the pixel itself is, by the same measure |

- **A soft edge:** multiply what goes into the Output's `alpha` by Depth Fade.
  The effect now fades out over Distance metres as it nears whatever is behind
  it, instead of being cut by it.
- **A line of light where it touches** (a shield, a force field): One Minus of
  Depth Fade is 1 along the line where the surface meets the world and falls to
  0 away from it. `ShaderGraphs/ShieldGlow` is a starting point: that contact
  line, a glowing rim, and a faint body (`contact` = how wide the line is).
- **Only for Additive and Transparent materials.** They are drawn after the
  solid scene, so there is something behind them to ask about. On a solid
  material Depth Fade is always 1 and Scene Depth always far. The Shader Graph
  window's preview starts solid, and set to a see-through Blend it has only its
  backdrop behind the mesh: judge these in a scene.
- **What it sees** is the solid scene: not other see-through things, not
  particles, not the water's surface.
- **What it costs:** while such a material is on screen, the view keeps a copy
  of its depth (one copy a frame), and that material is drawn a little later
  than other see-through ones: after the water, just before the particles.
- In a vertex offset there is nothing to read: Depth Fade is 1 there.

### Drawn on whatever is there: projected materials

A flat mesh laid on uneven ground goes into the slopes and floats over the
dips. A **Projected** material is drawn on the ground itself instead: its mesh
is a **volume**, and what the material colours is the solid scene inside that
volume, wherever it is.

To make one:

1. A **Cube** (the built-in one) is the volume. Its scale is the volume's size.
2. Its material: **Transparent** or **Additive**, and **Projected** ticked (the
   Inspector, under Draw Order).
3. Its shader graph finds the scene with the **Projection** node:

| Projection pin | Gives |
|---|---|
| **Position** | where the scene is inside the cube: metres from the cube's middle along its own X, Y and Z |
| **UV** | the same across the cube's floor, 0 to 1: use it where a flat mesh's graph uses UV |
| **Height** | -0.5 at the cube's bottom, 0 at its middle, 0.5 at its top |
| **Inside** | 1 inside the cube, 0 outside it, fading out over **Fade** metres below its top and above its bottom |
| **Facing Up** | 1 on level ground, about 0.7 on a 45 degree slope, 0 on a wall |

Multiply the Output's `alpha` by **Inside**, or the picture is drawn on
everything in line with the cube. Multiply it by **Facing Up** as well
(through a Smoothstep, to choose how steep still counts) and only ground is
coloured: not walls, not the sides of what stands in the cube.

- **The same graph works on a flat mesh.** On a material that is not Projected
  the node gives the mesh's own UV, Height 0, Inside 1 and Facing Up 1. That
  is also what the Shader Graph window's preview shows.
- **Not lit.** There is no surface of its own to light: a Projected
  Transparent material is drawn as an Unlit one is.
- **To see it, put the cube over something solid.** With nothing inside it,
  nothing is drawn: in a material's own preview, for one.
- **It colours what is in the cube, not only the ground.** Facing Up leaves
  out walls and sides, but the flat top of a crate or of a mech that reaches
  into the cube is ground as far as the picture can tell. Keep the cube thin
  round the ground it is for.
- **What it sees** is the solid scene, as Depth Fade does: under water it is
  drawn on the bottom, and it shows through the water's surface.
- **Where it is drawn among the others** is its Draw Order, as for any
  see-through material. It reads the scene's depth, so it is in the later
  group (above).
- In the Scene view a click inside the cube picks the cube, though nothing of
  it is drawn there.

**Scene Position** (an Input node) is the scene's place behind the pixel in the
world, for a graph that wants to do its own sums.

### Soft particles

A particle is a flat square that faces the camera, so smoke, dust or a glow
near a wall or the ground is cut by it in a straight line. **Soft Distance** on
the Particle Emitter takes that line away: each particle fades out over that
many metres as it nears the solid scene behind it.

- **0 is off** (the default; every emitter made before has 0). Around 0.3 to
  1 suits smoke, dust and ground glows; about half the particle's size is a
  good first try. Too large and particles near the ground look thin all over.
- It works for both blends, with or without a texture, and for stretched
  particles.
- Sparks and other small, fast particles do not need it: leave them at 0.
- **What it sees** is the solid scene, as Depth Fade does: not see-through
  meshes, not other particles, not the water's surface (a splash is still cut
  by the water).
- **What it costs:** while an emitter with a Soft Distance is in view, the view
  copies its depth once a frame (the same copy the Depth Fade node uses, so
  having both costs no more than having one).
- Very far from the camera (hundreds of metres) the depth is too coarse for a
  short distance to be exact; at the ranges effects are looked at, it is.

### A particle's colour, opacity and size over its life

A Particle Emitter has a start and an end for each of these (`colourStart` and
`colourEnd`, `alphaStart` and `alphaEnd`, `endSizeScale`): one straight change
from birth to death. Three fields beside them give the whole shape instead:

| Field | Drawn as | Used instead of |
|---|---|---|
| `colourOverLife` | a colour bar with keys under it | `colourStart`, `colourEnd` |
| `alphaOverLife` | a curve, 0 to 1 | `alphaStart`, `alphaEnd` |
| `sizeOverLife` | a curve, 0 to 2: times the size the particle was born with | `endSizeScale` |

Left is the moment a particle is born, right the moment it dies. Each field
says "off" until it has keys; while it is off the start and end values apply,
so nothing made before changes.

| To | Do |
|---|---|
| switch a field on | double-click it (it starts as what the emitter drew before: a straight line, or one colour) |
| add a key | double-click empty space (8 at most) |
| select a key | click it: its colour or value, and its time, can then be typed underneath |
| move a key | drag it |
| remove a key | right-click it, or **Remove key** |
| switch it off again | **Remove all (off)**, or remove every key |

Shapes that two values could never make:

- **Smoke:** opacity 0 at birth, up to 1 a tenth of the way in, held, then down
  to 0 at death; size rising all the way.
- **A flash:** opacity 1 until a tenth of the way in, then straight down; size
  large at birth.
- **Fire:** colour white, then yellow, orange, dark red; opacity falling in the
  last third.
- **A pop:** size small at birth, over its size a little later, then settling.

Worth knowing:

- Between keys the value moves in a straight line; two keys at the same time
  make a jump.
- Colours are blended the way the emitter always blended its two (in linear
  light), and `brightness` still multiplies them.
- For Additive particles opacity is how much light they add, so the opacity
  curve is their brightness over life.
- The size curve multiplies the size a particle was born with (`sizeMin` to
  `sizeMax`). To grow more than twice, make those larger and start the curve
  lower.
- Scripts cannot set these yet; they are set on the emitter in the Editor.

### Particles that wander, and particles thrown along

Four more fields on the Particle Emitter, after `stretch`:

| Field | What it does |
|---|---|
| `turbulence` | a swirling wind that carries the particles about, in metres a second (its usual speed). 0 = none |
| `turbulenceScale` | how large the wind's swirls are, in metres (1.5) |
| `turbulenceSpeed` | how fast the pattern of swirls itself changes, in swirl sizes a second (0.4). 0 = it stands still |
| `inheritVelocity` | 0 to 1: the share of the emitter's own movement a new particle is given |

**Turbulence** is what makes smoke billow and embers flutter instead of every
particle flying dead straight.

- Start low: 0.3 to 0.8 for smoke and steam, 1 to 3 for fire, sparks and
  magic. It is a speed, so compare it with the particles' own (`speedMin` to
  `speedMax`): above that, the wind decides where they go.
- `turbulenceScale` well above the particles' size gives wide, lazy bends;
  near their size gives a nervous flutter.
- With `turbulenceSpeed` at 0 every particle born at one spot takes the same
  path (a frozen river). Leave it above 0 unless that is the look wanted.
- The wind carries a particle without changing its own velocity, so `drag`
  does not wear it down, and a stretched particle (`stretch`) still points
  along its own velocity, not along the wind.
- It has no favourite direction: it spreads an effect out, it does not blow it
  away. And it swirls without gathering anywhere, so particles do not bunch up.
- Emitters near each other are in the same wind, as real smoke would be.
- It costs a little for every particle of the emitter every frame. Leave it at
  0 on effects that do not need it.

**Inherit Velocity** is for an emitter that is itself moving: a thruster, a
projectile, a weapon in a swing. At 0 each particle is left standing where it
was born, which draws a long tail behind the emitter. At 1 it is thrown along
with the emitter's full speed, as a spark off a moving blade would be. It works
for World Space emitters (with World Space unticked the particles move with
the emitter already), and a teleport does not count as movement.

**Even trails and streams, at any frame rate.** Nothing to set: the particles
an emitter's `rate` owes for a frame are born spread over that frame, each
where the emitter was at its own moment and already moved on for the time
since. So a fast projectile leaves an even trail instead of one bead a frame,
and a fast stream comes out smooth instead of in bands. A `burstCount` burst
and particles a script asks for with `Emit` are still born together.

**Pause** does not stop particles: they keep running while the game is Paused,
as they always have (trails, beams and Effect Age do hold still).

### Particles that point the way they travel

Tick **`alignToVelocity`** on a Particle Emitter (it is just under `spinDeg`)
and each particle is turned so that the **top of its texture** points the way
the particle is moving. It is still a square that faces the camera, at its full
size: only its turn changes, and it goes on changing as the particle's path
bends. It is for textures that have a front: an arrow, a shard, a leaf, a comet
with its tail, a spark drawn as a streak.

- **Draw the texture with its front at the top.** One drawn pointing to the
  right has to be turned a quarter turn in the image file. In a flipbook, each
  frame's front is at the top of its own cell.
- The way a particle moves is its own velocity (its speed, gravity, drag and
  any inherited velocity) **plus what `turbulence` adds**, so a leaf carried
  by the wind points along the path it really takes.
- It is worked out for each camera. The Scene view, the Game view and every
  player's own screen each see the texture point along the path as it looks
  from there. A particle coming straight at the camera, or going straight
  away, moves nowhere across the screen and is drawn upright.
- `spinDeg` is not used while this is ticked: the path decides the turn. A
  particle that is not moving at all has no direction and is drawn as if the
  box were unticked.
- With World Space unticked, the direction is the particle's movement within
  the emitter (turned with the emitter); the emitter's own movement does not
  count.
- **`stretch` or this?** `stretch` has always pointed a particle's long side
  along its motion, and draws it longer the faster it goes: right for sparks
  and rain. A stretched particle flying towards the camera is seen end on, so
  it thins to nothing. `alignToVelocity` keeps the texture's own shape and
  size whichever way it flies. With `stretch` above 0 the stretch decides how
  the particle is drawn, and this tick adds nothing to it.
- The soft round dot drawn when there is no texture looks the same whichever
  way it is turned.
- It costs nothing to speak of, except on an emitter that also has
  `turbulence`: there the wind is looked up a second time for each particle.
- Scripts cannot set it yet; it is ticked on the emitter in the Editor.

### Sub-emitters: particles that leave a trail, particles that pop

A **sub-emitter** is a Particle Emitter that is fed by another emitter's
particles instead of by its own place. Each spark can leave smoke behind it;
each firework star can go off with a pop where it dies. It is an ordinary
emitter on a **child entity** of the emitter that feeds it, with one setting
changed: **`subEmitter`** (under `maxParticles`).

| `subEmitter` | What the emitter does |
|---|---|
| `Off` | An ordinary emitter (the default). |
| `Trail` | Every particle of the **parent entity's** emitter gives off this emitter's `rate` particles a second, where it is, for as long as it lives. |
| `Death` | This emitter's `burstCount` particles appear where each particle of the parent's emitter dies. |

To put smoke behind sparks:

1. Make the sparks: an entity with a Particle Emitter.
2. Add a **child** entity under it and give it a Particle Emitter of its own:
   the smoke (its texture, colours, lifetime, size).
3. On the child, set `subEmitter` to `Trail`.
4. Set the child's `rate`. It now counts **for each spark**: 30 means every
   spark gives off 30 puffs a second.
5. Raise the child's `maxParticles`. It needs about sparks alive x `rate` x
   the puffs' lifetime: 40 sparks x 30 a second x 1 second = 1200.

For a pop instead, set `subEmitter` to `Death` and `burstCount` to how many
particles each pop has. One parent can have several sub-emitters (a trail and
a pop are two child entities).

What is the sub-emitter's own, and what comes from the parent's particle:

- Everything about the look and the motion is the sub-emitter's own: texture,
  colours, sizes, lifetime, speed, gravity, drag, turbulence, the curves.
- Its `shape` is placed **around the parent's particle**. Of the child
  entity's own transform only the rotation and scale count (which way its
  particles are thrown, how large its shape is): where the child entity
  itself is makes no difference.
- `inheritVelocity` is the share of the **parent particle's** velocity the new
  particles start with: 0 = left behind where they were born (smoke), 1 =
  carried on with the spark (a pop that keeps travelling).
- `worldSpace` is normally left ticked. Unticked, the new particles belong to
  the child entity's space and move with it.
- **Not used** on a sub-emitter: `loop` and `duration` (see below);
  `burstCount` on a `Trail`; `rate` on a `Death`.

It runs with its parent:

- `playing` has to be ticked, as on any emitter. `EffectLife` starts every
  emitter of an effect, sub-emitters too.
- It has no run of its own. It goes on for as long as the parent can feed it.
  When the parent has finished **and** its last particle has gone, the
  sub-emitter is switched off (`playing` unticks, as for a finished run), so
  `IsAlive` turns false once its own last particles fade and `EffectLife`
  removes the effect. When the parent plays again, it is switched back on.
  One you stopped yourself stays stopped.
- That switching happens in Play only. In the Editor's preview nothing is
  ever switched, as with a finished run.

More:

- **Even at any frame rate.** A trail's particles are born along the path the
  parent's particle took during the frame, each at its own moment, and a pop
  is born where and when its particle died: a fast spark leaves an even line,
  not a clump a frame, and each particle gives off the same number however
  the game is running (its lifetime x `rate`, rounded down).
- **A sub-emitter can have sub-emitters** of its own: a rocket's smoke whose
  puffs pop. Up to 8 deep.
- **Numbers multiply.** Every sub-particle is an ordinary particle.
  `maxParticles` is still the most a sub-emitter can have alive; when it is
  full, new ones are simply not born.
- Only the **direct parent** feeds it. A sub-emitter under an entity with no
  Particle Emitter does nothing (and is switched off in Play).
- New particles take nothing else from the parent's particle: not its colour,
  size or age.
- A script's `Emit()` on a sub-emitter still comes from the emitter's own
  place. Scripts cannot set `subEmitter` yet; it is set in the Editor.
- The shape outline drawn in the Scene view is at the child entity, not at
  the particles it is fed by.

### A particle drawn by a shader graph

A Particle Emitter has a **Material** slot, under its Texture. Give it a material made from a
shader graph and every particle is drawn with that material's surface instead of a texture: the
graph is asked what the particle's square looks like at each pixel, exactly as it is asked for a
mesh. A spark with a hot middle that flickers and is eaten away as it dies needs no drawn picture
(`ShaderGraphs/ParticleSpark.shadergraph`, `Materials/VFX/ParticleSparkMat.mat`, and
`Prefabs/VFX/ParticleGraph_Demo.cprefab`, a fountain of them to drag into a scene).

What the graph gives, and what stays the emitter's:

| | |
|---|---|
| The graph's **albedo, emissive and alpha** | stand in for the texture. Blend Additive: `albedo x alpha + emissive` is added, as an Additive material on a mesh. Blend Alpha: `albedo + emissive` covers by `alpha`, as a Transparent Unlit one. |
| The emitter's **Colour and Alpha Over Life, Brightness** | still tint and fade every particle, whatever the graph does. |
| The emitter's **Soft Distance** and **Blend** | still apply. (The graph's own Depth Fade works too.) |
| The emitter's **Texture and flipbook** | are not used while there is a material. |
| The graph's normal, metallic, roughness, occlusion, vertex offset; the material's Additive / Transparent / Double Sided ticks | are not used: particles are not lit, and the emitter decides the blend. |

There is no second kind of graph: it is an ordinary shader graph, and the same graph still works
on a mesh. What it can ask about the particle is in the **Particle** menu of the node list:

| Node | On a particle | On a mesh (and in the graph window's preview) |
|---|---|---|
| Particle Life | 0 as it is born, 1 as it dies | runs 0 to 1 once a second |
| Particle Colour | its colour and opacity (the emitter's, over its life) | the mesh's vertex colour and alpha |
| Particle Random | a number of its own, 0..1, the same for its whole life | the object's Effect Seed |
| Particle Velocity | the way it is going (world, m/s), and its Speed | zero |
| Effect Age, Effect Progress, Effect Seed | count for each particle by itself | the object's |
| UV | (0, 0) the square's top left, (1, 1) its bottom right | the mesh's |

So the usual way to make one: build the graph looking at the preview's Plane (which is what a
particle's square is), with Particle Life driving whatever should happen over its life; make a
material from it; put the material on the emitter.

Things to know:

- Only a **shader graph's** material can do this (the Editor compiles every graph with the two
  extra entry points; the first start after this was added compiles them all once more, in the
  background). A material of a hand-written shader, or the default material, is ignored: the
  particles are drawn as before.
- For the first moment after a graph is changed, and until its pipelines are built, the particles
  are the ordinary ones (the soft dot or the texture). Nothing waits.
- A stretched particle (Stretch above 0) or one turned the way it travels (Align To Velocity) is
  still a square to the graph: UV runs across it the same way, so the pattern stretches with it.
- Each emitter with a material is its own draw call, as each emitter is anyway. A view with such
  an emitter in it copies its depth once (as for a Soft Distance).
- A graph's textures are the material's own (texture parameters), sampled with the UV node.

### Particles that are meshes

A Particle Emitter has a **Mesh** slot, under its Material. Give it a mesh and every particle is
drawn as that mesh instead of a square: rubble thrown up by a blow, shards flying out of a hit.
Everything about how the particles are born and move is unchanged; only what is drawn changes.
`Prefabs/VFX/MeshParticles_Demo.cprefab` has both kinds to drag into a scene: **Rubble** (Cubes,
Blend Alpha: solid tumbling blocks) and **Shards** (Pyramids, Blend Additive: glowing spikes that
fly point first and cool from white to red).

They are still particles: the particle pass draws the mesh once for each particle in a single
draw for the whole emitter. So they are **cheap, not lit and cast no shadow**, and thousands are
fine. A piece shows the particle's colour (times any colour painted on the mesh), a little darker
on the faces turned away from a fixed light above, so that a block reads as a block.

| | |
|---|---|
| **Size** (Size Min / Max, Size Over Life) | the mesh's size: the built-in meshes are one metre across, so Size 0.5 is a half-metre cube. |
| **Mesh Scale** | stretches the mesh along its own x, y and z first: (0.2, 1, 0.2) makes a Cube a splinter, (1, 0.3, 1) a slab. |
| **Colour, Colour Over Life, Brightness** | the piece's colour. Above 1 it glows through bloom. |
| **Blend** | **Alpha**: solid pieces that hide each other correctly; the opacity fades them. **Additive**: glowing pieces whose light adds up. |
| **Spin Deg** | tumbling. Each particle starts turned any way at all, and turns about an axis of its own by up to this many degrees a second. 0 = each keeps the turn it was born with. |
| **Align To Velocity** | the mesh's own **+Y** leads the way the particle travels (the built-in Pyramid's and Cone's point), and Spin Deg rolls it about that line. A particle that is not moving tumbles instead. |
| **Emit Light**, sub-emitters, turbulence, everything about birth and motion | as for squares. A Trail sub-emitter under a mesh emitter is the dust behind each piece of rubble. |
| Texture and flipbook, **Material**, Soft Distance, Stretch | not used with a mesh. |

Things to know:

- **No material.** A mesh particle is the particle's colour only; a shader graph's material on the
  emitter is ignored while there is a mesh. (For a lit, shadow-casting piece use a real entity with
  a Mesh Renderer.)
- **They do not collide**: rubble that falls back passes through the ground. Let it shrink away
  (Size Over Life) or die before it lands.
- The slot takes a Mesh, as a Mesh Renderer's Mesh field does (the built-in shapes or an imported
  one), not a Model with several parts.
- In a network game they are as every particle: each machine has its own.

### Playing an effect, and reusing it: `Effect.Play`

```csharp
Effect.Play(prefab, position);
Effect.Play(prefab, position, rotation, size);    // size 2 = twice as big as it was made
```

This is the way to play an effect prefab that is played often. The first plays spawn copies. When
a copy's `EffectLife` ends it, the copy is **switched off and kept** instead of destroyed, and the
next play of the same prefab switches it on again in its new place and starts it afresh: particles
started again, trails forgotten, and every mesh's Effect Age back at 0 with a new Effect Seed (the
renderer does that for anything switched off and on). In a long fight the cannon's explosion or
the mace's burst is then a handful of copies used over and over, not hundreds spawned and
destroyed.

| | |
|---|---|
| What the prefab needs | `EffectLife` on its top entity, Play Particles on (the default). It is what ends a copy and what starts its particles. |
| How many are kept | `Effect.MostKept` (24) switched-off copies for each prefab; a copy that ends beyond that is destroyed. 0 = no reuse. |
| Ending one early | `Effect.Stop(entity)` with the entity Play returned. |
| What you may do with the returned entity | Place or scale it further, straight away. Do not keep it: once the effect is over the same entity may be playing somewhere else. |
| A prefab without `EffectLife` | plays, but nothing gives its copies back: end each with `Effect.Stop`. |
| Spawning the old way (`prefab.Instantiate`) | still works and is still removed by `EffectLife`; it is simply never kept. |

Things to know:

- Two Prefab fields that name the same asset share one pool (`Prefab.Id`).
- A copy that was switched off this very frame is not played again until the next: the renderer
  has to miss it for a frame to start its meshes' age over. Another copy is used, or spawned.
- A scene change destroys the copies; the pools notice and start again.
- A script of your own on the effect only gets `OnCreate` the first time. To start over at each
  play, do it from `EffectLife`'s side: put what must restart in particles, trails or the meshes'
  Effect Age, which all restart by themselves.
- Used today by the cannon's explosion (`MechProjectile.SpawnExplosion`) and the mace's burst
  (`GroundImpact.Play`). The muzzle flashes and the shield's ripple are still spawned and removed
  each time.

### An effect's timeline: `EffectLayer`

By default everything in an effect prefab plays from the effect's start. To give a child its own
start and length, add the script **Effect Layer** to that child:

| Field | |
|---|---|
| **Start Delay** | seconds after the effect starts that this layer starts. |
| **Length** | seconds it then lasts. 0 = until the effect ends. |
| **Sound**, Sound Volume | a clip played at the layer's place as it starts. |
| **Shake**, Shake Seconds, Shake Within | the player's camera shakes as the layer starts (a weapon's firing shake is about 0.1 to 0.3), if the camera is within that many metres (0 = wherever it is). |
| **Flash**, Flash Colour, Flash Seconds, Flash Within | that much of the colour washed over the player's screen for a moment (`ScreenEffects.Flash`), if the camera is near enough. |

What "starts" means for what is on the layer's entity, and on entities under it that have no layer
of their own:

- **a mesh** is shown, and its Effect Age counts from that moment: a graph that grows or dissolves
  by Effect Progress plays from the layer's start, not from the effect's;
- **particles** are started (and stopped at the layer's end; those alive finish);
- **a light**, **a trail**, **a beam** are switched on.

Until then, and after its length, they are off. A layer with nothing on its entity is just its
sound, shake or flash at that moment.

`Prefabs/VFX/EffectTimeline_Demo.cprefab` is one to look at: a ring at the start; a dome 0.4 s in
that lasts 1.2 s, with a shake and a flash as it appears; sparks 0.8 s in. Drag it into a scene and
press Play (it plays once), or spawn it with `Effect.Play`.

Things to know:

- `EffectLife` on the effect's top entity starts the layers at every play, reused copies
  included, and an effect with Seconds 0 waits for its layers: it ends when every layer has
  started, every layer with a Length has run it, and no particle is left.
- With Seconds above 0 the effect ends then, whatever its layers are doing: make it at least as
  long as the last layer.
- The shake and the flash are this machine's player's only, like every screen effect.
- A delay shorter than a frame cannot restart a mesh's Effect Age (the renderer has to miss the
  mesh for a frame): use 0, or at least 0.05.
- A layer on the top entity itself is ignored by `EffectLife`: layers go on children.

### Watching an effect outside Play: the Effect Preview window

**View > Effect Preview** opens a small window that plays the selected effect in the Scene view
without pressing Play. Select an effect in the scene (an entity with `EffectLife`, or anything
under one), then:

| | |
|---|---|
| **Play** | plays the effect from its start: meshes at their Effect Age, particles started, each `EffectLayer` child at its Start Delay and for its Length. |
| **Restart** | back to the start. If the preview is paused it stays paused, waiting on the first moment. |
| **Pause / Resume** | holds everything still on the current moment, particles included. |
| **Stop** | ends the preview: meshes back as they were (age 0), particles gone. |
| **Loop** | starts over at the end; unticked, it holds on the last moment. |
| The time bar | shows where the effect is, and can be dragged to **any moment, back as well as forward**. To step through an effect by hand: Pause (or just drag the bar while nothing is playing) and drag. |

Things to know:

- Particles are simulated, not recorded: dragging **back** starts the effect over and runs it on
  to that moment, every frame of the drag. On an effect with very many particles that can stutter;
  particles of a layer that had already ended by that moment are not shown; and a backward drag
  gives a fresh roll of the particles' random numbers.
- It works on an effect that is **in the scene**: drag the prefab in first. Nothing in the scene
  is changed and nothing is saved by previewing.
- The length shown is `EffectLife`'s Seconds, or with Seconds 0 an estimate from the layers and
  the particles' lifetimes.
- A layer's **sound, shake and flash are not previewed**: they need the game running.
- A delay or length changed in the Inspector is taken up by the next Play / Restart.
- A mesh that is a Model with several parts is not hidden before its layer starts in the preview
  (it is in the game); its age is right.
- Outside Play only. In Play, the effect's own scripts run it.

### Bending what is behind: distortion (the Scene Colour node)

A see-through material can read the picture **behind** it and draw it back a little out of place:
hot air over a muzzle or a fire, a shock wave that warps the scene as it passes, the wake of a
bullet. The graph node is **Scene Colour** (Input): the scene's colour at this pixel's place on
the screen plus an **Offset** (a share of the screen: 0.02 is a fiftieth of its width).

The recipe: Scene Colour into the Output's `albedo`, `alpha` 1 where the surface should bend and 0
where it should not (fade it out towards the edges, or the edge shows), on a material that is
**Transparent and Unlit**. An offset that differs from place to place is what bends the picture;
with no offset the surface is invisible.

Two graphs to start from, and a prefab to look at them (select it and use View > Effect Preview,
or press Play):

| | |
|---|---|
| `ShaderGraphs/HeatHaze` (`Materials/VFX/HeatHazeMat`) | a shimmer that drifts upward, on any mesh, dying away towards the mesh's outline. `strength` (0.012), `scale`, `speed`, `tint`. A Sphere round a muzzle or a fire; a small stretched Sphere as a child of a projectile for a wake as it passes the camera. |
| `ShaderGraphs/ShockDistortion` (`Materials/VFX/ShockDistortionMat`) | a ring of bent air that runs outward over `seconds` (Effect Progress), on a flat Plane. `strength`, `width`, `reach`. Add it as a child of an explosion or the ground impact. |
| `Prefabs/VFX/Distortion_Demo` | both, over two seconds. |

Things to know:

- **What it sees** is what was drawn before it: the solid scene and ordinary see-through meshes.
  Not the water, not particles, not other materials that read the scene (Depth Fade, projected
  ones, another distortion). So a distortion in front of sparks hides the sparks behind it: keep
  distorting meshes small, or give them a lower **Draw Order** than what should stay visible.
- **Cost:** while a distorting material is on screen the renderer copies the scene's picture once
  that frame (as it does for water). One copy however many distortions there are.
- Keep `strength` small (0.005 to 0.03). Larger reads as a lens, not as air.
- On a solid material the node gives black, so in the Shader Graph window's preview a
  distortion graph looks black until Preview setup's Blend is Transparent, Unlit. Even then
  it has only the preview's backdrop to bend: look at it in a scene.
- It works on particles drawn by a graph material too (a Particle Emitter's Material).

### A heavy blow on the ground

When the mace lands, the ground answers: a **burst** (a shock ring running out along the ground,
a ring of dust, rubble thrown up, a few rocks that jump up and sink back; gone in about a second)
and under it a **mark** of cracks and scorch that stays a few seconds, its cracks glowing for a
moment after each blow.

Hitting the same place again does **not** pile marks up. A blow near a mark that is already there
makes that mark fresh again (full strength, hot cracks, and no smaller than the new blow); only a
blow somewhere else leaves a new one. There are never more than twelve marks: the oldest goes.
There is no crater mesh: the mark is drawn on the ground as it is (a Projected material), so it
fits slopes and bumps and two of them can overlap without flickering.

| Piece | File | To change |
|---|---|---|
| The burst | `Prefabs/VFX/GroundImpact_Burst` (Shock Ring, Dust, Rubble, Rocks) | each child's emitter; the ring's colour in `Materials/VFX/ImpactRingMat`. Made for a blow 3 m in radius and scaled to the blow (particles keep their own sizes). |
| The mark | `Prefabs/VFX/GroundImpact_Mark` (a Cube as a volume, `Materials/VFX/ImpactCracksMat`, the `GroundMark` script) | on the script: Hold Seconds 4, Fade Seconds 2.5, Heat Seconds 0.6, Opacity. On the material: `colour`, `hotColour`, `glow`, `cracks` (how many a metre), `crackWidth`, `reach`, `scorch`. The prefab's Y scale (2.5) is how far above and below the blow ground still takes the mark. |
| The graph | `ShaderGraphs/ImpactCracks` | Voronoi edges as cracks, thinning towards a ragged rim; Object Custom x = the heat. |
| Which weapon | `Prefabs/Parts/Part Mace`: **Impact Vfx** and **Impact Mark** on its Mech Part script | Any melee weapon part with these two set breaks the ground; empty = nothing. |
| How big | Mech Player: **Ground Impact Size** (1 = as wide as the hit's box; 0 = off) | |

From a script, for anything else that should break the ground:

```csharp
GroundImpact.Play(burstPrefab, markPrefab, point, radius);   // false when there is no ground within 3 m under the point
GroundMark.Place(markPrefab, pointOnTheGround, radius);       // the mark alone
```

Things to know:

- Played where the blow's box is: its middle ahead of the mech, on the ground under it. A blow
  with no ground under it (off a ledge) breaks nothing.
- The burst plays on every blow; only the mark is shared.
- The mark colours whatever faces up inside its volume, as every projected material does.
- Decoration, and local: each machine plays its own. `NetMechPlayer` has its own melee code and
  does not call it.
- `GroundMark.Most` (12) and `GroundMark.SamePlace` (0.6 of the radius) are statics, for tuning.

### The explosion: an effect made of meshes and shaders

`Prefabs/VFX/Explosion_VFX` is how effects are made from here on: the body of the
effect is **meshes with shader-graph materials**, and nothing in it is a drawn
texture. Particles are only the small bright things. Spawn it and it plays
and removes itself:

    Entity blast = explosionPrefab.Instantiate(position, Quaternion.Identity);

It is decoration: spawn it on each machine from the event that caused it.

| Part | What it is | Where its look is set |
|---|---|---|
| Fire | the built-in Sphere: a dome of swirling bands that grows and is eaten away | material `ExplosionFireMat` (graph `ExplosionFire`) |
| Core | a smaller Sphere inside it: quicker, hotter, turning the other way | material `ExplosionCoreMat` (the same graph) |
| Shock Ring | the built-in Plane, lying just above the ground: a ring that runs out and breaks into arcs | material `ExplosionRingMat` (graph `ExplosionRing`) |
| Flash | one soft dot for an eighth of a second, with a light | its Particle Emitter |
| Sparks, Spark Trail | streaks thrown out; each leaves a line of embers (a `Trail` sub-emitter) | their Particle Emitters |
| Embers, Ember Pop | slower pieces; each goes off where it dies (a `Death` sub-emitter) | their Particle Emitters |

How the `ExplosionFire` graph makes the dome (open it in the graph editor):

1. **Where on the ball**: World Position minus Object Position, normalised:
   a direction from the centre. No UVs are used, so it works on any mesh.
2. **The swirl**: that direction is turned round the upright axis (Rotate UV
   on its x and z) by Time x `spin`, plus its height x `twist`, plus Effect
   Seed (so no two explosions match).
3. **The bands**: its height is multiplied by `stretch` and slid by Effect Age
   x `rise`, and the three numbers go into Noise 3D (`bands` = how many).
4. **The hard edge, eaten away**: Erode cuts the noise at a level that climbs
   from `eaten` to everything as Effect Progress (`seconds`) runs from 0 to 1.
   Its Edge output is the bright rim along the cut.
5. **The colours**: `colourHot` well inside a band, `colourMid` near its edge,
   both fading to `colourCool` as the life runs out; all times `glow`.
6. **Soft where it should be**: the alpha is multiplied by One Minus Fresnel
   (hides the ball's outline) and by Depth Fade (no hard line at the ground).
7. **Growing**: the Output's `vertexOffset` is (World Position minus Object
   Position) x (size - 1), with size easing from `startSize` to 1.

To change it:

- **Colour, speed, shape of the bands**: the parameters on the materials. A
  blue energy burst is the same materials with other colours; copy them.
- **Size**: scale the Fire, Core and Shock Ring entities (the Shock Ring's x
  and z). The particles are sized by their own fields.
- **How long**: `seconds` on each material; the particles' lifetimes.
- All three materials are **Additive**: they glow and never darken. The fire
  reads the scene's depth (Depth Fade), which costs what the shield glow costs.

**Placed in a scene, outside Play, these materials draw a mesh small.** A mesh
that is not spawned has Effect Age 0 until Play, and at age 0 the graph draws
it at its `startSize`: the Fire at about a quarter of its size, the Core at
15%. The Scene view still **clicks it at its full size**: a click is a ray
against the mesh as it was modelled, and it does not know what a graph's
vertex offset does to it (the orange outline does: it is drawn by the shader).
So a Cube of scale 6 wearing the core's material looks 0.9 m wide and takes
every click within 6 m of itself. This holds for any graph that uses the
Output's `vertexOffset`. What to do:

- Select such a mesh in the Hierarchy. To click what is behind it, hide it
  with the eye on its Hierarchy row (or H): a mesh hidden in the Scene view is
  clicked through.
- To look at a material on a still object, use one whose graph does not move
  the vertices, or a copy of this one with `startSize` 1.
- These materials are made to be spawned: in Play a placed mesh grows to its
  full size, is eaten away within `seconds`, and stays in the scene unseen.

What it does not have yet: smoke. Its three materials are Additive, and an
Additive material can only add light. A dark piece is a Transparent material
(the golems' attack warnings use them: `Materials/VFX/Telegraph_*.mat`): with
Unlit ticked for a shape in chosen colours, without it for smoke that should
sit in the world's light, and with a Draw Order above 0 so that it is drawn
over the fire ("Which see-through thing is drawn over which", above).
`Materials/ExplosionCoreMat_Dark` is the core made that way.

### A hit on a shield

`ShaderGraphs/ShieldHit` draws one hit on a round shield: a flash where it was
struck and a ring that spreads from there over the shield's surface. It is not
put on the shield itself. It goes on a second sphere that lies over the shield
for the length of one ripple, so any number of hits can show at once and the
shield keeps its own material.

How the graph knows where the hit was:

- **Object Custom** holds the way the hit lies from the shield's centre (the
  script that plays the ripple writes it; see "A hit on a shield, from a
  script" below).
- **World Position** minus **Object Position**, through Normalize, is the way
  each pixel lies from the centre.
- The **Distance** between the two is how far that pixel is from the hit: 0 at
  the hit, about 1.4 a quarter of the way round, 2 on the far side.
- **Effect Progress** moves a ring outwards along that distance, and fades it.

| Parameter | What it does |
|---|---|
| `colour` | the ripple's colour |
| `seconds` | how long one ripple lasts (0.6) |
| `spread` | how far the ring travels, by the distance above (1.4: a quarter of the way round) |
| `width` | how thick the ring is (0.12) |
| `core` | how large the flash at the hit is (0.45) |
| `fill` | how much the area the ring has passed lights up (0.25; 0 = the ring alone) |
| `glow` | brightness; above 1 it blooms (6) |

Make the prefab once:

1. A material from `ShieldHit`. Tick **Additive** and **Double Sided**.
2. A Sphere at position 0, 0, 0 and scale 1, with that material.
3. Add Component > **MaterialParams** to it (this carries where the hit was).
4. Add Component > `EffectLife` (C#), `seconds` the same as the material's.
5. Make it a prefab and delete it from the scene.

In the Shader Graph window the preview shows the ripple starting from the top
of the sphere every five seconds (the preview's age runs from 0 to 5 again and
again, and with no script the hit counts as straight up): a quick way to tune
the numbers.

### A warning on the ground

The golems' attack warnings are one graph, `Assets/ShaderGraphs/Telegraph`, on
the three materials `Materials/VFX/Telegraph_Red`, `Telegraph_Orange` and
`Telegraph_Violet` (Transparent and Unlit, so a warning is the same colour in
sun and in shade; and **Projected**, above, so it lies on the ground as the
ground is). It draws, on the ground inside its box:

- a bright **rim** round the whole area that will be hit;
- a **fill** that thins towards the middle, so what stands in it stays visible;
- an **inner shape** that grows, with a bright front. **The hit lands as it
  meets the rim.**

The object tells the graph two things through its `MaterialParams` Custom:

| Custom | Meaning |
|---|---|
| x | how far the wind-up has got, 0 to 1 |
| y | the shape. 0 = a **lane**: the inner shape runs from the attacker's end to the far end. 1 = a **circle**: the inner circle grows from the middle |

Its opacity is the `MaterialParams` Emissive Scale, as for any Transparent
material.

The material's parameters:

| Parameter | Meaning |
|---|---|
| `colour` | the fill |
| `lineColour`, `glow` | the rim and the front: the colour, and how many times brighter (above 1 it blooms) |
| `rimWidth`, `frontWidth` | metres |
| `softness` | metres over which every edge fades |
| `fillEdge`, `fillCentre` | how solid the fill is at the rim and in the middle (0 to 1) |
| `falloff` | how quickly it thins away from the rim (1 = evenly) |
| `innerFill` | how much more solid the inner shape is |
| `lineOpacity` | how solid the rim and the front are |
| `heightFade` | metres over which the warning fades below the box's top and above its bottom |
| `groundNone`, `groundAll` | how level the ground has to be, by the Projection node's Facing Up (1 level, 0 a wall): nothing below `groundNone` (0.3, about 72 degrees), all of it from `groundAll` (0.55, about 57 degrees) |

The mesh is a **Cube**: the box the warning is drawn inside. The graph measures
in metres along the box's own axes, so the lines keep their width whatever the
size of the warning.

- A lane's width is the box's own x and its length the box's own z. The
  attacker's end is the end its own +Z points at, which is where
  `Quaternion.LookRotation(direction)` puts it when the box sits at the lane's
  middle.
- A circle is drawn 0.97 of the way out from the box's middle, measured
  through the air: scale the box to the diameter wanted divided by 0.97. On a
  slope or a bump that is the ground inside a ball, which is what a blast
  reaches.
- The box's own y is how far above and below its middle sheet ground still
  gets the warning. Tilt the box to lie along the ground and keep it thin.
- On a material that is not Projected the same graph draws on a flat mesh by
  its UVs (the Cube's top face, the Plane, the Disc), as it did before.

From a script, each frame of the wind-up:

```csharp
MaterialParams look = warning.MaterialParams;          // the entity needs the component
look.Custom = new Vector3(elapsed / windUpSeconds, 0f, 0f);   // 0 = a lane, 1 = a circle
look.EmissiveScale = 1f;
```

`Enemy` does this for every golem (`EnemyWeapon.cs`, `telegraphShaped`, on by
default; off gives the older warnings, which are flat and so show only on
ground level with the golem's feet):

- **Melee**: the strike box in front of the golem. The front reaches the far
  end as the blow lands.
- **A shot** (crossbow, axe): a thin lane to the point aimed at. The front
  reaches the end as the shot leaves.
- **The Spinner**: the path of its charge. The front reaches the end as it
  sets off.
- **The Cannon**: a lane up to a circle of the weapon's splash radius. The
  lane goes as the shell leaves; the circle stays while the shell is in the
  air and **closes as the shell lands**. An attack dropped before the shell
  leaves takes the circle with it, and so does the golem's death.

**Where each box is put.** For every warning `Enemy` looks straight down for
the ground at a few places under the attack, and lays the box as the flat
sheet that fits what it found: tilted along the slope (a wide one rolled to a
side slope as well), and as thick as that ground strays from the sheet plus a
margin each way. So the warning follows the ground, and the box takes in as
little as it can of what stands on it.

Ground counts only where **someone standing on it would be hit**:

- **A shot**: ground no more than `telegraphHitHeight` (6 m) under the shot's
  own line from the muzzle to the point aimed at. Where the ground falls away
  further than that under the shot, there is no warning: a shot across a
  valley warns at both ends and not on the valley floor; a shot at something
  high in the air warns only as far as the ground stays in reach.
- **Melee**: ground within the strike's own height of the golem's feet (the
  larger of `verticalReach` and half of `meleeHeight`).
- **The Spinner**: ground within half of `telegraphHitHeight` of its feet,
  along its path.
- **The Cannon's circle**: the ground round the impact point, no further above
  or below it than the splash radius.

Three numbers on `Enemy`, in every golem's Inspector:

| Field | Meaning |
|---|---|
| `telegraphHitHeight` | a shot: metres below its line that ground still gets the warning. A mech's height and some to spare (6): raise it for taller torsos |
| `telegraphGroundMargin` | metres a box reaches above and below the ground it found (0.4). Larger forgives rougher ground between the places looked at; smaller keeps more of the bodies in it clear |
| `telegraphProbeSpacing` | metres between the places along a lane where the ground is looked for (2.5; never more than 13 places, three abreast on a wide lane) |

The ground is looked for when a warning starts and again only when it has
moved 5 cm, so a golem standing through its wind-up looks once.

The edge bars ("Telegraph Edge 1..4") and the "Telegraph Fill" canvas in the
golem prefabs are no longer shown; the graph draws the rim itself.

Things to know:

- All eight golem prefabs use `Telegraph_Red`. The three materials kept their
  files and ids. `Tools/set1_migration/add_additive_vfx.py --apply` writes
  those three materials afresh as plain ones: after a run of it they have to
  be made from the graph again. The "Telegraph Splash" of `Golem Cannon` and
  `Golem Elite Ranged` is a Cube now (it was the flat Disc): a Projected
  material needs a volume.
- **Flat tops inside a thick box get the warning too.** On even ground a box
  is 0.8 m thick and only what is at foot height is in it. Over rolling ground
  a long lane cannot lie along all of it, the box grows as thick as the ground
  strays, and the top of a mech standing in the lane can be inside: a stripe
  the lane's width across it. The wide warnings (melee, the circle) are short
  and stay thin.
- **Where the ground leaves the box** (a rock taller than the margin, a ledge
  between two of the places looked at) the warning fades out on it.
- **In a network game a client sees the lane without its inner shape.**
  `NetEnemyView` sends the lane's place, size and turn - so the client has the
  very box the host laid over the ground, and draws on its own ground with it -
  but not the Custom numbers; one more number (the wind-up's share) would do
  it. The splash circle is not sent at all, as before.
- A warning is a Transparent mesh: it is drawn before the Additive glows and
  under every particle.

### The weapons' muzzle flashes

Six prefabs in `Assets/Prefabs/VFX`: `MuzzleFlash_Blaster`, `MuzzleFlash_Sniper`,
`MuzzleFlash_Cannon`, and the same three ending in `_Enemy`. The players' are the cyan and blue of
their explosion, the enemies' red. No drawn textures, and no smoke.

Each is the same five pieces under an entity called **Barrel**, whose own +Y is the way out of the
barrel (the weapon models' Muzzle marker points that way). To turn a whole flash, turn Barrel.

| Piece | What it is |
|---|---|
| Blast | the built-in Sphere, stretched along the barrel, with `MuzzleBlastMat`: tongues of flame that shoot out and are eaten away from the tip (graph `MuzzleBlast`) |
| Flare | the built-in Plane, square to the barrel at the muzzle, with `MuzzleFlareMat`: a star of spikes, a bright middle, and for the Sniper and the Cannon a thin ring running outward (graph `MuzzleFlare`) |
| Flash | one soft dot with a light, for a few frames |
| Sparks | a handful of stretched sparks in a narrow cone out of the barrel |
| Embers | the Cannon only: a few that fall |

What differs between weapons is in the prefabs, not in the materials: the pieces' sizes, and each
mesh's **Custom** (its Material Params component), which the two graphs read:

- Blast: Custom X = how long it lasts, in seconds (0 = the material's Seconds).
- Flare: Custom X = how long it lasts; Custom Y = the ring, 0 none to 1 full.

So there are four materials in all (`MuzzleBlastMat`, `MuzzleFlareMat`, and their `_Enemy`
copies): change a colour there and all three weapons of that side follow. The streaks, how fast
they are eaten, the spikes and the glow are sliders on the same materials.

The root has Effect Life with **Seconds** set (0.3 to 0.8 s) and **Play Particles off**: the
weapons' code starts the particles itself when it spawns the flash, and starting them twice would
be two bursts. An effect spawned by code that does not start its particles leaves it ticked.

In the graph window's preview the two graphs play once every 5 seconds (the preview's Effect Age
runs 0 to 5): the Blast on the Sphere, the Flare on the Plane.

### The mission's areas and the way to go

The mission's markers are drawn on the ground itself, as the attack warnings are: each is a
**Cube** with a **Projected** material (above), so it follows slopes and steps, and nothing of it
is cut by the ground or left hanging over a dip. No bars, no flat discs, no drawn textures.

Two graphs, and two prefabs in `Assets/Prefabs/VFX` that the mission's scripts spawn:

| Prefab | Graph | What it draws |
|---|---|---|
| `ZoneMarker` | `ShaderGraphs/ZoneMarker` | an area's **border**, a **band** of light just inside it with streaks running through it, a brighter stretch that travels round the border, and (for an area being captured) an **arc** inside the border that fills as the hold runs |
| `GuideChevron` | `ShaderGraphs/GuideChevron` | a pair of **chevrons** pointing the way to go, with a wave of light that runs from one marker to the next |

What a marker is told through its `MaterialParams`:

| | `ZoneMarker` | `GuideChevron` |
|---|---|---|
| Custom x | how much of the hold is done, 0 to 1. 0 = no arc at all; anything above 0 draws the arc's track | where this marker sits in the wave: its distance along the way, in wavelengths |
| Custom y | the shape: 1 = a circle, 0 = a box | - |
| Emissive Scale | how solid it is (the scripts fade and pulse it) | how solid it is |

Both measure in metres along the Cube's own axes, so the lines keep their width whatever the size
of the area.

- **A box** is the whole Cube: its own x and z are the area's width and depth.
- **A circle** is drawn 0.97 of the way out from the Cube's middle, measured flat (along the
  Cube's own x and z, which is how the mission decides who is inside): scale the Cube to the
  diameter wanted divided by 0.97.
- **The Cube's own y** is how far above and below its middle ground still takes the marker.
  Keep it thin (the scripts use 3 to 4 m) so that the tops of what stands in the area stay clear.
- **The chevrons point along the Cube's own forward**, its -Z: where
  `Quaternion.LookRotation(the way to go)` turns it.
- On a material that is not Projected both graphs draw on a flat mesh by its UVs, which is also
  what the Shader Graph window's preview shows.

The materials (`Assets/Materials/VFX`), all Transparent, Unlit and Projected:

| Material | Used for |
|---|---|
| `ZoneMarker_Waiting` (amber) | an area nobody holds yet; the payload's ring with nobody near |
| `ZoneMarker_Holding` (blue) | an area being held; the checkpoint the payload is heading to; the ring while contested |
| `ZoneMarker_Failed` (red) | an area lost; the ring while the payload rolls back |
| `ZoneMarker_Complete` (green) | a captured area; the ring while the payload advances |
| `ZoneMarker_Extract` (green, livelier) | the extract |
| `ZoneMarker_Spawn` (pale cyan) | the pad the players start on |
| `GuideChevron_Amber` | the way to the next checkpoint |

`ZoneMarker`'s parameters:

| Parameter | Meaning |
|---|---|
| `colour` | the band |
| `lineColour`, `glow` | the border and the arc: the colour, and how many times brighter (above 1 it blooms) |
| `rimWidth`, `softness`, `lineOpacity` | the border's width and every edge's fade, in metres; how solid the lines are |
| `bandWidth`, `bandFalloff`, `bandOpacity` | how far in the band reaches (metres), how quickly it thins, how solid it is at the border |
| `streaks`, `streakStretch`, `streakSpeed`, `streakContrast` | the streaks in the band: how many round the area, how long, how fast they run in from the border (negative: outward), how much they stand out |
| `sweepSpeed`, `sweepBoost` | the brighter stretch: turns round the border a second, and how much brighter |
| `arcInset`, `arcWidth` | the arc: metres in from the border, and its width |
| `arcTrack`, `arcGlow` | how solid the part of the arc not yet filled is, and how bright the filled part |
| `heightFade`, `groundNone`, `groundAll` | as for the warnings: the fade at the Cube's top and bottom, and how level ground has to be |

`GuideChevron`'s: `colour`, `lineColour`, `glow`; `reach` (how much of the Cube's width the arms
take), `slope` (how swept back they are), `thickness` and `gap` (metres), `secondChevron` (how
solid the one behind is, 0 = a single chevron); `waveSpeed` (waves a second past any one marker),
`waveSharpness`, `restOpacity` (how solid a chevron is between waves); and the same three for the
ground.

**Who lays them.** Two scripts on the level's "Sub Level Generator" (they only read the mission's
state, and each machine draws its own):

- `MissionZoneEffects` (with the `MissionController`): a marker under each capture area's chunk,
  under the extract and under the start pad, sized to the chunk's footprint less `inset`. By the
  area's state: Waiting amber; Holding blue with the arc filling; Warning amber, pulsing, the arc
  kept; Failed red, pulsing; Complete green and fainter (`capturedOpacity`). An area shows only
  while it is the one being played, as before; a captured one stays. The extract shows faintly
  from the start (`extractClosedOpacity`, 0 = hidden until it opens) and fully once open. The
  beacons are switched as before.
- `EscortEffects` (with the `EscortObjective`): the **ring** under the payload, `radius` across,
  laid along the way's slope there, its material by what the payload is doing; a **chevron**
  every `guideSpacing` metres of the route from the ring's edge to the next checkpoint (they stay
  where they are while the payload comes up to them; `guideWavelength` is the distance from one
  wave of light to the next); and a **circle** on the checkpoint it is heading to.

Both hide the chunks' flat "Footprint" meshes (`hideFlatFootprints`), which the markers replace.

They take the place of `MissionZoneVisuals` and `EscortVisuals` (the outlines made of bars), which
are still in the three mission scenes, **unticked**. To go back, untick the new script and tick
the old one on the "Sub Level Generator"; have only one of each pair on.

Things to know:

- **A marker colours what is in its Cube, not only the ground**: a flat top that reaches into
  it (a low crate, a ramp) gets the lines too. Walls and sides do not.
- **Where the ground leaves the Cube** (a rock or a ledge taller than half its `thickness`) the
  marker fades out on it. Raise `thickness` for rougher ground.
- **From far away** a marker on the ground is hidden by any rise in between: the beacons are
  still what shows where an area is.
- A marker is a Transparent mesh: drawn before the Additive glows and under every particle.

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

### A trail that shows what the attack hits

A blade is usually shorter than its attack reaches. `SetReach` pushes the
ribbon's tip out to the edge of the attack's hit area, so the streak shows what
the swing hits and not only where the blade is:

```csharp
Trail.SetReachAll(weapon, attacker, 6f, 2.75f);   // 6 m ahead of the attacker, 2.75 m to each side
Trail.ClearReachAll(weapon);                      // the blade's own tip again
```

The area lies on the ground plane and is measured from where `attacker` is each
frame, along the way it faces (or along a direction you pass, for an attack
whose direction was fixed when it started). With a side it is a box that starts
at the attacker; with side 0 it is a circle of that radius. The tip keeps its
height and its bearing from the attacker and is only moved outwards: never
closer than the blade's own tip, and a blade pointing behind a box is left
alone. The ribbon's base stays on the blade. Nothing is saved: it lasts until
`ClearReach`.

### The mech's melee trails

`MechPlayer` does all of the above for the mech's weapons
(`Assets/Scripts/Player/MechBodyAnimation.cs`, `StartTrail` / `AimTrail`):

- Every ribbon under a melee weapon part is off while the game runs
  (`MechPart.SetMounted`), and on from **Trail Lead Seconds** before the hit
  lands to **Trail Tail Seconds** after it (0.22 and 0.12, on the Mech Player).
  The Spinner's third sword hit keeps its trail on for as long as its hit area
  is active (**Sword Spin Hit Seconds**), and during the Spinner's Spin the
  melee weapons' trails are on for the whole ability.
- **Trail Shows Reach** is unticked by default: the ribbon follows the blade.
  Ticked, its tip is drawn at the edge
  of that swing's hit area, from the same numbers the damage uses: the sword's
  box (Melee Center Z, Melee Size X / Z and Unity Scale on the Mech Player:
  6.05 m ahead, 2.75 m to each side, slid forward when the reach assist does);
  a weapon with its own Melee Width, its Range and that width; the Spinner's
  third sword hit, a circle of its all-round reach.
- **Trail Reach Round** draws an arc as far out as the box goes ahead instead
  of the box itself: smoother, but it shows a little less than the box's corners
  really hit and more than its sides do.
- A new melee weapon needs nothing in code: put an entity with a Trail under its
  part and it is switched and aimed the same way.

### Switching a beam from a script

```csharp
Beam beam = Beam.Of(muzzle);     // null if that entity has no Beam
beam.SetEnd(hitPoint);           // the far end: a point of the world
beam.On = true;                  // show it
...
beam.On = false;                 // gone
```

| Call | Does |
|---|---|
| `Beam.Of(entity)` | the Beam on that one entity, or null |
| `Beam.SetOnAll(entity, on)` | switches every Beam on the entity and under it; returns how many |
| `beam.On` | draw it or not. On again = its Effect Age starts from 0 |
| `beam.SetEnd(worldPoint)` | the far end is that point of the world (give it every frame for a moving hit point) |
| `beam.SetTarget(entity)`, `beam.SetTarget(entity, offset)` | the far end follows that entity (offset: a point in the entity's own space, `Vector3.Up` = 1 m above its origin). If the entity is destroyed the beam stays where it last was until you switch it off or give it another end |
| `beam.UseLocalEnd()` | the far end is the Inspector's End again |
| `beam.Start`, `beam.LocalEnd` | the Inspector's two points, to change while playing |
| `beam.Width`, `beam.Color` | its width and colour, to change while playing |
| `beam.Restart()` | its Effect Age starts from 0 again without switching it off. It only shows with a material that uses `EffectAge` or `EffectProgress`: with `BeamGlow` the beam flashes again, as if fired again; with the built-in material nothing changes |

The same rule as for trails: a beam is drawn on each machine and nothing of it
is sent, so switch it where every machine runs the same code.

### A shot's streak

For the line a shot leaves in the air there is nothing to set up: no entity, no
component, no material. One call where the shot leaves:

```csharp
Beam.Shoot(muzzle, hitPoint, new Color(0.25f, 0.6f, 1f));
```

It draws a soft-edged line between the two points of the world: bright and wide
at once, then thinning and gone. It faces every camera like any beam, and there
is nothing to switch off or destroy afterwards.

| Argument | Meaning |
|---|---|
| `from`, `to` | the two ends, as points of the world |
| `color` | its colour |
| `width` | metres across at the moment of the shot (0.4). It thins to about a third |
| `seconds` | how long it lasts (0.25) |
| `brightness` | how many times brighter than the colour it starts (4). Above 1 it blooms. It falls away fast at first |
| `endWidth` | the far end's width as a share of the width (1) |

**The Sniper does this already.** A weapon whose entry in `MechLoadout.cs` has
`ShotBeam = true` (the Sniper) draws a streak along its shot when it fires, from
the muzzle to the end of its range or the first piece of the level in the way:
blue when the player fired it, red when a golem did. The colours, width, time
and brightness are the five numbers at the top of
`Assets/Scripts/VFX/ShotBeam.cs`. To give another weapon a streak, add
`ShotBeam = true` to its entry. The streak is decoration: the shot is still the
projectile, and hits when and what the projectile hits.

`Assets/Scripts/TestScripts/BeamTest.cs` sweeps a beam round its entity and
tries all of this from the keyboard (B, G, R, X). Give the beam a material made
from `BeamGlow` first, or R has nothing to show.

### The cannon's explosion

A shot whose weapon has Splash bursts where it lands, in the colour of whoever
fired it. The two effects are fields of the `MechProjectile` script on the
shot's own prefab:

| Field | Meaning |
|---|---|
| `playerExplosion` | the effect prefab for a player's shot. Empty = none |
| `enemyExplosion` | the effect prefab for an enemy's shot. Empty = none |
| `explosionGroundSnap` | metres (1.5). Ground this close under the impact takes the burst, so that its ring lies on the ground; a hit higher up bursts where it is. 0 = always at the impact |
| `explosionFit` | 1. The burst is scaled so that its fire reaches this share of the weapon's splash radius. 0 = the size the effect was made |

They are set on `Prefabs/Player/Projectile Cannon`, the one shell that the
player's Cannon part and the golems' cannons all fire:

| Who fired | Effect | Its materials |
|---|---|---|
| a player | `Prefabs/VFX/Explosion_VFX` | `ExplosionFireMat`, `ExplosionCoreMat`, `ExplosionRingMat` |
| an enemy | `Prefabs/VFX/Explosion_VFX_Enemy` | the same three with `_Enemy` at the end |

- **The burst is the size of the damage.** The whole effect is scaled so that
  its child named `Fire` (a built-in Sphere) is as wide as the weapon's
  `SplashRadius`, the one the damage and the golems' warning disc use, as it
  was rolled for that weapon. Everything else in the effect keeps its
  proportion to the fire: to have a wider ring, scale the Shock Ring in the
  prefab. Particles keep their own speeds and sizes. The fire's edge is soft,
  so at `explosionFit` 1 what is seen ends a little inside the radius; raise or
  lower the number to taste. An effect with no child named `Fire` is not
  scaled.
- **Who fired** is asked once, when the shot leaves: an enemy's shot is one
  launched at a target, or one whose shooter is an `Enemy`. Everything else is
  a player's, a `NetMechPlayer` included. The Sniper's streak asks the same.
- **The enemy's effect is a copy** of the player's with other colours: the
  three materials' colour parameters, each emitter's Colour Start and End, and
  the Flash's light. A change to the shape of one (sizes, timings, counts) has
  to be made in the other too.
- **Another weapon**: give its projectile prefab the two fields. Only a Splash
  weapon bursts (`Attack = MechAttackType.Splash` and a `SplashRadius` in
  `MechLoadout.cs`).
- **A shell stopped by a Shield dome does not burst**: the dome shows its own
  hit. Nor does a player's shell that reaches the end of its range having hit
  nothing: it ends in the air, as it always has.
- `Tools/SceneGen/SceneGen.Player.ps1` writes the projectile prefabs afresh
  with `spinDegreesPerSecond` alone. After it has been run, the two fields on
  `Projectile Cannon` are empty and have to be set again.
- The burst is decoration: each machine that runs the shot's impact spawns its
  own, and it is never a network object.

### A hit on a shield, from a script

```csharp
ShieldHit.Play(hitPrefab, shield, point);
```

`shield` is the entity whose sphere is the shield, `point` where it was hit (a
point of the world, on or near its surface), `hitPrefab` the prefab from "A hit
on a shield" above. The ripple becomes a child of the shield: it has the
shield's size, moves with it, and goes when the shield is destroyed. Nothing
has to be removed afterwards.

**The Shield head's dome does this already.** An enemy shot stopped by the
dome (`MechProjectileShields`) plays the Mech Player's `shieldHitPrefab` on the
dome where the shot met it. With no prefab set there is no ripple and nothing
else changes.

`Assets/Scripts/TestScripts/ShieldHitTest.cs` tries it without a fight: on a
Sphere, H plays one hit at a random point and J a volley of five.

### A weapon's muzzle flash

A weapon part's **Fire Vfx** (`MechPart`) and an enemy's **Fire Vfx** and **Elite Alt Fire Vfx**
(`Enemy`) are prefabs spawned at the weapon's Muzzle, with the Muzzle's rotation, each time a shot
leaves. Both already did this; they now name the new flashes:

| Weapon | Players (`Prefabs/Parts`) | Enemies (`Prefabs/Enemy`) |
|---|---|---|
| Blaster | Part Small Crossbow: `MuzzleFlash_Blaster` | Golem Crossbow: `MuzzleFlash_Blaster_Enemy` |
| Sniper | Part Large Crossbow: `MuzzleFlash_Sniper` | Golem Heavy Crossbow, and the Elite Ranged's second weapon: `MuzzleFlash_Sniper_Enemy` |
| Cannon | Part Cannon: `MuzzleFlash_Cannon` | Golem Cannon, and the Elite Ranged's first weapon: `MuzzleFlash_Cannon_Enemy` |

Nothing in the scripts changed. The old effects (`Blaster_FireVFX`, `Cannon_FireVFX`,
`LCrossbow_FireVFX`) are still in the folder, no longer used by a weapon; `Tools/set1_migration`'s
scripts and `VFXTest.scene` still name them.

### Changing the scene's look while playing

The scene's look is its Skybox component: fog, exposure, the ambient light, the
colour grading. A script can blend the scene to another look while the game runs
(a boss phase, an alarm, a storm rolling in) and blend back. The Skybox
component itself is never changed, so nothing has to be put back.

**A look is a data asset.** Asset Browser > right-click > Create Data Asset >
**SceneLook**; double-click the file to edit it. `Assets/Data/Looks` has three
to start from: `Red Alert`, `Thick Fog`, `Dusk`.

| Group (tick it to have the look change it) | Its values |
|---|---|
| Change Exposure | `exposure`: overall brightness (1 = as the scene is) |
| Change Sky | `skyBrightness`: the sky picture's brightness |
| Change Ambient | `ambientIntensity`; `ambientSky` and `ambientGround` (the two colours only count in a scene whose Skybox has Ambient From Sky off) |
| Change Fog | `fogDensity` (0 = none; 0.01 to 0.05 is plenty), `fogColour`, `fogStart` (clear metres in front of the camera), `fogHeightFalloff`, `fogBaseHeight`, `fogMaxOpacity` |
| Change Grading | `contrast` (1), `saturation` (1; 0 = black and white), `temperature` (0; negative cooler, positive warmer), `colourFilter` (white = none) |
| Change Vignette | `vignetteIntensity` (dark corners), `vignetteSoftness` |

A group that is not ticked is left as the scene has it, whatever its values say.
Every value means what the Skybox field of the same name means, so a look can be
worked out on a Skybox in a test scene and its numbers copied into the file.

**From a script:**

```csharp
public SceneLook redAlert;      // drag a SceneLook .asset onto the field

redAlert.BlendTo(2f);           // two seconds, from whatever is on screen now
SceneLook.Restore(3f);          // back to the scene's own look
```

- **A new blend starts from what is on screen**, so one look can interrupt
  another, or a restore, without a jump. 0 seconds = at once.
- **From one look to another:** what both change goes from one value to the
  other; what only the old one changed fades back to the scene's; what only the
  new one changes fades in.
- **It ends by itself** when Play stops and when another scene is loaded. A look
  that should carry over a load is asked for again in the new scene.
- **Without an asset:** `SceneLooks.BlendTo(settings, seconds)` takes a
  `SceneLookSettings` made in code (start from `SceneLookSettings.Neutral`, set
  `Parts` and the values). `SceneLooks.IsActive`, `IsBlending`, `Progress`.
- **Not part of a look:** toon shading on or off, the sky's picture, volumetric
  fog on or off. They cannot be blended.
- **The player's options still have the last word** (brightness, vignette off).
- **It shows in the Scene view too** while playing: it is the scene's look, not
  one player's. For one player's screen use `ScreenEffects`
  (`Docs/ScreenEffects.md`).

**Tuning a look.** A change to a look's file shows the next time Play starts
(data assets are loaded then). To tune while playing, put
`Assets/Scripts/TestScripts/SceneLookTest.cs` on an entity: keys 1 to 3 blend to
the three looks dragged onto it, 0 restores, and **4 switches on a live look
made of the script's own Inspector fields**, which follow every change at once.
Copy the numbers you settle on into a look file.

**Multiplayer.** The scene's look is the same for every player, so every
machine starts the same blend itself: the Host sends an event
(`Network.SendEvent`) and a script that runs everywhere calls `BlendTo` when it
arrives. Nothing of a look is sent or saved. A script that runs only on the Host
changes the Host's picture alone. A player who joins late needs the event again
(or the look read from synced state).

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

## If the combat scripts change: what to connect again

The effects themselves (prefabs, materials, graphs, the scripts in `Assets/Scripts/VFX`) do not
depend on how combat is written. What does is the handful of places where combat code says that
something happened. All of them go through one class, **`CombatVfx`** (`Assets/Scripts/VFX/CombatVfx.cs`);
a new weapon, bullet or enemy system only has to make the same calls.

| When this happens in combat | Call | What to pass | Where it is called today |
|---|---|---|---|
| A shot leaves, for a weapon that draws a streak (the Sniper) | `CombatVfx.ShotFired(from, direction, range, enemyShot, shooter)` | where it starts, its direction, how far it can fly, whether an enemy fired it | `MechProjectile.Launch` |
| An explosive shot lands | `CombatVfx.BlastLanded(playerBurst, enemyBurst, point, radius, fit, enemyShot, groundSnap, self)` | the two explosion prefabs (`Explosion_VFX`, `Explosion_VFX_Enemy`), the impact point, the damage radius, 1, who fired, 1.5 | `MechProjectile.SpawnExplosion` |
| A heavy melee blow lands (the mace) | `CombatVfx.HeavyBlowLanded(burst, mark, point, radius, self)` | `GroundImpact_Burst`, `GroundImpact_Mark`, the middle of the hit area, half its width | `MechPlayer.PlayGroundImpact` (`MechGroundImpact.cs`) |
| A shield stops a shot | `CombatVfx.ShieldBlocked(ripple, shield, point)` | the ripple prefab, the shield's sphere, where it was hit | `MechPlayer.ShowDomeHit` (`MechSetAbilities.cs`) |
| A melee swing begins / ends | `CombatVfx.SwingTrail(weapon, true / false)` | the weapon's entity (its Trail is on a child) | `MechPlayer.SetTrail` (`MechBodyAnimation.cs`) |
| Anything should shake the camera | `CombatVfx.ShakeCamera(strength, seconds)` | | `EffectLayer` |
| A weapon fires (the muzzle flash) | no call: a Prefab field on the weapon, spawned at its muzzle | `MuzzleFlash_Blaster / _Sniper / _Cannon` (and `_Enemy`); the muzzle's own +Y must point out of the barrel | `MechPart.PlayAttack`, `EnemyWeapon.SpawnFireVfx` |

Three things are more than a call:

- **The camera shake** is the mech player's own (`MechPlayer.StartShake`). A new player or camera
  script takes it over by setting `CombatVfx.CameraShaker = (strength, seconds) => ...` once.
- **The attack warnings** last for the whole wind-up and are driven every frame, so they live with
  the enemy's weapon code (`EnemyWeapon.UpdateShapedTelegraph`, `UpdateShapedSplash`). The part
  that is hard to write again is not there any more: **`WarningGround.LayLane` and `LaySplash`**
  (`Assets/Scripts/VFX/WarningGround.cs`) give the box that lies on the ground under an attack. A
  new enemy system needs, each frame of a wind-up: a Cube with a `Telegraph_*` material and a
  MaterialParams, placed in that box (position `box.Centre`, rotation
  `Quaternion.LookRotation(box.Along, box.Up)`, scale width x `box.Widen`, `box.Thickness`,
  `box.Run`), with `Custom.x` = how far through the wind-up (0 to 1) and `Custom.y` = 0 for a lane,
  1 for a circle. "A warning on the ground" above has the details.
- **Gameplay that was fixed alongside the effects** lives in the combat scripts and is not an
  effect: melee hits and trails timed on a clock that stands still during a hit stop, the mace's
  combo timeline (`MechMaceCombo.cs`), the Spinner's contact damage (`MechSpinContacts.cs`). A
  rewrite that drops `MechBodyAnimation.cs` drops these; the two helper files have no engine calls
  and can be kept.

## Where the code is

| What | Where |
|---|---|
| The effect clock (Playing time) and each proxy's start and seed | `Renderer::GetEffectTime`, `SetRenderProxyEffect` (`Engine/src/Graphics/RenderSystem.h`) |
| Stamping an entity when it first appears | `RenderExtractSystem::BeginEffect` (`Engine/src/Graphics/RenderExtractSystem.cpp`) |
| What the shaders get | `InstanceData::effectAge`, `effectSeed` (`RenderTypes.h`, `Assets/Shaders/ModelVertex.slang`); `SurfaceInput` (`Surface.slang`) |
| A particle drawn by a material's surface | `Assets/Shaders/ParticleStage.slang` (the end of `SurfaceTemplate.slang`), `ParticleQuad.slang`; `ParticlePass::BuildSurfacePipeline`, `Record` (`Engine/src/Graphics/Passes/ParticlePass.cpp`); `MaterialShaders::ParticlePipeline`; `ParticleEmitter::materialAsset` (`Components.h`); `GpuParticle::velocity`, `life` (`RenderTypes.h`) |
| The Particle nodes | `Editor/src/ShaderGraph/ShaderGraphNodes.cpp`; graphs are compiled for particles in `Editor/src/Shaders/ShaderHotReloadLayer.h` |
| Particles that are meshes | `ParticleEmitter::meshAsset`, `meshScale` (`Components.h`); each particle's turn: `Engine/src/Graphics/Particles/ParticleMesh.h` (`Tools/ParticleTests`); sent in `ParticleSystem::Submit` (`ParticleDrawDesc::mesh`); drawn by `ParticlePass::Record` with `particleMeshVert` / `particleMeshFrag` in `Assets/Shaders/Particle.slang`; the example: `Assets/Prefabs/VFX/MeshParticles_Demo.cprefab` |
| Playing and reusing an effect | `Assets/Scripts/VFX/Effect.cs` (`Effect.Play`, `Stop`, `Release`); `EffectLife.cs` (`Replay`, and its end goes through `Effect.Release`); `Prefab.Id` (`ManagedScripts/Runtime/Prefab.cs`) |
| The Effect Preview window | `Editor/src/ImGui/Panels/ImGuiPanel_EffectPreview.{h,cpp}` (the timing); `Engine/src/Graphics/EffectPreview.{h,cpp}` (the table), read in `RenderExtractSystem.cpp` (a mesh's age, hidden) and `ParticleSystem.cpp` (play, hold, start over, run on) |
| Distortion | the Scene Colour node (`ShaderGraphNodes.cpp`); `SceneColourAt` and binding 13 in `Assets/Shaders/Surface.slang`; `kSceneColourBinding` (`RenderTypes.h`); `MaterialShaders::ReadsSceneColour`; the copy: `ScenePass.cpp` (`colourReaders`); `Assets/ShaderGraphs/HeatHaze.shadergraph`, `ShockDistortion.shadergraph` |
| What combat code calls | `Assets/Scripts/VFX/CombatVfx.cs`; the warnings' ground: `Assets/Scripts/VFX/WarningGround.cs` |
| An effect's timeline | `Assets/Scripts/VFX/EffectLayer.cs`; `EffectLife.cs` arms the layers (`Visit`, `AnyPending`); `MechPlayer.ShakeCamera` (`Assets/Scripts/Player/MechGroundImpact.cs`); the example: `Assets/Prefabs/VFX/EffectTimeline_Demo.cprefab` |
| A heavy blow on the ground | `Assets/Scripts/VFX/GroundImpact.cs`, `GroundMark.cs`; `Assets/Scripts/Player/MechGroundImpact.cs` (called after `MeleeHit` in `MechPlayer.cs`); `MechPart.impactVfx` / `impactMark`; `Assets/ShaderGraphs/ImpactCracks.shadergraph`; `Assets/Prefabs/VFX/GroundImpact_Burst.cprefab`, `GroundImpact_Mark.cprefab` |
| The nodes | `Editor/src/ShaderGraph/ShaderGraphNodes.cpp` |
| The Shader Graph window's preview | `Editor/src/ImGui/Panels/ImGuiPanel_ShaderGraph.cpp` (`DrawPreview`, `DrawPreviewSetup`, `SyncPreviewValues`); the blends, the backdrop and the camera's planes: `Editor/src/ShaderGraph/ShaderGraphPreviewSetup.h` (`Tools/ShaderGraphTests`) |
| Changing the scene's look | `SceneLookBlend` (`Engine/src/Graphics/SceneLook.h`; `Tools/ScreenEffectsTests`), laid over the frame's environment in `Renderer::Update` (`RenderSystem.cpp`), cleared at Stop and on a scene change (`Core.cpp`); from C#: `ManagedScripts/Runtime/SceneLooks.cs`, `Engine/src/Scripting/Bindings/SceneLookBindings.cpp`; the data asset class: `Assets/Scripts/VFX/SceneLook.cs`; `Assets/Data/Looks`; `Assets/Scripts/TestScripts/SceneLookTest.cs` |
| Show selected node | `ShaderGraph::Options::previewNode`, `PreviewPinType`, `NodeAsSurface` (`Editor/src/ShaderGraph/ShaderGraphGenerator.{h,cpp}`; `Tools/ShaderGraphTests`); the tick, Hold and Pin: `ShaderGraphPanel::DrawPreview`, `UpdateLive` |
| Vertex colour and alpha | `Vertex::color` (`Engine/src/Graphics/Vulkan/RenderLayouts.h`); `SurfaceInput::vertexColour`, `vertexAlpha` (`Surface.slang`) |
| The script | `Assets/Scripts/VFX/EffectLife.cs` |
| Trails | the `Trail` component (`Engine/src/ECS/Components/Components.h`), `TrailSystem` and `Trails/TrailRibbon` (`Engine/src/Graphics`); tests in `Tools/TrailTests`; from C#: `ManagedScripts/Runtime/Trail.cs`, `Engine/src/Scripting/Bindings/TrailBindings.cpp` |
| A trail's tip at an attack's reach | `TrailReachTip` (`Engine/src/Graphics/Trails/TrailRibbon.h`), `Trail.SetReach` (C#); for the mech: `AimTrail` in `Assets/Scripts/Player/MechBodyAnimation.cs` |
| Beams | the `Beam` component (`Components.h`), `BeamSystem` and `Beams/BeamStrip` (`Engine/src/Graphics`); tests in `Tools/TrailTests`; from C#: `ManagedScripts/Runtime/Beam.cs`, `Engine/src/Scripting/Bindings/BeamBindings.cpp` |
| Turning a strip to each camera | `Renderer::SubmitFacingCamera` (`RenderSystem.h`), `kInstanceFacesCamera` (`RenderTypes.h`), `ModelFacingCamera` (`Assets/Shaders/ModelVertex.slang`) |
| The scene's depth for see-through materials | `SceneViewDepth` and `sceneDepthCopy` (`Assets/Shaders/Surface.slang`); `kSceneDepthBinding` (`RenderTypes.h`); the copy and the draw order: `ScenePass` (`Engine/src/Graphics/Passes`); which shaders ask: `MaterialShaders::ReadsSceneDepth` |
| Particles over their life | `Engine/src/Graphics/Particles/ParticleCurves.h` (the lists of keys; `Tools/ParticleTests`), `ParticleSystem::Submit`, the Inspector's fields: `Editor/src/ImGui/CurveWidgets.{h,cpp}` (properties marked `MetaDataTypes::GRADIENT` / `CURVE`) |
| Particle turbulence and inherited velocity | `Engine/src/Graphics/Particles/ParticleMotion.h` (the wind, the emitter's velocity; `Tools/ParticleTests`), `ParticleSystem::Simulate` and `Spawn` |
| What a see-through material draws, and in which order | `MaterialData::unlit` and `order` (`RenderTypes.h`); the Unlit branch of `fragMain` (`Assets/Shaders/SurfaceTemplate.slang`, `kFlagUnlit`); the sequence: `Engine/src/Graphics/SeeThroughOrder.h` (`Tools/ScreenEffectsTests`), used by `ScenePass::DrawQueue`; the material file's `unlit` and `order` keys: `ResourceManager.cpp`; an example: `Assets/Materials/ExplosionCoreMat_Dark.mat` |
| Projected materials | `MaterialData::projected` (`RenderTypes.h`; the material file's `projected` key: `ResourceManager.cpp`); which faces and which depth test: `SeeThroughOrder::Projects`, `FacesOf` (`Engine/src/Graphics/SeeThroughOrder.h`; `Tools/ScreenEffectsTests`), set per draw in `ScenePass::DrawQueue`; in the shaders: `kFlagProjected`, `SceneViewPosition`, `ObjectSpacePoint` and `SurfaceInput::objectAxisX/Y/Z`, `cameraForward` (`Assets/Shaders/Surface.slang`, filled in by `SurfaceTemplate.slang`); the Projection and Scene Position nodes: `GraphProjectedPoint`, `GraphProjectedInside`, `GraphProjectedFacingUp` (`Assets/Shaders/GraphNodes.slang`), `ShaderGraphNodes.cpp` (`Tools/ShaderGraphTests`) |
| A warning on the ground | `Assets/ShaderGraphs/Telegraph.shadergraph`; `Assets/Materials/VFX/Telegraph_Red.mat`, `Telegraph_Orange.mat`, `Telegraph_Violet.mat`; `Enemy.UpdateShapedTelegraph`, `UpdateShapedSplash`, `ShellLeft`, and the boxes over the ground: `LayLaneOverGround`, `ProbeLane`, `LaySplashOverGround` (`Assets/Scripts/Enemy/EnemyWeapon.cs`) |
| The mission's areas and the way to go | `Assets/ShaderGraphs/ZoneMarker.shadergraph`, `GuideChevron.shadergraph`; `Assets/Materials/VFX/ZoneMarker_*.mat`, `GuideChevron_Amber.mat`; `Assets/Prefabs/VFX/ZoneMarker.cprefab`, `GuideChevron.cprefab`; `Assets/Scripts/VFX/MissionZoneEffects.cs`, `EscortEffects.cs`, set on the "Sub Level Generator" of `Assets/Scenes/Game/Missions/Capture.scene`, `Escort.scene`, `Liberation.scene` |
| The cannon's explosion | `MechProjectile.SpawnExplosion`, `FitExplosion` and `enemyShot` (`Assets/Scripts/Player/MechProjectile.cs`); the fields are set on `Assets/Prefabs/Player/Projectile Cannon.cprefab`; the enemy's copy: `Assets/Prefabs/VFX/Explosion_VFX_Enemy.cprefab`, `Assets/Materials/Explosion*Mat_Enemy.mat` |
| The explosion (meshes and shaders) | `Assets/Prefabs/VFX/Explosion_VFX.cprefab`; `Assets/ShaderGraphs/ExplosionFire.shadergraph`, `ExplosionRing.shadergraph`; `Assets/Materials/ExplosionFireMat.mat`, `ExplosionCoreMat.mat`, `ExplosionRingMat.mat` |
| Sub-emitters | `ParticleEmitter::subEmitter` and `ParticleSubEmitter` (`Components.h`); when and where the sub-particles are born: `Engine/src/Graphics/Particles/ParticleSubEmit.h` (`Tools/ParticleTests`); who is fed by whom, the order, switching off and on: `ParticleSystem::Update`, `OrderSubEmitters`, `SpawnFromParent` (`ParticleSystem.cpp`) |
| Particles turned the way they travel | `ParticleEmitter::alignToVelocity` (`Components.h`); which way: `ParticleMotion::TravelDirection` (`ParticleMotion.h`; `Tools/ParticleTests`), put into `GpuParticle::misc` by `ParticleSystem::Submit`; the turn, for each camera: `TravelAcrossPicture` and `CornerTurnedToTravel` in `Assets/Shaders/Particle.slang` |
| Soft particles | `ParticleEmitter::softDistance` (`Components.h`), `ParticlePush::soft` (`RenderTypes.h`), `SoftParticleFade` in `Assets/Shaders/Particle.slang`; the copy: `ScenePass` |
| A hit on a shield | `Assets/ShaderGraphs/ShieldHit.shadergraph`; `ShieldHit.Play` (`Assets/Scripts/VFX/ShieldHit.cs`); the dome: `MechProjectileShields.CountAbsorbed` > `MechPlayer.ShowDomeHit` (`MechSetAbilities.cs`) |
| A shot's streak | `Beam.Shoot` (C#), `BeamSystem::Shoot` and `BeamShotLook` (`Engine/src/Graphics/BeamSystem.h`, `Beams/BeamStrip.h`); the Sniper's: `Assets/Scripts/VFX/ShotBeam.cs`, called from `MechProjectile.Launch` |
