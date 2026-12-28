# Level Manager

`Prefabs/Level/Level Manager` (script `Assets/Scripts/Level/Mission/LevelManager.cs`) is one place to read how a level is going: game time, the player, objectives and the horde. It is a port of Unity's `LevelManager`. It never changes the mission. It does run the **difficulty clock**: the longer a mission runs, the stronger and more numerous the enemies (see [Scaling with time](#scaling-with-time)).

## Adding it to a level

Drag **Prefabs/Level/Level Manager** into the scene as a root entity. Use one per scene; a second one logs a warning and switches itself off. It finds the `MissionController` (on **Sub Level Generator**), the **Spawn Director** and the **PauseMenuParent** by name, so nothing needs linking. Set **Mission** or **Spawner** in the Inspector only if those entities have other names. Capture.scene and Escort.scene already have one. Add it to every new mission scene, next to the **Enemy Coordination** entity. TutorialMap (the quest board's placeholder level) has no mission; one there would report only the player and the horde.

Other scripts read it with `LevelManager.Active` (null when the scene has none) or subscribe to `StateUpdated`, which fires once a frame after the values are updated. `Refresh()` re-reads everything without advancing the clock.

## What it reads

| Group | Properties | Source |
|---|---|---|
| Level | `ElapsedGameSeconds`, `Paused`, `MissionState`, `MissionFailed` | Frame time. The clock stops while the pause menu is open, while loading, and once the mission is complete or failed. |
| Difficulty | `Difficulty`: `Minutes`, `Coefficient`, `Level` (enemy level), `Tier` / `TierName` (Easy ... Unstoppable), `HealthScale`, `DamageScale`, `HordeScale`, `DropScale` | The difficulty clock, from the game clock and `PlayerCount`. Each enemy's own `Level` and `SpawnDifficulty` are what it spawned with. |
| Player | `Player`, `PlayerMech`, `PlayerState` (Missing / Alive / Dead), `PlayerHealth`, `PlayerMaximumHealth`, `PlayerHealthFraction`, `PlayerPosition`, `PlayerVelocity`, `MovementState`, `Grounded`, `QuickBoosting`, `Running`, `PlayerCount`, `PlayersAlive` | The first of `SubLevelGenerator.Players()` (else the first entity tagged **Player**) and its `MechPlayer`. |
| Objectives | `ObjectivesCompleted` / `ObjectivesTotal`: capture areas, plus each objective script, plus the extract. These are the same things the extract waits on, so Capture is 0/4 and Escort 0/2. `StepsCompleted` / `StepsTotal` and `ObjectiveProgress` split them finer: each escort checkpoint is one step. `CurrentObjective` and `CurrentObjectiveProgress` are the Mission HUD line and bar. `AreasCompleted` / `AreasTotal`, `CurrentArea` and `CurrentAreaProgress` cover Capture only. | `MissionController`, and `MissionObjectives` for objective scripts such as `EscortObjective` |
| Payload (Escort) | `HasPayload`, `Escort`, `PayloadState` (Idle / Advancing / Contested / Retreating / Arrived), `PayloadHealth`, `PayloadMaximumHealth`, `PayloadHealthFraction`, `PayloadDestroyed`, `PayloadRespawnRemaining`, `CheckpointsPassed` / `CheckpointTotal` | `EscortObjective`. `HasPayload` is false on other levels. |
| Horde | `ActiveEnemies`, `TotalSpawned`, `TotalLeashed`, `SpawningEnabled`, `RoamingActive`, `CurrentWave`, `WaveResourceLeft` | `SpawnDirector`, `Enemy.All` |
| Each enemy | `Enemies[i]`: `CurrentHealth`, `MaximumHealth`, `DropChancePercent`, `WeaponId`, `Melee`, `AttackDamage`, `SplashDamage`, `SpecialDamage` | The `Enemy` script. Damage per hit is the catalogue weapon's damage × `weaponDamageMultiplier`, the same sum `EnemyWeapon` uses. `SpecialDamage` is the spinner charge. |

A missing source, for example in a test scene, reads as empty or zero, and the manager looks for it again twice a second.

The Crucible Inspector only shows plain fields, so these values are not visible there. Set **Log Seconds** above 0 to print a one-line summary that often, for example:

```
LevelManager: 42.2 s | difficulty Easy, level 1 (coefficient 1.14: health x1.00, damage x1.00, horde x1.04) | mission InProgress | objectives 1/4 (area 2 0%) | player Alive 240/250 (1/1 alive) | enemies 38, spawned 38, wave - (0 left)
```

## Scaling with time

The difficulty clock (`Assets/Scripts/Level/Mission/DifficultyClock.cs`) works like Risk of Rain 2's, fitted to a mission of 10 to 12 minutes. The game clock (paused time doesn't count) and the player count give a **coefficient**. The coefficient gives an **enemy level**, and the level gives the enemies' health and damage. The coefficient also gives the horde size.

- **Coefficient** = 1 + **Extra Player Scaling** × (players − 1) + **Scaling Per Minute** × **Difficulty** × players^0.2 × minutes.
- **Enemy level** = 1 + (coefficient − its start) / **Coefficient Per Level**, in whole levels.
- **Health** = **Enemy Health Multiplier** × (1 + **Health Per Level** × (level − 1)).
- **Damage** = **Enemy Damage Multiplier** × (1 + **Damage Per Level** × (level − 1)).
- **Drop chance** = **Drop Rate Multiplier** × (1 + **Drop Rate Per Level** × (level − 1)).
- **Horde** = **Horde Size Multiplier** × (1 + **Horde Per Coefficient** × coefficient) / (1 + **Horde Per Coefficient**) × (players + 1) / 2. This is 1 at the start for one player.
- **Tier**: the name moves on each time the coefficient rises by **Coefficient Per Tier**: Easy, Medium, Hard, Very Hard, Insane, Impossible, then Unstoppable.

With the defaults on normal (**Difficulty** 2) and one player, the tier moves on every 2 minutes:

| Minute | Coefficient | Level | Health | Damage | Horde | Drops | Tier |
|---|---|---|---|---|---|---|---|
| 0 | 1.0 | 1 | ×1.00 | ×1.00 | ×1.00 | ×1.00 | Easy |
| 2 | 1.4 | 2 | ×1.15 | ×1.10 | ×1.11 | ×1.05 | Medium |
| 5 | 2.0 | 4 | ×1.45 | ×1.30 | ×1.29 | ×1.15 | Hard |
| 8 | 2.6 | 5 | ×1.60 | ×1.40 | ×1.46 | ×1.20 | Insane |
| 10 | 3.0 | 7 | ×1.90 | ×1.60 | ×1.57 | ×1.30 | Impossible |
| 12 | 3.4 | 8 | ×2.05 | ×1.70 | ×1.69 | ×1.35 | Unstoppable |

Easy (1) takes twice as long. Hard (3) reaches Impossible at about minute 6.7.

**Compared with Risk of Rain 2.** RoR2 gains 0.0506 per minute per difficulty point (Drizzle 1, Rainstorm 2, Monsoon 3), over runs of 30 minutes or more, and gives +30% health and +20% damage per level. Our clock runs at about twice that speed (0.1), so a normal mission reaches coefficient 3 at minute 10; RoR2 gets there around minute 20. Each level gives half the gain (15% and 10%), because the mech doesn't stack items the way an RoR2 survivor does. For RoR2's own numbers, set **Scaling Per Minute** 0.0506, **Health Per Level** 0.3 and **Damage Per Level** 0.2.

**Where each scale applies:**

- **Health and damage**: `Enemy`, once, as it spawns. Health is scaled before the health bar fills. Damage covers weapon hits and shots, unarmed hits and the spinner's charge, applied after an elite picks its weapon. An enemy keeps the level it spawned at, so a fight doesn't get harder halfway through. A scene without a level manager (the Zoo, the enemy editor's preview) spawns everything at level 1.
- **Horde**: `SpawnDirector.HordeScale`, set every frame. Every wave's resource per refill and its **Max Concurrent** cap are multiplied by it. The new resource applies from the next refill; a wave started mid-mission starts at the current scale. It multiplies with an owner's own `ScaleWave` (Escort's checkpoints) instead of replacing it. Liberation's budget is left alone.
- **Drops**: every drop row's chance (and an elite's extra parts) × the drop scale, read when the enemy dies.
- **Rarity**: the enemy level when a part drops decides how likely each rarity is. See [Weapon rarity](DataAssets.md#weapon-rarity).

Other fields: **Scale With Time** off keeps the clock at the start, and only the four multipliers apply. **Start Minutes** starts the clock part-way, for a later, harder mission in a run. **Max Minutes** stops the climb (0 = never). All four multipliers at 1 with the clock off is the game exactly as authored. `AppliesTuning` now returns true.

Not covered yet: legacy `Bolt` prefabs fired by an enemy with no weapon carry their own damage and are not scaled. 
### The difficulty bar

The bar in the top right shows the mission time, the tier, the enemy level, and a strip of coloured tiers that slides past a white marker. It is the prefab in the level manager's **Difficulty Bar** field (`Prefabs/UI/Difficulty Bar`), spawned when the level starts; clear the field for a level without it. It hides while loading, while the pause menu is open, and with **Scale With Time** off. The time is the mission's own, so **Start Minutes** moves the strip but not the time.

Move and resize its pieces in the prefab. On the prefab's `DifficultyBar` script, **Tier Colours** holds one colour per tier, **Tiers Shown** is how many fit across the strip, and **Marker At** is where the marker stands.

## Test

```
Tools/EnemyAIQA/Run.ps1 -Probe LevelManagerProbe -Scene "Game/Missions/Capture" -Label LevelManager -TimeoutSeconds 220
Tools/EnemyAIQA/Run.ps1 -Probe LevelManagerEscortProbe -Scene "Game/Missions/Escort" -Label LevelManagerEscort -TimeoutSeconds 380
```

The probe runs the real Capture mission and checks each value against its source. It covers the clock, pause, player health after damage, objective counts through a real 40 s capture, the horde counts and per-enemy damage. It also checks the clock against the table above (normal, easy, hard, two players, the start and max minutes, the clock off), the wave resource and cap scaling, and the drop scale. Then it moves the clock to minute 10, checks that the difficulty bar shows it and that all three rarities drop there, and spawns a golem: level 7, health ×1.9, damage ×1.6, and the golems already out keep their health. The health and damage multipliers then multiply on top. The Escort probe checks the payload counts as one objective and the extract as another. It damages the payload, walks with it to its first checkpoint, and checks the steps, payload values and HUD bar along the way.
