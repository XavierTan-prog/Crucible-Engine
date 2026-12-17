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
string, `Prefab`, `AudioClip`, `Texture`, `Font`, `Material`, `Model`, **enums** (shown as a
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
| Weapon mechanics | `Data/Mechanics` | `ShotgunMechanic`, `HookMechanic`, ... | The numbers for what a weapon does beyond its stats (pellets, pull speed, chain range). |
| Enemy types | `Data/Enemies` | `EnemyData` | Health, senses, walking speed, ranges, attack pace and timing, weapon (a `PartData`) and multipliers, drops, spawn cost. |
| Balance | `Data/Game Balance.asset` | `GameBalance` | `PlayerHealthMultiplier`. |

### Weapons: composition

A part has two mechanic slots (`Mechanic`, `ExtraMechanic`). Each points at a mechanic asset, a
C# class with its own numbers and behaviour (`Assets/Scripts/Weapons/Mechanics.cs`). A shotgun
part points at `Shotgun.asset`. A shotgun that also heals would put `Lifesteal.asset` in the
second slot; no new code. New behaviour = a new mechanic class plus one asset of it.

The player and enemies both fire through `WeaponShots.Fire` and talk to mechanics through
`IWeaponUser`, so neither references the other. Enemies can't use mechanics that need a mech
body (hook pull, shield, rock sweep, punch combo); those weapons are refused for enemies.

### Enemies

The enemy prefab's `Enemy` script has one `Data` field naming its `EnemyData`. The stats are
copied in when it spawns, and the matching fields are no longer shown on the prefab: edit the
asset. The prefab keeps what is about the model and its habits: health bar height, hit flash,
ragdoll, telegraph, the state graph, strafe and retreat, elite and spinner settings.

- **Weapon:** damage, shot range and projectile come from the weapon's `PartData`, times the
  `EnemyData` multipliers (1 = the weapon's own numbers).
- **Pace:** how often it attacks is the enemy's own (`AttackCooldown`), not the weapon's fire
  rate: its wind-up (`FireDuration`) has to fit inside it.
- **Drops:** the weapon's pickup, unless `Drop` is set.
- **Spawn cost:** waves read `EnemyData.SpawnCost` (`EnemyTable.cs` is gone).
- **Target:** the enemy chooses its own target. Other systems only *suggest* one
  (`enemy.SuggestTarget(target, this)`; `null` withdraws it). Without a suggestion it goes for the
  nearest player.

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
  - Splash (radius, damage x the part's);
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
distance, a strafing enemy, or the enemy firing at the player.

**Real weapons.** Every ranged weapon fires a Bullet asset in `Assets/Data/Bullets/Weapons`. The part
still decides damage, splash, piercing, fire rate, ammo and range; the Bullet decides how the shot
looks and flies.

- **Started as exactly their classic shot:** Blaster, Cannon, Crossbow Arm (small crossbow), Fishing
  Line, Metal Blades, Minigun, Sniper (large crossbow), Throwing Axe and Hook. Each uses the part's
  speed and size and one bullet. The Hook keeps its Hook mechanic, whose pull runs when the bullet
  touches something.
- **Shotgun:** 6 pellets in a random 16 degree cone. The part's Damage is per pellet now (25; it
  was 150 split six ways), and it has no Shotgun mechanic.
- **Katyusha:** a pattern of 10 rockets, 0.08 s apart. Each launches 60 degrees up (Up Angle), with
  some random spread, then homes in on the target after 0.3 s. It keeps its Salvo mechanic, so an
  attack still uses the whole 10-round magazine.
- **Mortar:** Lob To Target, an arc that lands on the aim point (40 m/s across the ground, gravity
  25, the old arc's numbers). It has no Arc mechanic.

The Shotgun and Arc Shot mechanic assets in `Assets/Data/Mechanics` are no longer used by any part.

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
