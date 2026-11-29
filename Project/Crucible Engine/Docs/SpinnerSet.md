# Spinner set

Three parts that go together: the **Spinner torso**, the **Shield head** and the **Big Ball legs**. Their stats are in `Assets/Scripts/Player/MechLoadout.cs` (the part catalogue). The head and legs abilities are in `Assets/Scripts/Player/MechSetAbilities.cs`.

The **Spinner torso's ability** (the spin) is a teammate's work and is not in this branch. Here the torso is only a part with its stats and no ability, so Ctrl does nothing with it and its HUD pod is hidden. See [SpinnerTorsoMergeNote.md](SpinnerTorsoMergeNote.md).

| Part | Id | HP | Speed | Ability (key) | Duration | Cooldown |
|---|---|---|---|---|---|---|
| Spinner torso | `spinner_torso` | 150 | -4% | none yet (teammate's spin) | - | - |
| Shield head | `shield_head` | 30 | 0 | Dome, 12 m radius (Tab) | 10 s | 10 s |
| Big Ball legs | `big_ball_legs` | 50 | mech default | Speed boost, x1.7 (Space) | 5 s | 4 s |

The head's and legs' cooldowns start only when the ability ends. While the ability runs, its HUD pod is greyed out with no countdown. The countdown and sweep start when it stops. The older parts keep Unity's rule, where the cooldown runs during the effect. This is set per part by `CooldownAfterEffect` in the catalogue.

## Getting it

Enemies don't drop heads or legs yet, so for testing, the main menu's torso carousel offers three sets:

| Set | Carousel slot | Torso | Head | Legs |
|---|---|---|---|---|
| 1. Specialist | 1 Plain (and 4 Moss, a colour copy) | Golem torso | Golem head | Fast legs |
| 2. Spinner torso only | 2 Ember (orange), `Prefabs/Torsos/Torso Ember` | Spinner torso | Golem head | Fast legs |
| 3. Full Spinner set | 3 Teal, `Prefabs/Torsos/Torso Teal` | Spinner torso | Shield head | Big Ball legs |

The carousel has no name labels, so the sets are told apart by colour. Confirm also logs the choice, for example `TorsoSelector: confirmed slot 3 (spinner_torso + shield_head + big_ball_legs, ...)`.

A slot's `TorsoSlot` has **Part Id** (the torso) and, optionally, **Head Part Id** and **Legs Part Id**. Set 3 fills those in. Leave them empty, as sets 1 and 2 do, to keep the mech's own head and legs. Those are the specialist's Golem Head and Fast Legs, from the player's **Start Head** / **Start Legs**.

To test without the menu, set the player's **Start Torso**, **Start Head** and **Start Legs** to the ids above. The head mounted in the player prefab is a Golem Head part; the menu set turns it into the Shield head.

**Placeholders.** The set has no models or icons of its own yet. It uses the golem's torso, head and legs, and the old head and legs ability icons. The design sheet's *1H 2A 1S 1L* slot count (one shoulder) and the head's *Accuracy* stat are not enforced; this port has neither yet.

## Shield head: Dome

The dome has a 12 m radius (the part's ability power) and lasts 10 s. It is centred on the ground under the mech and moves with it. Untick **Shield Dome Follows** to leave it where it was raised, like Gibraltar's.

What it blocks:

- **Blocked:** enemy projectiles that cross its surface, in either direction. They stop on it and do nothing, including the Cannon's shells.
- **Not blocked:**
  - the player's own shots, so the mech can shoot out of it;
  - melee attacks;
  - shots fired by an enemy standing inside it. Ranged golems often walk inside a 12 m dome and can shoot from there.

The blocking is `Assets/Scripts/Combat/MechProjectileShields.cs`. Both `MechProjectile` and `Bolt` check it each step. What you see is **Shield Dome Prefab** (`Prefabs/Player/Shield Dome`):

- **Mesh:** the built-in Sphere.
- **Material:** `Materials/ShieldDome.mat`, a cut-out cyan lattice from `Textures/VFX/ShieldDomeLattice.png`. Thin lines cover about 18% of the surface, so enemies show through.
- **Size:** scaled to the radius.

To make the dome more or less see-through, change the lattice PNG (line width or cell size) and rebuild the `CompiledTextures` target. The player prefab and every scene with a player already point to the dome prefab. Without the prefab the dome still blocks; it just can't be seen.

## Big Ball legs: Speed boost

For 5 s, walking and running speed is multiplied by 1 + power % (power 70, so x1.7). Space no longer jumps with these legs.

## Sounds

Each ability has its own sound slot on the player, empty for now: **Speed Boost Sound** and **Dome Sound**. **Ability Not Ready Sound** and **Ability Ready Sound** work as they do for the other parts.

## Test

```
Tools/EnemyAIQA/Run.ps1 -Probe SpinnerSetProbe -Label SpinnerSet -TimeoutSeconds 170
Tools/EnemyAIQA/Run.ps1 -Probe TorsoSetsMenuProbe -Scene "Game/Main Menu Scene V2" -Label TorsoSets -TimeoutSeconds 90
```

`SpinnerSetProbe` runs in the Zoo with the full set and checks:

- **Loadout:** the equipped parts and the 230 HP total.
- **Big Ball:** the x1.7 boost, that it can't restart while running, and the 4 s cooldown starting at the end.
- **Dome:**
  - its 12 m size;
  - that it follows the mech;
  - that it stops real crossbow-golem bolts.
- **HUD:** each pod is grey while its ability runs and counts down after it ends.
- **Death:** dying ends the dome and the boost.

`PlayerDomeSmokeProbe` works in any scene with the player. For example, `-Scene "Game/Missions/Liberation"` checks that the player has the dome prefab and that the dome goes up and comes down.

`TorsoSetsMenuProbe` opens the real carousel and confirms each of the 4 slots. For each one, it checks the torso, head and legs the menu hands the game, and that the mech starts with them.
