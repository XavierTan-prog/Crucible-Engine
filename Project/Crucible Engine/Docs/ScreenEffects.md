# Screen effects (the player's own)

A red glow round the edges when a player is out of bounds, a flash when they
are hit, drained colour at low health, a fade to black. These are **screen
effects**: they show what is happening to *one player*, on *that player's*
screen only.

| If you want... | Use |
|---|---|
| something only this player sees on their screen | `ScreenEffects` (this page) |
| the look of the level for everyone: fog, colour grading, the scene's vignette | the **Skybox** component in the scene |
| an effect in the world everyone sees: a slash, an explosion | a VFX prefab, played on every machine |
| what the player picked in the options menu | `QualitySettings` |

Screen effects are drawn over the scene and **under the game's UI**, in the
Game view and the built game only (never in the Scene view). They are never
saved in a scene and never sent over the network.

## The calls

```csharp
// A LAYER has a name and stays until you clear it.
ScreenEffects.Set("out of bounds", ScreenEffect.Glow(Color.Red, 0.4f), 0.4f);   // fades in over 0.4 s
ScreenEffects.Clear("out of bounds", 0.6f);                                     // fades out over 0.6 s

// A FLASH has no name: full strength now, fades by itself.
ScreenEffects.Flash(ScreenEffect.Tint(Color.Red, 0.2f), 0.3f);                  // gone in 0.3 s

ScreenEffects.ClearAll();          // everything off at once
int showing = ScreenEffects.ActiveCount;
```

A `ScreenEffect` has these parts. All of them start at "nothing", so set only
the ones you want.

| Field | What it does | Range |
|---|---|---|
| `EdgeColor`, `EdgeGlow` | the edges of the picture blended toward a colour | glow 0..1 (1 = the very edge is that colour) |
| `EdgeSoftness` | how far in from the edges the glow reaches | 0.05..1; 0 = the default, 0.5 |
| `WashColor`, `Wash` | the whole picture blended toward a colour | 0..1 (black at 1 = a black screen) |
| `Desaturate` | colour drained from the picture | 0..1 (1 = grey) |
| `ChromaticAberration` | colour fringes toward the edges | 0..1 |

`ScreenEffect.Glow(color, strength, softness)` and `ScreenEffect.Tint(color,
amount)` start one off; add other parts after:

```csharp
ScreenEffect warning = ScreenEffect.Glow(dangerColor, 0.4f, 0.5f);
warning.Desaturate = 0.3f;
```

Colours are as picked in a colour box. Their alpha is not used: the strength
is `EdgeGlow` or `Wash`.

## The one rule for multiplayer

**Call `ScreenEffects` on the machine of the player it is about.** Every
machine has its own screen effects. A script that runs only on the Host and
calls `ScreenEffects` shows the effect to the *Host's* player, whoever was hit.

There are two ways to be on the right machine.

**1. The player's own script already knows.** A script on the player that
runs **Everywhere** and checks `Entity.IsMine`:

```csharp
public override void OnUpdate(float deltaTime)
{
    if (!Entity.IsMine) return;                 // only for the player on this machine

    bool outside = !arena.Contains(Transform.WorldPosition);
    if (outside && !wasOutside)  ScreenEffects.Set("out of bounds", ScreenEffect.Glow(dangerColor, 0.4f), 0.4f);
    if (!outside && wasOutside)  ScreenEffects.Clear("out of bounds", 0.6f);
    wasOutside = outside;
}
```

Use this for anything the owner's machine can work out from what it already
has: its position, its synced health, its own input.

**2. The Host decided it.** Damage is the Host's decision, so the Host tells
the player who was hit, and that player's machine shows the flash:

```csharp
const ushort HitFlash = 7;

// On the Host, where the damage is applied:
Network.SendEvent(HitFlash, new NetWriter().WriteFloat(damage), Entity, Entity.Owner);   // to the owner only

// In a script on the player that runs Everywhere:
public override void OnNetworkEvent(ushort kind, NetReader data)
{
    float damage = data.ReadFloat();
    if (kind != HitFlash || !data.Ok) return;
    ScreenEffects.Flash(ScreenEffect.Tint(hitColor, 0.2f), 0.3f);
}
```

Both work unchanged in a single-player game: offline, `Entity.IsMine` is true
for the player and events arrive on this machine.

If a health value is already synced to every machine (a network variable),
way 1 is simpler for a *lasting* effect like low health: the owner's script
reads its own health each frame. Use way 2 for *moments* (a hit).

## Patterns

**A state that goes on and off** (out of bounds, low health, stunned): one
layer, `Set` when it starts, `Clear` when it ends. Give both a fade time; a
layer that pops on is harsh.

**A layer that moves** (a pulse, strength that follows health): call `Set`
with the same name **every frame** with the new values. That is cheap, and
the fade-in carries on; it does not start again.

```csharp
float pulse = 0.5f + 0.5f * (float)Math.Sin(Time.ElapsedTime * 6.28f);
ScreenEffects.Set("out of bounds", ScreenEffect.Glow(dangerColor, 0.35f + 0.15f * pulse), 0.4f);
```

**A moment** (a hit, a pickup, a flash-bang): `Flash`. Nothing to clear.

**A fade to black**: `Set("fade", ScreenEffect.Tint(Color.Black, 1f), 1f)`,
later `Clear("fade", 1f)`.

**Several at once**: different names pile up. "low health" and "out of
bounds" both show, stronger together, and neither script needs to know about
the other. The same name replaces.

## Rules of thumb

- **One name per use, and the script that sets a layer clears it**, in
  `OnDestroy` too. The engine removes everything when Play stops and whenever
  a scene loads, so a forgotten layer cannot outlive the level, but it will
  stay on until then.
- A fade that should span a scene load has to be set again in the new scene.
- **Start low.** Edge glow 0.3 to 0.5 with softness 0.4 to 0.6 reads as a
  warning without hiding the fight. A hit wash above 0.3 hides the screen.
- **Keep flashes short and rare**: 0.15 to 0.4 seconds, and not several a
  second. Fast full-screen flashing is a photosensitivity risk. If hits can
  come quickly, limit how often you flash (as `hurtVfxInterval` does for the
  hurt particles).
- Up to 16 layers and 16 flashes at once. `Set` returns false for a 17th
  name; a 17th flash replaces the faintest.
- Fringing from a screen effect is not shown to a player who turned colour
  fringing off in the options. The edge glow and the wash always show.

## Trying values out

`Assets/Scripts/TestScripts/ScreenEffectsTest.cs`: put it on any entity,
press Play, click the Game view and use keys 1 to 5 (0 clears). Every number
it uses is in the Inspector and can be changed **while playing**. Copy the
values you settle on into your own script: changes made during Play are
undone at Stop.

## Where the code is

- C#: `ManagedScripts/Runtime/ScreenEffects.cs`
- Engine: `Engine/src/Graphics/ScreenEffects.h` (how layers combine),
  `Assets/Shaders/Post.slang` (`tonemapFrag`: the shape of the edge glow)
- Tests: `Tools/ScreenEffectsTests`
