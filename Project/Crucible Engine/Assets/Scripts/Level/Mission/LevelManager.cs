/*************************************************************************
* \file:         LevelManager.cs
* \brief         One place to read how a level is going: game time, the
*                player, objectives and the horde. Port of Unity's
*                LevelManager (Assets/Scripts/Level/Mission/LevelManager.cs).
*                Also runs the difficulty clock: enemies scale with time.
*
* \details
*    It reads the mission, the player and the horde and never changes the
*    mission. It does change the enemies, through the difficulty clock
*    (DifficultyClock.cs, Risk of Rain 2's, fitted to a 10-12 minute
*    mission): from the game clock and the player count it works out an
*    enemy level, and with the four multipliers below:
*      enemyHealthMultiplier x the level's health   -> each Enemy's maximum
*                                                      health as it spawns
*      enemyDamageMultiplier x the level's damage   -> each Enemy's damage
*                                                      as it spawns
*      hordeSizeMultiplier x the clock's horde size -> SpawnDirector.HordeScale
*                                                      (every wave's resource
*                                                      per refill, its cap)
*      dropRateMultiplier x the level's drop rate   -> every drop row's chance
*      the level itself                             -> which weapon rarities
*                                                      drop (WeaponRarity.cs)
*    Enemies already out keep the level they spawned at. All 1 and the
*    clock off = the game as authored. Read Difficulty for where the clock
*    is (coefficient, level, tier name, the four scales).
*
*    Use: drop Prefabs/Level/Level Manager into a level (one per scene; a
*    second one switches itself off). Other scripts read it with
*    LevelManager.Active, or listen to StateUpdated (once a frame).
*
*    What it reads, each frame:
*      Level       ElapsedGameSeconds - counts only while the level is being
*                  played: not while the pause menu ("PauseMenuParent"'s
*                  UICanvas) is open, not while loading, and not once the
*                  mission is complete or failed. Paused, MissionState,
*                  MissionFailed.
*      Player      the first player (SubLevelGenerator.Players, else the
*                  first entity tagged "Player"): Missing / Alive / Dead,
*                  health, position, velocity, movement state, grounded,
*                  quick boost, auto-run. PlayerCount / PlayersAlive for
*                  co-op.
*      Objectives  MissionController: capture areas, the mission's objective
*                  scripts (MissionObjectives: Escort's payload, later
*                  Liberation's) and the extract - done / total, as the
*                  extract opens on. Steps split them finer (an escort's
*                  checkpoints), as Unity's steps did. The HUD's current
*                  objective line and bar, the current area and its hold.
*      Payload     Escort levels (EscortObjective): its state, health,
*                  checkpoints, destroyed / respawning. HasPayload false
*                  elsewhere.
*      Horde       SpawnDirector: enemies alive (Enemy.All), total spawned,
*                  leashed, current wave and its resource left. Enemies:
*                  each living enemy's HP, drop chance and damage per hit
*                  (its catalogue weapon x weaponDamageMultiplier, as
*                  EnemyWeapon uses it; spinner charge damage separately).
*    Missing sources (a test scene, a level still loading) read as empty /
*    zero and are looked for again twice a second.
*
*    logSeconds > 0 writes a one-line summary to the console that often,
*    since the Inspector shows only the fields below, not these values.
*
* \history
*    -v1.1       the tuning multipliers are applied; the difficulty clock
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public enum LevelPlayerState { Missing, Alive, Dead }

    public sealed class LevelManager : EntityScript
    {
        // Sources: leave empty to find them by name.
        public Entity mission;                      // has MissionController ("Sub Level Generator" if empty)
        public Entity spawner;                      // has SpawnDirector (SpawnDirector.Instance if empty)

        // Tuning, on top of the difficulty clock (1 = as authored).
        [Header("Multipliers"), Min(0f), Tooltip("x every drop row's chance (2 = twice as likely)")]
        public float dropRateMultiplier = 1f;
        [Min(0f), Tooltip("x the horde: every wave's resource per refill and its most-alive cap")]
        public float hordeSizeMultiplier = 1f;
        [Min(0f), Tooltip("x every enemy's damage, as it spawns")]
        public float enemyDamageMultiplier = 1f;
        [Min(0.01f), Tooltip("x every enemy's maximum health, as it spawns")]
        public float enemyHealthMultiplier = 1f;

        // The difficulty clock (DifficultyClock.cs). Defaults: a normal mission is Impossible by minute 10.
        [Section("Scale With Time"), Tooltip("Enemies get stronger and more numerous the longer the mission runs (Risk of Rain 2's clock)")]
        public bool scaleWithTime = true;
        [Min(0f), Tooltip("1 easy, 2 normal, 3 hard: how fast the clock climbs")]
        public float difficulty = 2f;
        [Min(0f), Tooltip("Coefficient gained per minute per difficulty point (Risk of Rain 2: 0.0506, over much longer runs)")]
        public float scalingPerMinute = 0.1f;
        [Min(0f), Tooltip("The clock starts this many minutes in (a later mission in a run can start harder)")]
        public float startMinutes = 0f;
        [Min(0f), Tooltip("The clock stops climbing at this many minutes; 0 = never")]
        public float maxMinutes = 0f;
        [Min(0.01f), Tooltip("The enemy level goes up 1 each time the coefficient rises this much (Risk of Rain 2: 0.33)")]
        public float coefficientPerLevel = 0.33f;
        [Min(0f), Tooltip("+ this fraction of maximum health per enemy level above 1 (Risk of Rain 2: 0.3)")]
        public float healthPerLevel = 0.15f;
        [Min(0f), Tooltip("+ this fraction of damage per enemy level above 1 (Risk of Rain 2: 0.2)")]
        public float damagePerLevel = 0.1f;
        [Min(0f), Tooltip("+ this fraction of every drop chance per enemy level above 1. Which rarities drop at each level is in Data/Weapon Rarity")]
        public float dropRatePerLevel = 0.05f;
        [Min(0f), Tooltip("How fast the horde grows with the coefficient (Risk of Rain 2's spawn credits: 0.4)")]
        public float hordePerCoefficient = 0.4f;
        [Min(0f), Tooltip("Each player after the first adds this to the coefficient (Risk of Rain 2: 0.3)")]
        public float extraPlayerScaling = 0.3f;
        [Min(0.01f), Tooltip("The tier name (Easy, Medium, Hard ...) changes each time the coefficient rises this much")]
        public float coefficientPerTier = 0.4f;
        [Tooltip("The difficulty bar in the top right (Prefabs/UI/Difficulty Bar); none = no bar")]
        public Prefab difficultyBar;

        [EndSection, Min(0f), Tooltip("> 0: a console summary every this many seconds")]
        public float logSeconds = 0f;

        /// <summary>A living enemy as the level manager last read it.</summary>
        public struct EnemyInfo
        {
            public Enemy Enemy;
            public float CurrentHealth, MaximumHealth;
            public float DropChancePercent;
            public string WeaponId;                 // catalogue weapon, "" for an unarmed / legacy enemy
            public bool Melee;
            public float AttackDamage;              // one hit or shot: weapon damage x weaponDamageMultiplier (else its own damage)
            public float SplashDamage;              // splash weapons (cannon), same multiplier; 0 otherwise
            public float SpecialDamage;             // spinner charge damage; 0 if it has no special
        }

        const float SearchInterval = 0.5f;
        const string PauseMenuName = "PauseMenuParent";

        static LevelManager active;
        /// <summary>The scene's level manager, or null.</summary>
        public static LevelManager Active
        {
            get { return active != null && active.Entity != null && active.Entity.IsAlive ? active : null; }
        }

        /// <summary>True: the multipliers and the difficulty clock change the enemies and the waves.</summary>
        public bool AppliesTuning { get { return true; } }

        // Level
        public float ElapsedGameSeconds { get; private set; }
        /// <summary>The difficulty clock now: coefficient, enemy level, tier and the four scales.</summary>
        public DifficultyState Difficulty { get; private set; }
        public bool Paused { get; private set; }
        public MissionState MissionState { get; private set; }
        public bool MissionFailed { get; private set; }
        // Player
        public Entity Player { get; private set; }
        public MechPlayer PlayerMech { get; private set; }
        public LevelPlayerState PlayerState { get; private set; }
        public Vector3 PlayerPosition { get; private set; }
        public float PlayerHealth { get; private set; }
        public float PlayerMaximumHealth { get; private set; }
        public float PlayerHealthFraction { get; private set; }
        public Vector3 PlayerVelocity { get; private set; }
        public MechMovementState MovementState { get; private set; }
        public bool Grounded { get; private set; }
        public bool QuickBoosting { get; private set; }
        public bool Running { get; private set; }
        public int PlayerCount { get; private set; }
        public int PlayersAlive { get; private set; }
        // Objectives
        public int ObjectivesCompleted { get; private set; }   // capture areas + objective scripts + the extract
        public int ObjectivesTotal { get; private set; }
        public int StepsCompleted { get; private set; }        // as objectives, but an escort counts each checkpoint
        public int StepsTotal { get; private set; }
        public float ObjectiveProgress { get; private set; }    // StepsCompleted / StepsTotal
        public string CurrentObjective { get; private set; }    // the Mission HUD's first line ("Capture the 1st area  (0/3)", "Escort the payload" ...)
        public float CurrentObjectiveProgress { get; private set; }   // 0..1, the Mission HUD bar
        public int AreasCompleted { get; private set; }
        public int AreasTotal { get; private set; }
        public int CurrentArea { get; private set; }            // 1, 2, 3 ...; 0 once every area is done (or none)
        public float CurrentAreaProgress { get; private set; }  // 0..1 of the current area's hold
        // Payload (Escort)
        public EscortObjective Escort { get; private set; }     // null on a level without a payload
        public bool HasPayload { get { return Escort != null; } }
        public EscortState PayloadState { get; private set; }
        public float PayloadHealth { get; private set; }
        public float PayloadMaximumHealth { get; private set; }
        public float PayloadHealthFraction { get; private set; }
        public bool PayloadDestroyed { get; private set; }      // waiting to respawn at the last checkpoint
        public float PayloadRespawnRemaining { get; private set; }
        public int CheckpointsPassed { get; private set; }
        public int CheckpointTotal { get; private set; }
        // Horde
        public int ActiveEnemies { get; private set; }
        public int TotalSpawned { get; private set; }
        public int TotalLeashed { get; private set; }
        public bool SpawningEnabled { get; private set; }
        public bool RoamingActive { get; private set; }
        public string CurrentWave { get; private set; }
        public int WaveResourceLeft { get; private set; }
        public IList<EnemyInfo> Enemies { get { return enemies.AsReadOnly(); } }

        // The sources it read from (null when missing).
        public MissionController Mission { get { return controller; } }
        public SpawnDirector Spawner { get { return director; } }

        /// <summary>Once a frame, after the values above are updated.</summary>
        public event Action<LevelManager> StateUpdated;

        readonly List<EnemyInfo> enemies = new List<EnemyInfo>();
        readonly Dictionary<string, PartData> weapons = new Dictionary<string, PartData>();
        readonly List<IMissionObjective> objectives = new List<IMissionObjective>();
        MissionController controller;
        SubLevelGenerator generator;
        SpawnDirector director;
        UICanvas pauseCanvas;
        Entity bar;
        float nextSearch, nextLog;
        bool duplicate;

        public override void OnCreate()
        {
            if (Active != null && Active != this)
            {
                duplicate = true;
                Log.Warning("LevelManager: " + Entity.Name + " is a second level manager in this scene - switched off");
                return;
            }
            active = this;
            CurrentWave = "";
            CurrentObjective = "";
            Difficulty = DifficultyClock.Evaluate(Settings(), 0f, 1);
            if (difficultyBar != null) bar = difficultyBar.Instantiate();
        }

        public override void OnDestroy()
        {
            if (active != this) return;
            active = null;
            if (bar != null && bar.IsAlive) Entity.Destroy(bar);
            if (director != null && director.Entity != null && director.Entity.IsAlive) director.HordeScale = 1f;
        }

        /// <summary>The Inspector fields as the difficulty clock reads them.</summary>
        public DifficultySettings Settings()
        {
            return new DifficultySettings
            {
                ScaleWithTime = scaleWithTime, Difficulty = difficulty, PerMinute = scalingPerMinute,
                StartMinutes = startMinutes, MaxMinutes = maxMinutes, ExtraPlayerScaling = extraPlayerScaling,
                CoefficientPerLevel = coefficientPerLevel, HealthPerLevel = healthPerLevel, DamagePerLevel = damagePerLevel, DropPerLevel = dropRatePerLevel,
                HordePerCoefficient = hordePerCoefficient, CoefficientPerTier = coefficientPerTier,
                HealthMultiplier = enemyHealthMultiplier, DamageMultiplier = enemyDamageMultiplier,
                HordeMultiplier = hordeSizeMultiplier, DropMultiplier = dropRateMultiplier,
            };
        }

        public override void OnUpdate(float deltaTime)
        {
            if (duplicate) return;
            Tick(deltaTime);
        }

        /// <summary>Reads everything again now without advancing the clock.</summary>
        public void Refresh() { Tick(0f); }

        void Tick(float deltaTime)
        {
            FindSources();

            MissionState = controller != null ? controller.State : MissionState.InProgress;
            MissionFailed = controller != null && controller.Failed;
            Paused = LoadingScreen.IsLoading || (pauseCanvas != null && pauseCanvas.Enabled);
            bool playing = !Paused && !MissionFailed && MissionState != MissionState.Complete;
            if (playing && deltaTime > 0f && !float.IsNaN(deltaTime) && !float.IsInfinity(deltaTime))
                ElapsedGameSeconds += deltaTime;

            ReadPlayers();
            // The clock (Inspector changes in Play apply at once), then the waves follow it.
            Difficulty = DifficultyClock.Evaluate(Settings(), ElapsedGameSeconds / 60f, PlayerCount);
            if (director != null) director.HordeScale = Difficulty.HordeScale;
            ReadObjectives();
            ReadHorde();

            if (logSeconds > 0f && Time.ElapsedTime >= nextLog)
            {
                nextLog = Time.ElapsedTime + logSeconds;
                Log.Info(Summary());
            }
            if (StateUpdated != null) StateUpdated(this);
        }

        void FindSources()
        {
            if (controller != null && (controller.Entity == null || !controller.Entity.IsAlive)) controller = null;
            if (director != null && (director.Entity == null || !director.Entity.IsAlive)) director = null;
            if (controller != null && director != null && pauseCanvas != null) return;
            // Not every frame: a test scene may simply not have one.
            if (Time.ElapsedTime < nextSearch) return;
            nextSearch = Time.ElapsedTime + SearchInterval;

            if (controller == null)
            {
                Entity e = mission != null && mission.IsAlive ? mission : Entity.Find("Sub Level Generator");
                controller = e != null ? e.GetComponent<MissionController>() : null;
                generator = e != null ? e.GetComponent<SubLevelGenerator>() : null;
            }
            if (director == null)
                director = spawner != null && spawner.IsAlive ? spawner.GetComponent<SpawnDirector>() : SpawnDirector.Instance;
            if (pauseCanvas == null)
            {
                Entity menu = Entity.Find(PauseMenuName);
                pauseCanvas = menu != null ? menu.GetComponent<UICanvas>() : null;
            }
        }

        void ReadPlayers()
        {
            List<Entity> players = generator != null ? generator.Players() : new List<Entity>();
            if (generator == null)
                foreach (Entity e in Entity.FindAllWithTag("Player")) if (e != null && e.IsAlive) players.Add(e);

            PlayerCount = players.Count;
            PlayersAlive = 0;
            foreach (Entity p in players)
            {
                MechPlayer m = p.GetComponent<MechPlayer>();
                if (m == null || !m.IsDead) PlayersAlive++;
            }

            Player = players.Count > 0 ? players[0] : null;
            PlayerMech = Player != null ? Player.GetComponent<MechPlayer>() : null;
            MechHealth health = PlayerMech != null ? PlayerMech.Health : null;
            PlayerState = Player == null ? LevelPlayerState.Missing
                        : PlayerMech != null && PlayerMech.IsDead ? LevelPlayerState.Dead : LevelPlayerState.Alive;
            PlayerPosition = Player != null ? Player.Transform.WorldPosition : Vector3.Zero;
            PlayerHealth = health != null ? health.Current : 0f;
            PlayerMaximumHealth = health != null ? health.Maximum : 0f;
            PlayerHealthFraction = health != null ? health.Normalized : 0f;
            PlayerVelocity = PlayerMech != null ? PlayerMech.Velocity : Vector3.Zero;
            MovementState = PlayerMech != null ? PlayerMech.State : default(MechMovementState);
            Grounded = PlayerMech != null && PlayerMech.IsGrounded;
            QuickBoosting = PlayerMech != null && PlayerMech.IsQuickBoosting;
            Running = PlayerMech != null && PlayerMech.IsAutoRunning;
        }

        void ReadObjectives()
        {
            AreasCompleted = AreasTotal = ObjectivesCompleted = ObjectivesTotal = StepsCompleted = StepsTotal = CurrentArea = 0;
            CurrentAreaProgress = ObjectiveProgress = CurrentObjectiveProgress = 0f;
            CurrentObjective = "";
            objectives.Clear();
            Escort = null;
            if (controller != null)
            {
                AreasCompleted = controller.AreasDone;
                AreasTotal = controller.AreasTotal;
                CurrentArea = controller.CurrentArea;
                CurrentObjective = controller.Title ?? "";
                CurrentObjectiveProgress = controller.ShowBar ? MechMath.Clamp01(controller.BarProgress) : 0f;
                bool hasExtract = false;
                foreach (MissionController.Zone z in controller.Zones)
                {
                    if (z.IsExtract) hasExtract = true;
                    else if (z.Order == CurrentArea) CurrentAreaProgress = MechMath.Clamp01(z.Progress);
                }
                // The objective scripts MissionController counts too (it opens the extract once all are done).
                MissionObjectives.For(controller.Entity, objectives);

                ObjectivesTotal = AreasTotal;
                ObjectivesCompleted = AreasCompleted;
                StepsTotal = AreasTotal;
                StepsCompleted = AreasCompleted;
                foreach (IMissionObjective o in objectives)
                {
                    ObjectivesTotal++;
                    if (o.IsComplete) ObjectivesCompleted++;
                    EscortObjective escort = o as EscortObjective;
                    if (escort != null && escort.CheckpointTotal > 0)
                    {
                        // Each checkpoint after the start (the end included) is a step, as the HUD's (n/N).
                        StepsTotal += escort.CheckpointTotal;
                        StepsCompleted += Math.Max(0, Math.Min(escort.CheckpointTotal, escort.CheckpointsPassed));
                    }
                    else
                    {
                        StepsTotal++;
                        if (o.IsComplete) StepsCompleted++;
                    }
                    if (Escort == null && escort != null) Escort = escort;
                }
                // The extract only counts on a level that has something to do before it.
                if (hasExtract && controller.HasMission)
                {
                    ObjectivesTotal++;
                    StepsTotal++;
                    if (MissionState == MissionState.Complete) { ObjectivesCompleted++; StepsCompleted++; }
                }
                ObjectiveProgress = StepsTotal > 0 ? (float)StepsCompleted / StepsTotal : 0f;
            }
            ReadPayload();
        }

        void ReadPayload()
        {
            EscortObjective e = Escort;
            PayloadState = e != null ? e.State : EscortState.Idle;
            PayloadHealth = e != null ? e.Health : 0f;
            PayloadMaximumHealth = e != null ? e.MaximumHealth : 0f;
            PayloadHealthFraction = PayloadMaximumHealth > 0f ? MechMath.Clamp01(PayloadHealth / PayloadMaximumHealth) : 0f;
            PayloadDestroyed = e != null && e.IsDestroyed;
            PayloadRespawnRemaining = e != null ? e.RespawnRemaining : 0f;
            CheckpointsPassed = e != null ? e.CheckpointsPassed : 0;
            CheckpointTotal = e != null ? e.CheckpointTotal : 0;
        }

        void ReadHorde()
        {
            enemies.Clear();
            foreach (Enemy enemy in Enemy.All)
            {
                if (enemy == null || enemy.Entity == null || !enemy.Entity.IsAlive || !enemy.Entity.IsActive || enemy.IsDead) continue;
                PartData weapon = Weapon(enemy.equippedWeaponId);
                float multiplier = enemy.weaponDamageMultiplier;
                enemies.Add(new EnemyInfo
                {
                    Enemy = enemy,
                    CurrentHealth = enemy.CurrentHealth,
                    MaximumHealth = enemy.MaximumHealth,
                    DropChancePercent = enemy.WeaponDropChancePercent,
                    WeaponId = enemy.equippedWeaponId ?? "",
                    Melee = enemy.melee,
                    AttackDamage = weapon != null ? weapon.Damage * multiplier : enemy.damage,
                    SplashDamage = weapon != null ? weapon.SplashDamage * multiplier : 0f,
                    SpecialDamage = enemy.previewSpinnerWindup ? enemy.chargeDamage : 0f,
                });
            }
            ActiveEnemies = enemies.Count;

            SpawningEnabled = director != null && director.Enabled;
            TotalSpawned = director != null ? director.TotalSpawned : 0;
            TotalLeashed = director != null ? director.TotalLeashed : 0;
            RoamingActive = director != null && director.RoamingActive;
            CurrentWave = director != null ? director.CurrentWave : "";
            WaveResourceLeft = director != null ? director.ResourceLeft : 0;
        }

        // Same lookup EnemyWeapon makes; null for no / an unknown id.
        PartData Weapon(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            PartData def;
            if (!weapons.TryGetValue(id, out def))
            {
                def = PartData.Find(id);
                if (def != null && !def.IsWeapon) def = null;
                weapons[id] = def;
            }
            return def;
        }

        /// <summary>One line with the main values, as logSeconds prints it.</summary>
        public string Summary()
        {
            DifficultyState d = Difficulty;
            return "LevelManager: " + ElapsedGameSeconds.ToString("0.0") + " s" + (Paused ? " (paused)" : "")
                + " | difficulty " + d.TierName + ", level " + d.Level + " (coefficient " + d.Coefficient.ToString("0.00")
                + ": health x" + d.HealthScale.ToString("0.00") + ", damage x" + d.DamageScale.ToString("0.00")
                + ", horde x" + d.HordeScale.ToString("0.00") + ")"
                + " | mission " + MissionState + (MissionFailed ? " FAILED" : "")
                + " | objectives " + ObjectivesCompleted + "/" + ObjectivesTotal + " (steps " + StepsCompleted + "/" + StepsTotal + ")"
                + (CurrentObjective.Length > 0 ? " '" + CurrentObjective + "' " + (CurrentObjectiveProgress * 100f).ToString("0") + "%" : "")
                + (HasPayload ? " | payload " + PayloadState + (PayloadDestroyed ? " DESTROYED" : "") + " " + PayloadHealth.ToString("0") + "/" + PayloadMaximumHealth.ToString("0")
                    + ", checkpoints " + CheckpointsPassed + "/" + CheckpointTotal : "")
                + " | player " + PlayerState + " " + PlayerHealth.ToString("0") + "/" + PlayerMaximumHealth.ToString("0")
                + " (" + PlayersAlive + "/" + PlayerCount + " alive)"
                + " | enemies " + ActiveEnemies + ", spawned " + TotalSpawned + ", wave " + (CurrentWave.Length > 0 ? CurrentWave : "-")
                + " (" + WaveResourceLeft + " left)";
        }
    }
}
