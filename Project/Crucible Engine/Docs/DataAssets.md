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
drop-down) and other data assets. Entity and component references can't be saved in a data asset
(there is no scene). A field missing from the file keeps its C# initializer value.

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

### Scenes keep copies

Scenes store full copies of the prefabs placed in them, and the game build doesn't re-sync them.
An enemy placed in a scene has its own `Data` field; if you add one, set its Data too.
