# Level Manager

`Prefabs/Level/Level Manager` (script `Assets/Scripts/Level/Mission/LevelManager.cs`) is one place to read how a level is going: game time, the player, objectives and the horde. It is a port of Unity's `LevelManager` and, like that one, it **only observes**. It never changes the mission, the waves, drops or enemies.

## Adding it to a level

Drag **Prefabs/Level/Level Manager** into the scene as a root entity. Use one per scene; a second one logs a warning and switches itself off. It finds the `MissionController` (on **Sub Level Generator**), the **Spawn Director** and the **PauseMenuParent** by name, so nothing needs linking. Set **Mission** or **Spawner** in the Inspector only if those entities have other names. Capture.scene and Escort.scene already have one. Add it to every new mission scene, next to the **Enemy Coordination** entity. TutorialMap (the quest board's placeholder level) has no mission; one there would report only the player and the horde.

Other scripts read it with `LevelManager.Active` (null when the scene has none) or subscribe to `StateUpdated`, which fires once a frame after the values are updated. `Refresh()` re-reads everything without advancing the clock.

## What it reads

| Group | Properties | Source |
|---|---|---|
| Level | `ElapsedGameSeconds`, `Paused`, `MissionState`, `MissionFailed` | Frame time. The clock stops while the pause menu is open, while loading, and once the mission is complete or failed. |
| Player | `Player`, `PlayerMech`, `PlayerState` (Missing / Alive / Dead), `PlayerHealth`, `PlayerMaximumHealth`, `PlayerHealthFraction`, `PlayerPosition`, `PlayerVelocity`, `MovementState`, `Grounded`, `QuickBoosting`, `Running`, `PlayerCount`, `PlayersAlive` | The first of `SubLevelGenerator.Players()` (else the first entity tagged **Player**) and its `MechPlayer`. |
| Objectives | `ObjectivesCompleted` / `ObjectivesTotal`: capture areas, plus each objective script, plus the extract. These are the same things the extract waits on, so Capture is 0/4 and Escort 0/2. `StepsCompleted` / `StepsTotal` and `ObjectiveProgress` split them finer: each escort checkpoint is one step. `CurrentObjective` and `CurrentObjectiveProgress` are the Mission HUD line and bar. `AreasCompleted` / `AreasTotal`, `CurrentArea` and `CurrentAreaProgress` cover Capture only. | `MissionController`, and `MissionObjectives` for objective scripts such as `EscortObjective` |
| Payload (Escort) | `HasPayload`, `Escort`, `PayloadState` (Idle / Advancing / Contested / Retreating / Arrived), `PayloadHealth`, `PayloadMaximumHealth`, `PayloadHealthFraction`, `PayloadDestroyed`, `PayloadRespawnRemaining`, `CheckpointsPassed` / `CheckpointTotal` | `EscortObjective`. `HasPayload` is false on other levels. |
| Horde | `ActiveEnemies`, `TotalSpawned`, `TotalLeashed`, `SpawningEnabled`, `RoamingActive`, `CurrentWave`, `WaveResourceLeft` | `SpawnDirector`, `Enemy.All` |
| Each enemy | `Enemies[i]`: `CurrentHealth`, `MaximumHealth`, `DropChancePercent`, `WeaponId`, `Melee`, `AttackDamage`, `SplashDamage`, `SpecialDamage` | The `Enemy` script. Damage per hit is the catalogue weapon's damage × `weaponDamageMultiplier`, the same sum `EnemyWeapon` uses. `SpecialDamage` is the spinner charge. |

A missing source, for example in a test scene, reads as empty or zero, and the manager looks for it again twice a second.

The Crucible Inspector only shows plain fields, so these values are not visible there. Set **Log Seconds** above 0 to print a one-line summary that often, for example:

```
LevelManager: 42.2 s | mission InProgress | objectives 1/4 (area 2 0%) | player Alive 240/250 (1/1 alive) | enemies 38, spawned 38, wave - (0 left)
```

## Tuning fields: not applied yet

**Drop Rate Multiplier**, **Horde Size Multiplier**, **Enemy Damage Multiplier** and **Enemy Health Multiplier** start at 1 and are only stored. `AppliesTuning` is `false`, and nothing reads them. Once there are real progression numbers, apply them where each value is used:

- **Horde size:** `SpawnDirector.ScaleWave` / `SetBudget`.
- **HP:** `CombatHealth.SetMaximum`.
- **Damage:** the enemy's `weaponDamageMultiplier`.
- **Drops:** the enemy's `dropChancePercent`.

At that point, change `AppliesTuning` to return true.

## Test

```
Tools/EnemyAIQA/Run.ps1 -Probe LevelManagerProbe -Scene "Game/Missions/Capture" -Label LevelManager -TimeoutSeconds 220
Tools/EnemyAIQA/Run.ps1 -Probe LevelManagerEscortProbe -Scene "Game/Missions/Escort" -Label LevelManagerEscort -TimeoutSeconds 380
```

The probe runs the real Capture mission and checks each value against its source. It covers the clock, pause, player health after damage, objective counts through a real 40 s capture, the horde counts and per-enemy damage. It also sets every multiplier to 3× and checks that nothing changes. The Escort probe checks the payload counts as one objective and the extract as another. It damages the payload, walks with it to its first checkpoint, and checks the steps, payload values and HUD bar along the way.
