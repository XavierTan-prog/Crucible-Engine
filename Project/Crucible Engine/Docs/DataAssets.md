# Data assets (ScriptableObject)

Numbers that designers tune (weapon stats, enemy stats, balance) live in **data assets**:
`.asset` files under `Assets/Data`, edited in the Editor, not written in C#. Behaviour stays in
C# scripts. This is Unity's ScriptableObject, ported.

## Using one

| I want to... | Do this |
|---|---|
| Edit a weapon, part or enemy | Double-click its `.asset` in the Asset Browser. The **Data Asset** window opens; change values, then **Save**. |
| Make a new one | Asset Browser, right-click > **Create Data Asset** > pick the class. Type a name. |
| Point a script at one | Give the script a public field of that class (`public PartData weapon;`). In the Inspector, pick from the list or drag the `.asset` onto it. |
| Load one in code | `ScriptableObject.Load<PartData>("Data/Parts/Cannon.asset")`, or `ScriptableObject.LoadAll<PartData>()` for every file of a class. |
| Make a new kind | A C# class in `Assets/Scripts` deriving from `ScriptableObject`, with public fields. After the scripts compile it appears in Create Data Asset. |

Fields follow the same rules as an EntityScript's Inspector fields: bool, int, float, double,
string, `Prefab`, `AudioClip`, `Texture`, `Font`, `Material`, `Model`, `StateGraph` (with an Open button), **enums** (shown as a
drop-down), other data assets, `Vector2` / `Vector3` / `Color`, **arrays** of any of these, and
**`[Serializable]` classes and structs** (a group of fields; arrays of them too). Entity and
component references can't be saved in a data asset (there is no scene). A field missing from the
file keeps its C# initializer value.

### Lists and groups (scripts and data assets alike)

```csharp
[Serializable]                       // needed: marks the class as a group of saved fields
public class PatternStep
{
    public StepKind Kind;            // enums, numbers, strings, references...
    public float Seconds = 0.5f;     // initializers are the defaults for new items
    public int[] Counts;             // lists inside groups work too
    public Vector3 Offset;
}

public PatternStep[] Steps;          // a list of groups: "Steps (3)  [+]" in the Inspector
public float[] Speeds;               // a list of numbers
public PartData[] Loot;              // a list of data assets
```

- **Use arrays** (`T[]`); `List<T>` is not saved. Lists of lists are not supported (put the inner
  list in a group).
- **The Inspector:** a list folds open; **+** adds an item (a copy of the last one; for an empty
  list, the group's C# defaults), **x** removes one, the arrows reorder. A group folds open to show
  its fields; an item's header shows its first text field ("Shoot", "Wait"...) when it has one.
- **Saved files** only gain the items of fields that have them, so existing scenes don't change.

## Rules

- **One shared object per file.** Every field and every `Load` of the same file gets the same
  object. Treat it as read-only at runtime; keep live state (ammo, cooldowns) on the script that
  uses it. Need a changed copy (loot rolls)? `part.Copy()`.
- **Changes during Play don't stick.** The engine reloads data assets when Play starts and
  stops, so a script changing one only affects that session. Edits saved in the Data Asset window
  apply from the next Play.
- **Lookups that cache** (a dictionary of parts by id) should rebuild when
  `ScriptableObject.Generation` changes, as `PartData.Find` does.
- **They live in `Assets/Data`.** It is the `.asset` type's folder, as `Scenes` is for scenes:
  Create Data Asset makes new ones there (or in the `Data/...` subfolder you have open), imports
  go there, and the Asset Browser won't move one outside it. Subfolders inside it are fine.
- **Packaging:** Cook (File > Cook Resources, and the first step of Package Game) copies every
  `.asset` and its `.meta` from `Assets` into `Resources`, keeping the folders. A packaged game
  reads only `Resources`. The cooked copies are git-ignored; only `Assets/Data` is committed.

## What lives where

| Asset | Folder | Class | Holds |
|---|---|---|---|
| Parts (all 31: weapons, heads, torsos, legs) | `Data/Parts` | `PartData` | Stats, icon, pickup prefab, mechanic slots, ability. |
| Weapon mechanics | `Data/Mechanics` | `HookMechanic`, `SalvoMechanic`, ... | The numbers for what a weapon does beyond its stats and its Bullet (pull speed, chain range). |
| Enemy types | `Data/Enemies` | `EnemyData` | Health, senses, walking speed, ranges, attack pace and timing, weapon (a `PartData`) and multipliers, drops, spawn cost. |
| Balance | `Data/Game Balance.asset` | `GameBalance` | `PlayerHealthMultiplier`. |
| Weapon rarity | `Data/Weapon Rarity.asset` | `WeaponRarity` | Each rarity's name, colour, damage and health range, glow, and odds over a mission. |

### Weapons: composition

A part has two mechanic slots (`Mechanic`, `ExtraMechanic`). Each points at a mechanic asset, a
C# class with its own numbers and behaviour (`Assets/Scripts/Weapons/Mechanics.cs`). The hook
part points at `Hook.asset`. A weapon that also heals would put `Lifesteal.asset` in the second
slot; no new code. New behaviour = a new mechanic class plus one asset of it.

A ranged weapon's shot itself is its `Bullet` (below): how fast and how big, how many bullets, in
what layout, piercing, spin. Mechanics only add what the Bullet doesn't cover:
- how much ammo an attack uses (the Salvo: every loaded round);
- what a hit sets off (the Hook's pull);
- special attacks, melee follow-ups, lifesteal, shields.

The player and enemies both fire through `WeaponShots.Fire` and talk to mechanics through
`IWeaponUser`, so neither references the other. Enemies can't use mechanics that need a mech
body (hook pull, shield, rock sweep, punch combo); those weapons are refused for enemies.

### Weapon rarity

A part that drops rolls a **rarity** (`Assets/Scripts/Parts/WeaponRarity.cs`). It decides the range a weapon's Damage and Splash Damage, or a head's, torso's or legs' Health, are rolled in, as multiples of the part's own numbers. Damage and health have separate ranges, the same by default. The other stats keep the ordinary ±10% roll.

| Rarity | Damage, Health | Blaster (35 damage) | Cannon (200 damage) | Golem Head (50 health) | Level 1 (minute 0) | Level 4 (5) | Level 7 (10) | Level 8 (12) |
|---|---|---|---|---|---|---|---|---|
| Normal | ×0.9 to 1.1 | 31 to 39 | 180 to 220 | 45 to 55 | 90% | 63% | 26% | 15% |
| Rare | ×1.1 to 1.5 | 39 to 53 | 220 to 300 | 55 to 75 | 10% | 32% | 50% | 55% |
| Epic | ×1.5 to 2.2 | 53 to 77 | 300 to 440 | 75 to 110 | never | 5% | 24% | 30% |

- **Editing:** open **Weapon Rarity** in the Data Asset window. **From Level** is the enemy level a rarity starts to drop at. **Start Weight** is how likely it is there, and **Late Weight** how likely from **Late Level** on, both against the other rarities' weights. A new rarity is one more row, lowest first.
- **The level** is the [difficulty clock's](LevelManager.md#scaling-with-time), at the moment the part appears. A scene without a level manager drops at level 1. The Zoo's drop pad uses its own **Rarity Level** (8), so epics turn up there.
- **What has one:** any part with damage or health. The Shield has neither, so it has no rarity until it is given some **Health**. The mech's starting parts and the weapons enemies fight with are the authored ones, and count as Normal.
- **What can drop:** a part needs a **Pickup** prefab. Only these have one so far: Blaster, Cannon, Crystal Mace, Crystal Sword, Sniper, Throwing Axe, Golem Head, Shield Head, Big Ball Legs and Fast Legs. No torso does.
- **The glow:** a part lying in the world has a shaft of light and a light on the ground in its rarity's colour (`Assets/Scripts/Parts/DropGlow.cs`). It goes when the part is equipped. The asset's **Glow** field is the prefab (`Prefabs/VFX/Drop Glow`): change its height, width or light there. Each rarity's own **Glow** is how strong it is: 0.35, 1 and 1.6 by default, 0 for none.
- **On screen:** the label over the part and the swap card show the name in the rarity's colour and a Rarity line above the stats.
- **In code:** `part.Rarity` is what a dropped copy rolled (null on an asset), `WeaponRarity.Of(part)` counts an authored part as Normal. A dropped weapon's `MechPart.Def` is its own copy, kept through swaps, so anything else rolled per weapon can live there too.
- An enemy's **Rare Drops** list is separate: it decides which item drops, not its rarity.

Tested by `WeaponRarityProbe`.

### Enemies

The enemy prefab's `Enemy` script has one `Data` field naming its `EnemyData`. The stats are
copied in when it spawns, and the matching fields are no longer shown on the prefab: edit the
asset. The prefab keeps what is about the model and its habits: health bar height, hit flash,
ragdoll, telegraph, the state graph, strafe and retreat, elite and spinner settings.

The asset is laid out in tabs: **Body** (health, senses), **Movement** (speed, and where it fights
from), **Weapon**, **Moves**, **Phases**, **Drops** and **Preview**.

- **Weapon:** every enemy carries a weapon and drops it. Damage and shot range come from the
  weapon's `PartData`, times the enemy's **Damage Multiplier** (1 = the weapon's own numbers).
  **Unarmed Damage** shows only while Weapon is empty. It is a stopgap for the test golems that
  have no weapon yet, and goes unused once they get one.
- **Drops:** two lists of rows, each row an item with its own % chance. An enemy drops one item
  at most, elites included.
  - **Drops:** every row rolls on its own; if several succeed, one of them is picked at random.
    A row with no item means the enemy's weapon pickup. An elite's worn weapon, head and legs
    roll alongside these rows.
  - **Rare Drops:** rolled first. If any of them succeeds, one of those drops and nothing else does.
  - Tests can force every usual row's chance with `enemy.dropChancePercent` (100 = always,
    0 = never; below 0 = each row's own).
- **Spawn cost:** waves read `EnemyData.SpawnCost` (`EnemyTable.cs` is gone).
- **Target:** the enemy chooses its own target. Other systems only *suggest* one
  (`enemy.SuggestTarget(target, this)`; `null` withdraws it). Without a suggestion it goes for the
  nearest player.

### Enemy moves (what enemies and bosses can do)

An enemy's **Moves** list (`EnemyData.Moves`, `Assets/Scripts/Enemy/EnemyMoves.cs`) is what it can
do. Each move says:

- **Reach and recharge** (what the move physically can do; WHEN it is used is the Behaviour
  graph's, below):
  - **Cooldown:** the move's own, an extra wait on top of the weapon's pace (below).
  - **Min / Max Range:** Max Range 0 means the enemy's Attack Range.
  - **Facing Angle:** degrees either side of straight ahead it can start from.
  - Weight and Use While Moving used to be here: they are now on the graph's Use Move node.
- **Timing:** **Duration** (wind-up plus follow-through) and **Release At** (when in it the hit
  lands or the shot leaves).
- **Damage:** the move's own **Damage Multiplier**. A hit does the weapon's Damage x the enemy's
  Damage Multiplier x this, so one weapon can have a light move (1) and a heavy move (2).
- **What** it does: its **Attack**, picked from a dropdown. Today that is **Weapon Attack**, the
  enemy's own weapon, used the way its ticks say:
  - **Melee:** swing it. Shows the hit box: Reach, Width, Height, Vertical Reach and Contact
    Seconds.
  - **Ranged:** fire its shot. Shows:
    - **Projectile:** what the shot looks like.
    - **Bullet:** empty = the weapon's own Bullet; set one to fire a pattern, homing shot, lob
      and so on.
    - **Projectile Speed Multiplier**, **Aim Spread** and **Ground Target Splash**.
  - Tick the weapon's own kind: Melee for a sword or mace, Ranged for a crossbow or cannon. Tick
    both for a move that does both (a slash that also throws a shot); its reach is then the swing's
    box. With neither ticked, the move is never used.
  - **The weapon sets the pace, as it does for the player** (its `MechWeapon`: **Fire Rate**,
    **Magazine**, **Reload**). Nothing about it is set per enemy:
    - **A magazine of more than one** (Minigun: 50 rounds, 10 a second): one use keeps firing
      until the magazine is empty, aimed again each shot while the enemy turns to follow. Then it
      reloads (Minigun: 2 s) and can't fire until it is done.
    - **One round** (Crossbow, Cannon, Sniper): one shot per use, then the reload.
    - **No magazine** (Blaster, Throwing Axe): one shot per use, at most its Fire Rate.
    - **Melee:** a swing at most every 1 / Fire Rate (Sword 0.7 a second: 1.4 s).
    - The move waits for whichever is later: its own Cooldown or the weapon. Enemies never run out
      of reserve ammo. Out of a fight, a part-empty magazine reloads.
    - A move with its own **Bullet** fires it with a copy of the weapon (its Fire Rate, Magazine
      and Reload).
    - The preview does the same, with a blue reload bar under the health bar.

The other types (`Assets/Scripts/Enemy/EnemyAbilities.cs`). Their hits use the same damage: the
weapon's Damage × the enemy's Damage Multiplier × the move's (or Unarmed Damage while it has no
weapon).

| Type | What it does | Its warning |
|---|---|---|
| **Charge** | Winds up, then dashes along a lane (Speed × Dash Seconds) and hits what it runs into once, with a knockback; then stands for Recovery Seconds. **Spin** spins its body (the Spinner). Release At is when it dashes. | the lane |
| **Ground Slam** | A circle of damage, **Radius**, round itself or (**At Target**) at the target's feet as the wind-up began. Optional knockback and Effect. | the circle |
| **Leap** | Jumps to **Stop Short** metres before the target in **Air Seconds**, and lands with a slam of **Landing Radius**. | the landing circle |
| **Teleport** | Appears **Behind**, **Beside** or **In Front Of** the target, or **Away From** it, at **Distance**, facing it. It tries nearby spots if that one can't be stood on. Leave and arrive effects. | none |
| **Summon** | Calls **Count** enemies (a prefab) round itself at **Radius**, never more than **Max Alive** of them at once. It doesn't use the move while that many are alive. | none |
| **Shield** | Takes no damage for **Seconds**; or, with **Front Only**, only from within **Front Angle** of where it faces. Effect shown while up. | none |
| **Combo** | **Steps** played back to back (swing, swing, slam), each aimed at the target again. Each step has its own Attack, Duration, Release At and Damage Multiplier. The move's When decides when the combo can start (its first step's reach); its Damage Multiplier scales every step. | each step's |

A move with no warning (Teleport, Summon, Shield) can be used anywhere within its Min/Max Range.

**The Spinner** is a Charge move now. `Spinner Wind-up Test` has one, Spin Charge, with the numbers
its prefab had: 12 m/s for 0.75 s, a 0.9 s wind-up, a 3.5 s cooldown and 18 damage (its Unarmed
Damage). Any enemy can charge; the Spinner prefab's own fields are only used when its EnemyData
has no moves. Its AI is unchanged.

**The Elite** needed nothing. Its random loadout picks which weapon it holds, and its Weapon
Attack moves use whatever it holds. Its alternative weapon's projectile and shot speed still win
over a move's.

Which move it uses, and when, is its Behaviour graph's (next section). A move is played with its
warning lane, then its hit or shot at the release moment.

Every existing enemy has one move that is exactly its old attack. `Enemy.SetMoves(...)` swaps the
list at runtime (scripts and tests).

**Adding a new attack type**: write one `[Serializable]` class deriving from `EnemyAttack`. Its
public fields show in the Inspector. It then appears in every move's Attack dropdown, for every
enemy and boss, with no other change. What it can override:
- **`Shape`:** where it reaches, a melee box or a shot, and its warning: a lane, a circle, or none.
- **`Release`:** what happens at the release moment.
- **`Usable`:** whether it can be used right now.
- **`Begin`:** checks and reservations as it starts (return false for "not now").
- **`Tick`:** return true to keep going after the release, like a dash or a leap.
- **`End`:** tidy up.
- **`PreviewShape`, `PreviewWindup` and `PreviewRelease`:** what the preview shows, drawn with
  the `AttackPreview` calls (HitBox, Fire, Circle, Dash, Leap, Teleport, Spawn, Bubble). Attack objects live in a shared asset, so keep no per-enemy state in them.
Base a new type on the weapon too (its damage, `enemy.EquippedWeapon`), so every enemy keeps
attacking with the weapon it drops.

Tests:
- `Tools/EnemyAIQA/EnemyMovesProbe.cs` covers:
  - the conversion (Melee or Ranged ticked to match the weapon, projectiles and drops moved);
  - the weighted pick and the drop roll;
  - a live golem picking by range, cooldown and facing, with each move's damage scaled from
    its sword;
  - an attack type defined only in the probe.
- The EnemyAI, Playtest, DataAssets and Spinner probes pass unchanged.

### The Behaviour graph: which move, when

The asset says **what** each move is; the enemy's **Behaviour** decides **when** it is used.
Behaviour is the first field of the Moves tab: a `.stategraph` (**Open** shows it in the State
Graph window). Empty = the prefab's own StateGraphAgent graph. The standard enemies name the
graph their prefab already had, so nothing changed for them.

Nodes (Add Node > Lithomachia/Enemy, `Assets/Scripts/AI/EnemyMoveNodes.cs`):

- **Use Any Move:** the usual attack. Walks into range, waits until one of its moves can be used
  (range, facing, cooldown, its weapon's pace), takes any of those (all equally likely), and
  succeeds once it has played out. It is the old Request Weapon Attack + Wait For Weapon Attack
  in one node; `Telegraphed Weapon Attack.behaviorgraph` (used by every standard enemy) uses it.
  **While Moving:** start one as soon as it can, even before it is in position.
- **Use Move:** one move by name, from a dropdown of the moves of the enemies whose Behaviour is
  this graph (every enemy's, for a graph none of them names yet, such as a shared subgraph).
  - **If Ready Only:** fail at once when it isn't ready, so a Try In Order goes on to the next
    child (`Try In Order [Use Move "Slam" (If Ready Only), Use Any Move]`).
  - **Give Up After:** seconds; fail if it still couldn't start it (0 = keep trying).
  - **While Moving:** start it as soon as it can, even while still walking into position (a
    ranged poke while closing in). Off, it waits until the enemy is in position at its Attack
    Range, the way every enemy always attacked.
  - **Weight:** only used under a Pick Move.
- **Pick Move:** its children are Use Move nodes. Walks into range, waits until one of their
  moves can be used, picks one of those by the children's **Weight** (2 = twice as often as 1;
  a child with While Moving can be picked before it is in position) and plays it. A boss state
  is usually one Pick Move with that state's moves under it.
- **Guard Ally:** stands between a ranged ally and the player instead of closing in
  (`Assets/Scripts/Enemy/EnemyGuard.cs`). It takes the nearest ranged ally within **Search
  Radius** that no other golem guards (and keeps it up to 1.5x that), walks to the spot
  **Distance** metres in front of it on the line to the player (never past halfway, never inside
  it), and faces the player there. Its children are Use Move nodes, used from that spot as Pick
  Move would (a shield, a bash when the player comes into reach). It keeps running while it has an
  ally and fails when it has none. Its own side's shots pass through a golem while it guards; the
  player's still hit it.

Conditions for arrows (Conditions/Enemy):

- **Move Ready** (a move by name; **In Reach**: and it could hit from where it stands).
- **Health Below** %, **In Phase** (by name; First = before any Phases row).
- **Reloading**, **Magazine Below** % (a weapon with no magazine counts as full).
- **Ally To Guard** (**Search Radius**): a ranged ally nobody else guards is near (what Guard Ally
  needs).
- Every one has **Not**: it passes when the check is false ("no ally to guard", "not reloading").
  The engine's **Target Within** / **Target Beyond** (Conditions/Distance) go with them.

For example, a boss graph with states "Fight" and "Enraged" and an arrow In Phase "Enraged" (or
Health Below 50) between them, each state running its own Pick Move of that phase's moves. Tested by
`Tools/EnemyAIQA/EnemyGraphMovesProbe.cs` (its `QA Moves.stategraph`).

**Example: the Shield Bearer** (`Data/Enemies/Golem Shield Bearer.asset`, a Mace golem with its
own prefab and `StateGraphs/Golem Shield Bearer.stategraph`). Moves: **Shield Bash** (the mace
swing) and **Raise Shield** (Shield, Front Only 75 degrees, 4 s). Its graph:

- **Fight** (entry): Detect Player, then Pick Move [Shield Bash x2, Raise Shield (While Moving)];
  wander until it detects someone.
- **Guard:** Guard Ally (Search Radius 15, Distance 2) [Raise Shield (While Moving), Shield Bash].
- Arrows: Guard to Fight on Ally To Guard (Not), or Target Within 2.5 (the player got past it, so
  it brawls); Fight to Guard on Ally To Guard and Target Beyond 5.

It stands about 2.7 m in front of a crossbow (the two bodies need that much room), shield to the
player; the crossbow keeps shooting through it. A second bearer finds that crossbow taken and
fights. Tested by `Tools/EnemyAIQA/ShieldBearerProbe.cs`.

### Boss phases

An enemy's **Phases** (`EnemyData.Phases`, `Assets/Scripts/Enemy/EnemyPhases.cs`) change how it
fights as its health falls. Each row of Phases starts when its health falls to **Starts At Health
Percent** or below, and then:

> A two-phase boss needs one row: the first phase runs from full health, and a row at 50 takes
> over from half health. A row at 100 would take over at the first hit.

- **Which moves:** all its moves are on the Moves tab; which ones a phase uses is its Behaviour
  graph's (an In Phase arrow to a state with that phase's Pick Move). Phases no longer have their
  own move lists.
- **Speed Multiplier** and **Damage Multiplier:** scale its walk speed (from the Movement tab) and
  every hit. Each phase's numbers are its own; they don't stack with the phase before.
- **Transition:**
  - **Pause Seconds:** it stands still, its brain off (a roar). **Shielded During Pause** makes it
    take no damage meanwhile.
  - **Effect** and **Sound:** spawned and played on it as the phase starts.
  - **Opening:** steps (like a combo's) played as its next attack once the pause is over, whatever
    the range or cooldowns. For example, a roar and then a slam.

Phases only go forward: healing does not take a boss back. A hit past several thresholds goes
straight to the deepest phase. Scripts and tests can jump with `enemy.EnterPhase(index)`, where 1 is
the first row of Phases. `CurrentPhase`, `CurrentPhaseName` and `InPhaseTransition` tell where it is.

### The enemy preview

Double-click an enemy asset: the Data Asset window plays it (`Assets/Scripts/Enemy/EnemyPreview.cs`).
The player moves in front of the enemy (by default in and out, swaying side to side), and the enemy
uses its moves by the game's own rules: range, facing and cooldown. It has no graph, so it uses
any move it can (as Use Any Move does). How the player moves is set in the **preview settings**
column (see below), and so is the **move tester**:

- **Test Move:** Any move, or one of its moves: then only that one is used.
- **Use Now:** plays the Test Move (or a random one) straight away, whatever its range and
  cooldown.

- **Each move has a colour:** rings on the ground at its Min and Max Range, and a ball above the
  enemy while it plays. A move with no Max Range uses the Movement tab's **Attack Range**. Detect
  and Lose Radius are not drawn.
- **The columns:** preview settings, the preview and the fields. Drag the bars between them to give
  any of them more room.
- **The wind-up** shows its warning: the hit box for a swing, or a line to the aim point for a shot.
- **The release:** swings flash their box; shots fire the real Bullet (pattern, homing, lob…).
  Hits flash on the player.
- **The bar above the enemy** is its health in its phase's colour, with a mark at each phase's
  threshold.

The **Preview** tab sets what it shows. These fields are only used by the preview:
- **Preview Health Percent:** the health it shows, so you can see any phase.
- **Preview Health Runs Down:** health runs down and starts again, playing every phase change.
- **Preview Farthest:** the farthest the player goes from the enemy.

The models are the Bullet preview's (`Data/Bullets/Preview Stage.asset`). The enemy stays where it
is, so a charge, a leap or a teleport moves a ghost of it instead. What each type shows:
- **Charge** and **Leap:** a ghost dashes or jumps along the path.
- **Slam:** its circle flashes.
- **Teleport:** a flash where it would appear.
- **Summon:** markers where its enemies would appear.
- **Shield:** a bubble.
- **Combo:** each step in turn.
- **A phase's Opening:** plays after its pause.

A new attack type with no preview code of its own shows its shape's warning, and a pulse at the release.

`Tools/EnemyAIQA/EnemyAbilitiesProbe.cs` tests each type on a live golem:
- the combo's order and per-step damage, a slam at the target and one that is not used;
- the charge, the leap's landing, a teleport behind the player facing them;
- the summon cap, the shield (all round and front only), and a phase's opening from 8 m.

It also loads a combo saved inside a phase (nine levels deep), and runs a preview of a boss with
every type.

`Tools/EnemyAIQA/EnemyPhasesProbe.cs` tests phases on a live golem:
- new moves, speed and damage;
- the shielded pause;
- skipping to the deepest phase, and never going back.

It also runs the preview's simulation without the Editor, for two golems and a boss made in code.

### Bullets (Assets/Data/Bullets)

A weapon part's `Bullet` field names a **Bullet** asset (`Assets/Scripts/Bullets/Bullet.cs`): one
asset that says everything about what the weapon shoots, BulletPro-style. Empty = the part's
ordinary straight shot.

**The main bullet.** Its settings are shown directly, the simple ones first:

- **Look:** Visual prefab (empty = the weapon's projectile), Preview Model, Size (the hit radius),
  Tint, Spin.
- **Flight:** Speed, Lifetime, Range (0 = the weapon's), Gravity.
- **Volley:** how many bullets leave at once (Count) and how:
  - Layout: Spread, Ring, Line or a Random cone;
  - Aim: at the target or straight ahead;
  - Speed Step, and angle / speed jitter.
- **Damage:** Damage Multiplier (x the part's Damage), Piercing, and Rehit Seconds: a piercing
  bullet hits the same target again after that long.

**Modules**, each with an on/off box and a tab (green while on):

- **Movement:** Speed, Turn and Size over its life, as curves.
  - Reverse makes it go out, stop and come back.
  - A Cosine turn curve weaves it left and right.
  - Return To Shooter: once its speed goes below zero it flies back to whoever fired it and is
    caught there (a boomerang).
- **Homing:** how much it faces the target as it spawns, homing speed, a delay, and a curve.
- **Events:** On Fire / On Hit / On Expire / Every N seconds, each doing one of:
  - Play Sound;
  - Spawn Effect;
  - Splash (the weapon's own Splash Damage within its Splash Radius, set off here);
  - Fire Child.
- **Pattern:** how the weapon fires it over time, as steps:
  - Fire, Fire Child, Wait;
  - Turn (at once or over some seconds);
  - Aim At Target / Forward / Random;
  - Repeat ... End Repeat;
  - Play Sound.

  Without a pattern, an attack is one volley. A pattern follows its shooter as it moves.

**Children** are more bullets kept in the same asset, each with a Name and all the same settings.
Events and pattern steps pick them from a dropdown:
- a shell that bursts into shards;
- a bullet that sheds sparks;
- a pattern that alternates two bullets.

Bullets that fire bullets stop 4 deep.

**Preview:** double-click a Bullet asset. The window shows the player facing an enemy, firing it on
a loop with trails, and it updates as you edit (before saving):
- hits flash;
- splashes show their radius;
- children and boomerangs play out.

Drag to turn the view and scroll to zoom; Pause, Restart and Speed are under it. The stage itself is
`Data/Bullets/Preview Stage.asset` (class `BulletPreviewStage`, optional): the figures' models, the
distance, or the enemy firing at the player.

### Preview settings: how the target moves

Both previews have a **preview settings** column left of the view. It sets how the figure being
shot at moves: the enemy in the Bullet preview (or the player, with Enemy Shoots), the player in
the enemy preview. These settings are not saved in the asset. They last until the Editor closes,
and Restart and other assets keep them. (`Assets/Scripts/Bullets/PreviewMotion.cs`)

- **Motion:**
  - **Stand Still**.
  - **Strafe Left and Right** (the Bullet preview's default).
  - **Strafe Figure Eight**: side to side and in and out, an ∞ shape.
  - **Front and Back**.
  - **Circle Round**: round the shooter at the same distance.
  - **Walk Towards**: walks in and stops close.
  - **Back Off**: walks away and stops far off.
  - **Wander**: in and out, swaying (the enemy preview's default).
- **Speed:** metres per second.
- **Width:** metres it moves either way. 0 = automatic (5 m in the Bullet preview; in the enemy
  preview, half the space between close and Preview Farthest).
- **Reset Position:** puts it back where it started. It stands still for 0.8 s, then moves again.
  Picking another motion does the same.

Any preview can add its own settings with `Preview.Choice`, `Preview.Number` and `Preview.Button`
(engine: `ManagedScripts/Runtime/Preview.cs`). A new motion is a name in `PreviewMotion.Names`
and a case in `PreviewMotion.Place`.

**Real weapons.** Every ranged weapon fires a Bullet asset in `Assets/Data/Bullets/Weapons`.
- **The part** decides the numbers players see, which pickups roll: Damage (per bullet), Splash
  Damage and Radius, fire rate, ammo, magazine, reload and range.
- **The Bullet** decides everything about the shot: speed, size, piercing, spin, how many bullets,
  the layout, the pattern, homing and events.

The part has no Projectile Speed, Projectile Size or Piercing any more, and the projectile prefab no
spin. A weapon without a Bullet fires `Bullet.Default` (a plain 25 m/s bullet). The swap card shows
the per-bullet damage times the bullets an attack fires (the shotgun: "25 x 6").

- **Started as exactly their classic shot:** Blaster, Cannon, Crossbow Arm (small crossbow), Fishing
  Line, Metal Blades, Minigun, Sniper (large crossbow), Throwing Axe and Hook. Each uses the part's
  speed and size and one bullet. The Hook keeps its Hook mechanic, whose pull runs when the bullet
  touches something.
- **Shotgun:** 6 pellets in a random 16 degree cone. The part's Damage is per pellet now (25; it
  was 150 split six ways), and it has no Shotgun mechanic.
- **Katyusha:** one rocket per loaded round, 0.08 s apart. The pattern's Repeat has Times From
  Ammo, so a rolled 9-round magazine fires 9. Each rocket launches 60 degrees up (Up Angle), with
  some random spread, then homes in on the target after 0.3 s. Its Salvo mechanic makes an attack
  use every loaded round.
- **Mortar:** Lob To Target, an arc that lands on the aim point (40 m/s across the ground, gravity
  25, the old arc's numbers). It has no Arc mechanic.

The Sniper's piercing and the axe's 720 degree/s spin are in their Bullets.

The player's Throwing Axe still throws its boomerang (MechAxeBoomerang); enemies throwing axes fire
its Bullet. The enemy Cannon's committed ground shot works on the Bullet path too.

`Tools/EnemyAIQA/WeaponMigrationProbe.cs` fires each weapon the old way and through its Bullet and
compares the results:
- hits, damage, splash, timing, the range limit and the ground shot;
- the shotgun's total;
- the rockets all landing, after rising first;
- the mortar landing at the same moment;
- the hook's pull.

**Pooling.** Projectiles are reused instead of spawned and destroyed for every shot
(`Assets/Scripts/Bullets/ProjectilePool.cs`):
- a finished projectile is switched off and kept, up to 256 per prefab;
- the next shot of that prefab switches one back on.

A new projectile costs about 0.27 ms plus its script starting up the next frame; a reused one about
0.03 ms (Debug build). This covers weapon shots, Bullet volleys and child bullets. Nothing changes for
how they fly or hit (`ProjectilePoolProbe`; the migration probe passes with projectiles reused
across every weapon). A scene change destroys the idle copies, and the pool simply makes new ones.

The examples are Spiral, Triple Burst, Ring Waves, Cluster Shell, Homing Pair, Weaver and Sparkler.
The Zoo's test weapons are Pattern Axe (a boomerang) and Pattern Cannon (pickups in the Zoo only,
assets in `Assets/Data/Zoo`). Both are checked by `Tools/EnemyAIQA/BulletPatternProbe.cs` and
`ZooPatternWeaponsProbe.cs`.

### Scenes keep copies

Scenes store full copies of the prefabs placed in them, and the game build doesn't re-sync them.
An enemy placed in a scene has its own `Data` field; if you add one, set its Data too.
