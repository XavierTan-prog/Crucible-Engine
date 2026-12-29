/*************************************************************************
* \file:         SpawnDirector.cs
* \author:       Jean David Vidal Cruzado
* \par:          Email: jeandavidvidal.c@digipen.edu
* \date          27 November 2026
* \version       1.3
* \brief         The scene's one spawn manager: runs the roaming wave and the
*                objective wave another script starts.
*
* \details
*    Ported from the Unity prototype (AI/Spawning/SpawnDirector.cs). On the
*    root of the Spawn Director prefab; its children hold the waves (Wave).
*    Objective wave: started by another script (RunWave: Capture's areas,
*      later the escort payload and Liberation's camp) on the spawn
*      sources it gives, stopped with StopWave. One at a time: another
*      owner's RunWave is refused while one runs. The owner can set a
*      budget (most spawn cost alive), scale the resource, and hear every
*      spawn (Spawned). Enemies already out stay when a wave stops.
*    Roaming: the roamingWave child, on a ring roamingRadius round a
*      player (each spawn takes the next player in turn: multiplayer).
*      It runs whenever no objective wave that pauses roaming is running
*      and at least one player is outside every RoamingBlockers area;
*      players inside one are skipped. Paused, it keeps its place in its
*      cycle.
*    Spawn spots: on the ring, open on the nav grid (Navigation.IsWalkable;
*      nothing until the grid is baked), at the ground height from
*      SpawnGround (the generated terrain) or else a ray down, plus
*      spawnLift, plus however far the enemy's collider reaches below its
*      own position (Golem Elites: 1.7 m), so its FEET start above the
*      ground and never inside it. Each enemy is woken the frame after it spawns (its
*      script attaches a frame late; some golems start asleep).
*    Alive = entity alive and active and its Enemy not dead (a dead golem
*      stays as a corpse for a while).
*    Every 0.5 s: the leash (members past the wave's leash distance from
*      its owner's anchor are removed and refunded), members that fell
*      through the ground (the same; not a kill, so the wave spawns
*      another) and the cleared-wave shortcut. The rules themselves are WaveRun / WaveCycle (plain code).
*    Multiplayer: spawning should run on the host only once networking is
*      in; nothing here assumes a single player.
*    HordeScale (set each frame by the LevelManager's difficulty clock;
*      1 without one) scales every wave's resource per refill and its
*      most-alive cap, on top of an owner's ScaleWave.
*
* \history
*    -v1.0       ported from Unity; roaming rotates between players
*    -v1.1       SpawnedFromWave(wave name, enemy) for every spawn, roaming
*                included (WaveTargeting picks enemies by wave)
*    -v1.2       Halted: nothing new once every player is down (Hugo)
*    -v1.3       spawns start with their feet above the ground (elites
*                started 1.2 m inside it and could drop through); members
*                that fell through the ground are removed and refunded,
*                or a wave could wait for them for ever (Hugo)
*    -v1.4       HordeScale (LevelManager's difficulty clock)
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.@Scripts
{
    public sealed class SpawnDirector : EntityScript, IWaveAnchor
    {
        public string roamingWave = "Wave Roaming";   // child holding the roaming wave; empty = no roaming
        public float roamingRadius = 50f;             // roaming enemies appear this far from a player
        public int spawnAttempts = 12;                // random spots on a ring tried before skipping a spawn
        public float spawnLift = 0.5f;                // metres above the ground a spawn starts
        public bool logWaves = true;                  // a console line when a wave starts, runs out, refills, pauses

        private const float kLeashCheckInterval = 0.5f;
        private const float kRayHeight = 100f;        // ground ray starts this far above the ring's centre
        private const float kFallenDepth = 50f;       // metres under the ground a wave's enemy counts as lost (missions have no caves today)

        private static SpawnDirector instance;
        private readonly Random random = new Random();
        private WaveRun<Entity> objective;
        private WaveRun<Entity> roaming;
        private RingSource roamingRing;
        private readonly List<Entity> pendingWake = new List<Entity>();
        private readonly List<Entity> eligible = new List<Entity>();
        private int roamingTurn;
        private float untilLeashCheck;
        private Vector3 roamingCentre;
        private bool roamingWasActive, objectiveWasRefilling, roamingWasRefilling;
        private string pauseReason = "";
        private float hordeScale = 1f;

        /// <summary>
        /// x every wave's resource per refill and most-alive cap (the level's difficulty clock;
        /// 1 = as the waves are authored). A refill already under way keeps what it had.
        /// </summary>
        public float HordeScale
        {
            get { return hordeScale; }
            set { hordeScale = float.IsNaN(value) || float.IsInfinity(value) ? 1f : Math.Max(0f, value); }
        }

        /// <summary>Every enemy a wave spawns, with the wave's owner (the director itself for roaming).</summary>
        public event Action<object, Entity> Spawned;
        /// <summary>Every spawn, roaming included: (the wave's name, e.g. "Wave Escort", the new enemy).</summary>
        public event Action<string, Entity> SpawnedFromWave;

        /// <summary>True: every wave stands still and nothing new spawns (MissionExit, once the mission is lost). Enemies already out stay.</summary>
        public bool Halted { get; set; }

        public int TotalSpawned { get; private set; }
        public int TotalLeashed { get; private set; }
        public int TotalFallen { get; private set; }    // enemies removed because they fell through the ground
        public bool RoamingActive { get { return roamingWasActive; } }
        public string CurrentWave { get { return objective != null ? objective.Settings.Name : roamingWasActive && roaming != null ? roaming.Settings.Name : ""; } }
        public int ResourceLeft { get { WaveRun<Entity> w = objective ?? (roamingWasActive ? roaming : null); return w != null ? w.Cycle.Resource : 0; } }
        public Vector3 WaveAnchor { get { return roamingCentre; } }   // roaming's anchor: the player it last spawned round

        /// <summary>The scene's director (null until its script has attached, a frame after the scene starts).</summary>
        public static SpawnDirector Instance
        {
            get
            {
                if (instance != null && instance.Entity != null && instance.Entity.IsAlive) return instance;
                instance = null;
                Entity e = Entity.Find("Spawn Director");
                if (e != null) instance = e.GetComponent<SpawnDirector>();
                return instance;
            }
        }

        public override void OnCreate()
        {
            instance = this;
            roamingRing = MakeRing(PickRoamingCentre, roamingRadius);
        }

        public override void OnDestroy()
        {
            if (instance == this) instance = null;
        }

        // ---------------------------------------------------------------- objective waves

        /// <summary>The wave on child `name` (e.g. "Wave Capture"), or null.</summary>
        public Wave FindWave(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            Entity child = Entity.FindChild(name);
            return child != null ? child.GetComponent<Wave>() : null;
        }

        /// <summary>A ring of spawn spots `radius` round wherever `centre` says (asked per spawn).</summary>
        public RingSource MakeRing(Func<Vector3?> centre, float radius)
        {
            var ring = new RingSource(centre, radius) { Attempts = spawnAttempts, Lift = spawnLift, IsOpen = IsOpen };
            ring.GroundHeight = (x, z) => GroundAt(x, z, ring);
            return ring;
        }

        /// <summary>
        /// Starts owner's wave on these sources. Only one objective wave runs at a time: false if
        /// another owner's is running. The same owner calling again restarts its wave.
        /// </summary>
        public bool RunWave(Wave wave, IList<ISpawnSource> sources, object owner)
        {
            if (wave == null) { Log.Warning("SpawnDirector: RunWave without a wave"); return false; }
            return RunWave(wave.Settings(), sources, owner);
        }

        public bool RunWave(WaveSettings settings, IList<ISpawnSource> sources, object owner)
        {
            if (settings == null || sources == null || sources.Count == 0)
            {
                Log.Warning("SpawnDirector: a wave needs settings and at least one spawn source");
                return false;
            }
            if (objective != null && objective.Owner != owner) return false;
            objective = new WaveRun<Entity>(settings, sources, owner);
            ApplyHordeScale(objective);
            objective.Cycle.Restart();       // its first fill at today's horde scale too
            objectiveWasRefilling = false;
            if (logWaves) Log.Info("SpawnDirector: " + Describe(settings) + " started");
            return true;
        }

        /// <summary>Stops owner's wave. Enemies it already spawned stay until killed.</summary>
        public void StopWave(object owner)
        {
            if (objective == null || objective.Owner != owner) return;
            if (logWaves) Log.Info("SpawnDirector: " + objective.Settings.Name + " stopped (" + objective.TotalSpawned + " spawned)");
            objective = null;
        }

        public bool IsRunning(object owner) { return objective != null && objective.Owner == owner; }

        /// <summary>Limits owner's running wave to this much spawn cost alive at once; negative = no limit.</summary>
        public void SetBudget(object owner, int budget) { if (IsRunning(owner)) objective.Budget = budget; }

        /// <summary>Scales owner's running wave's resource from its next refill (1.25 = 25% more).</summary>
        public void ScaleWave(object owner, float scale) { if (IsRunning(owner)) objective.Cycle.ScaleTotal(scale); }

        // ---------------------------------------------------------------- per frame

        public override void OnUpdate(float deltaTime)
        {
            WakePending();
            if (deltaTime <= 0f || Halted) return;

            bool roamingNow = UpdateRoamingActive();
            ApplyHordeScale(objective);
            ApplyHordeScale(roaming);
            if (objective != null && objective.Tick(deltaTime)) Spawn(objective);
            if (roamingNow && roaming.Tick(deltaTime)) Spawn(roaming);

            untilLeashCheck -= deltaTime;
            if (untilLeashCheck <= 0f)
            {
                untilLeashCheck = kLeashCheckInterval;
                RemoveFallen(objective);
                RemoveFallen(roaming);
                ApplyLeash(objective);
                if (objective != null) objective.ShortenIfCleared(Alive);
                if (roaming != null) roaming.ShortenIfCleared(Alive);
                ApplyLeash(roaming);
            }
            LogRefills();
        }

        private void ApplyHordeScale(WaveRun<Entity> run)
        {
            if (run == null) return;
            run.Cycle.SetHordeScale(hordeScale);
            run.CapScale = hordeScale;
        }

        private void Spawn(WaveRun<Entity> run)
        {
            Entity member = run.TrySpawn(random, Alive, Make);
            if (member == null) return;
            TotalSpawned++;
            pendingWake.Add(member);
            if (Spawned != null) Spawned(run.Owner, member);
            if (SpawnedFromWave != null) SpawnedFromWave(run.Settings.Name, member);
        }

        private static Entity Make(WaveEnemy enemy, Vector3 position, Quaternion rotation)
        {
            Entity made = enemy.Prefab != null ? enemy.Prefab.Instantiate(position, rotation) : null;
            if (made != null) made.Transform.Position = position + new Vector3(0f, DepthBelowRoot(made), 0f);
            return made;
        }

        // How far an enemy's collider reaches below its position: 0 for the golems whose position is
        // at their feet, 1.7 m for the elites, whose position is their middle. The terrain collider has no
        // thickness, so a body that starts well inside it can come out underneath and fall for ever.
        private static float DepthBelowRoot(Entity e)
        {
            if (!e.HasComponent<Collider>()) return 0f;
            Collider c = e.Collider;
            float half = c.Shape == ColliderShape.Box ? c.WorldSize.Y * 0.5f
                       : c.Shape == ColliderShape.Capsule ? c.WorldHeight * 0.5f
                       : c.WorldRadius;
            return Math.Max(0f, half - c.Center.Y * e.Transform.Scale.Y);
        }

        // A golem's script attaches the frame after it spawns; wake it then (some start asleep).
        private void WakePending()
        {
            for (int i = pendingWake.Count - 1; i >= 0; i--)
            {
                Entity e = pendingWake[i];
                if (e == null || !e.IsAlive) { pendingWake.RemoveAt(i); continue; }
                Enemy enemy = e.GetComponent<Enemy>();
                if (enemy == null) continue;
                enemy.Wake();
                pendingWake.RemoveAt(i);
            }
        }

        private static bool Alive(Entity e)
        {
            if (e == null || !e.IsAlive || !e.IsActive) return false;
            Enemy enemy = e.GetComponent<Enemy>();
            return enemy == null || !enemy.IsDead;
        }

        // Members past the wave's leash from its owner's anchor are removed (not killed) and refunded.
        private void ApplyLeash(WaveRun<Entity> run)
        {
            if (run == null || run.Settings.LeashDistance <= 0f) return;
            IWaveAnchor anchor = run.Owner as IWaveAnchor;
            if (anchor == null) return;
            TotalLeashed += run.ApplyLeash(anchor.WaveAnchor, m => m.Transform.WorldPosition, Alive, m => Entity.Destroy(m));
        }

        // Members that fell through the ground are removed (not killed: no drops, no kill counted) and refunded,
        // so the wave sends another. Left alone, one stays alive for ever, out of reach, and holds its place
        // in the wave: in Liberation an elite's cost of 12 stopped every spawn once 12 kills were left.
        private void RemoveFallen(WaveRun<Entity> run)
        {
            if (run == null) return;
            run.Roster.Prune(Alive);
            foreach (WaveMember<Entity> lost in run.Roster.Cull(FellThroughGround))
            {
                Log.Warning("SpawnDirector: " + lost.Member.Name + " fell through the ground at " + lost.Member.Transform.WorldPosition +
                            " - removed, " + run.Settings.Name + " gets its cost of " + lost.Cost + " back");
                run.Cycle.Refund(lost.Cost);
                TotalFallen++;
                Entity.Destroy(lost.Member);
            }
        }

        // Only with a generated terrain registered: without one (NaN) there is no ground height to compare with.
        private static bool FellThroughGround(Entity e)
        {
            Vector3 p = e.Transform.WorldPosition;
            return p.Y < SpawnGround.HeightAt(p.X, p.Z) - kFallenDepth;
        }

        // ---------------------------------------------------------------- roaming

        // Roaming runs when no objective wave pauses it and some player is outside every pausing area.
        private bool UpdateRoamingActive()
        {
            string reason = "";
            if (string.IsNullOrEmpty(roamingWave)) reason = "no roaming wave set";
            else if (objective != null && objective.Settings.PausesRoaming) reason = objective.Settings.Name + " is running";
            else if (roaming == null && !BuildRoaming()) reason = "no " + roamingWave + " child with a Wave yet";
            else
            {
                FindEligiblePlayers();
                if (eligible.Count == 0) reason = "every player is inside an objective area (or none found)";
            }
            bool active = reason.Length == 0;
            if (logWaves && roaming != null && (active != roamingWasActive || (!active && reason != pauseReason)))
                Log.Info("SpawnDirector: " + roaming.Settings.Name + (active ? " running" : " paused - " + reason));
            roamingWasActive = active;
            pauseReason = reason;
            return active;
        }

        private bool BuildRoaming()
        {
            Wave wave = FindWave(roamingWave);
            if (wave == null) return false;
            roaming = new WaveRun<Entity>(wave.Settings(), new ISpawnSource[] { roamingRing }, this);
            ApplyHordeScale(roaming);
            roaming.Cycle.Restart();
            if (logWaves) Log.Info("SpawnDirector: " + Describe(roaming.Settings) + ", " + roamingRadius + " m round the players");
            return true;
        }

        private void FindEligiblePlayers()
        {
            eligible.Clear();
            foreach (Entity p in Entity.FindAllWithTag("Player"))
                if (p != null && p.IsAlive && !RoamingBlockers.Contains(p.Transform.WorldPosition)) eligible.Add(p);
        }

        // The roaming ring's centre for this spawn: the next eligible player in turn.
        private Vector3? PickRoamingCentre()
        {
            if (eligible.Count == 0) return null;
            Entity p = eligible[roamingTurn++ % eligible.Count];
            roamingCentre = p.Transform.WorldPosition;
            return roamingCentre;
        }

        // ---------------------------------------------------------------- spawn spots

        private static bool IsOpen(Vector3 position)
        {
            return Navigation.IsBaked && Navigation.IsWalkable(position);
        }

        // The generated terrain's height if registered, else the first thing a ray down hits
        // (from kRayHeight above the ring's centre); NaN = nothing below.
        private static float GroundAt(float x, float z, RingSource ring)
        {
            float h = SpawnGround.HeightAt(x, z);
            if (!float.IsNaN(h)) return h;
            RaycastHit hit;
            var top = new Vector3(x, ring.LastCentre.Y + kRayHeight, z);
            if (Physics.Raycast(top, new Vector3(0f, -1f, 0f), out hit, kRayHeight * 3f)) return hit.Point.Y;
            return float.NaN;
        }

        // ---------------------------------------------------------------- logging

        private void LogRefills()
        {
            if (!logWaves) return;
            LogRefill(objective, ref objectiveWasRefilling);
            LogRefill(roaming, ref roamingWasRefilling);
        }

        private static void LogRefill(WaveRun<Entity> run, ref bool wasRefilling)
        {
            if (run == null) return;
            bool now = run.Cycle.Refilling;
            if (now && !wasRefilling)
                Log.Info("SpawnDirector: " + run.Settings.Name + " spent (" + run.TotalSpawned + " spawned so far) - refills in " + run.Cycle.ResetRemaining.ToString("0.#") + " s");
            else if (!now && wasRefilling)
                Log.Info("SpawnDirector: " + run.Settings.Name + " refilled");
            wasRefilling = now;
        }

        private static string Describe(WaveSettings s)
        {
            return s.Name + " (" + s.ResourceTotal + " resource, every " + s.SpawnInterval + " s, reset " + s.TimerReset + " s" +
                   (s.MaxConcurrent > 0 ? ", max " + s.MaxConcurrent + " alive" : "") +
                   (s.LeashDistance > 0f ? ", leash " + s.LeashDistance + " m" : "") + ", " + s.Enemies.Count + " enemy type(s))";
        }
    }
}
