/*************************************************************************
* \file:         LiberationWaves.cs
* \author:       Jean David Vidal Cruzado
* \par:          Email: jeandavidvidal.c@digipen.edu
* \date          29 November 2026
* \version       1.0
* \brief         Liberation's wave: runs the Spawn Director's Liberation wave
*                inside the walled arena while the kill counter runs. Put it
*                on the same entity as LiberationObjective.
*
* \details
*    The wave half of the GDD's Liberation (as CaptureWaves / EscortWaves
*    are for theirs). While LiberationObjective is counting (started, not
*    complete) and the mission hasn't failed, child `wave` runs; it stops
*    when the area is liberated, the mission fails, or the map is rebuilt.
*    Its spawn spots (GDD: "set spawners within the objective area"):
*      every refreshSeconds, the open cells of the map the players can
*      walk to (a flood over the generator's walkable cells from each
*      player's cell, so nobody spawns on a cut-off terrace or on the
*      wall), as an AreaSource; a spot is used only at least
*      minPlayerDistance from every player (no enemy appears on top of
*      them), and only where the nav grid is open.
*    The wave never fields more spawn cost than the kills still needed
*    (SetBudget). No roaming: the Liberation wave pauses roaming
*    (pausesRoaming on the Spawn Director's child) and runs from the start.
*    The wave's own numbers are on the Spawn Director's child.
*
* \history
*    -v1.0       new: the wave inside the arena, budgeted by the kills left
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.@Scripts
{
    public sealed class LiberationWaves : EntityScript, IWaveAnchor
    {
        public string wave = "Wave Liberation";     // Spawn Director child holding Liberation's wave
        public float minPlayerDistance = 25f;       // metres: no enemy appears closer to a player than this
        public float refreshSeconds = 1f;           // how often the reachable spots are worked out again

        private LiberationObjective objective;
        private MissionController controller;
        private SubLevelGenerator generator;
        private AreaSource area;
        private bool running, warnedNoDirector, warnedNoWave;
        private int seenBuild = -1;
        private int framesWaiting;
        private float refreshTimer;
        private readonly List<Vector3> players = new List<Vector3>();

        /// <summary>The wave's anchor (only used by a leash): the first player.</summary>
        public Vector3 WaveAnchor { get { return players.Count > 0 ? players[0] : Entity.Transform.WorldPosition; } }

        public override void OnUpdate(float deltaTime)
        {
            if (objective == null)
            {
                objective = Entity.GetComponent<LiberationObjective>();
                generator = Entity.GetComponent<SubLevelGenerator>();
                controller = Entity.GetComponent<MissionController>();
                if (objective == null || generator == null)
                {
                    if (++framesWaiting == 120) Log.Warning("LiberationWaves: needs LiberationObjective and SubLevelGenerator on " + Entity.Name + " - no Liberation wave");
                    return;
                }
            }
            if (controller == null) controller = Entity.GetComponent<MissionController>();
            if (objective.BuildCount != seenBuild) { seenBuild = objective.BuildCount; Stop(); }

            bool wanted = objective.HasStarted && !objective.IsComplete && !(controller != null && controller.Failed);
            if (wanted && !running) Start();
            else if (!wanted && running) Stop();
            if (!running) return;

            UpdatePlayers();
            refreshTimer -= deltaTime;
            if (refreshTimer <= 0f) { refreshTimer = Math.Max(0.1f, refreshSeconds); RefreshSpots(); }
            SpawnDirector director = SpawnDirector.Instance;
            if (director != null) director.SetBudget(this, objective.Remaining);
        }

        public override void OnDestroy() { Stop(); }

        private void Start()
        {
            SpawnDirector director = SpawnDirector.Instance;
            if (director == null)
            {
                if (!warnedNoDirector) Log.Warning("LiberationWaves: no Spawn Director in the scene - no Liberation wave (drop in Prefabs/Spawning/Spawn Director)");
                warnedNoDirector = true;
                return;
            }
            Wave settings = director.FindWave(wave);
            if (settings == null)
            {
                if (!warnedNoWave) Log.Warning("LiberationWaves: the Spawn Director has no child '" + wave + "' with a Wave");
                warnedNoWave = true;
                return;
            }
            area = new AreaSource { MinDistance = minPlayerDistance, Players = () => players, IsOpen = p => Navigation.IsBaked && Navigation.IsWalkable(p) };
            area.Lift = director.spawnLift;
            area.Attempts = Math.Max(1, director.spawnAttempts);
            area.GroundHeight = (x, z) => SpawnGround.HeightAt(x, z);
            UpdatePlayers();
            RefreshSpots();
            refreshTimer = Math.Max(0.1f, refreshSeconds);
            if (!director.RunWave(settings, new ISpawnSource[] { area }, this))
            {
                Log.Warning("LiberationWaves: another wave is already running - no Liberation wave");
                return;
            }
            director.SetBudget(this, objective.Remaining);
            running = true;
            Log.Info("LiberationWaves: Liberation wave started inside the arena (" + area.Spots.Count + " spots the players can reach, at least " +
                     minPlayerDistance.ToString("0") + " m from them)");
        }

        private void Stop()
        {
            if (!running) return;
            SpawnDirector director = SpawnDirector.Instance;
            if (director != null) director.StopWave(this);
            running = false;
        }

        private void UpdatePlayers()
        {
            players.Clear();
            foreach (Entity p in generator.Players())
                if (p != null && p.IsAlive && p.IsActive) players.Add(p.Transform.WorldPosition);
        }

        // The open cells the players can walk to (8-neighbour flood over the walkable cells from each
        // player's cell), as world positions at the cell centres.
        private void RefreshSpots()
        {
            TerrainMap map = generator.Map;
            if (area == null || map == null) return;
            Vector3 origin = generator.terrain != null ? generator.terrain.Transform.WorldPosition : Vector3.Zero;
            int cols = map.Cols, rows = map.Rows;
            bool[] seen = new bool[cols * rows];
            List<int> queue = new List<int>();
            foreach (Vector3 p in players)
            {
                int col = (int)Math.Floor((p.X - origin.X - map.MinX) / map.CellSize);
                int row = (int)Math.Floor((p.Z - origin.Z - map.MinZ) / map.CellSize);
                if (col < 0 || row < 0 || col >= cols || row >= rows) continue;
                int start = row * cols + col;
                if (seen[start]) continue;
                seen[start] = true;
                queue.Add(start);
            }
            for (int head = 0; head < queue.Count; head++)
            {
                int c = queue[head], cx = c % cols, cz = c / cols;
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = cx + dx, nz = cz + dz;
                        if (nx < 0 || nz < 0 || nx >= cols || nz >= rows) continue;
                        int n = nz * cols + nx;
                        if (seen[n] || !map.Walkable[n]) continue;
                        seen[n] = true;
                        queue.Add(n);
                    }
            }
            area.Spots.Clear();
            foreach (int c in queue)
            {
                if (!map.Walkable[c]) continue;                 // a player's own cell may be a slope edge
                int cx = c % cols, cz = c / cols;
                float h = (map.Height(cx, cz) + map.Height(cx + 1, cz) + map.Height(cx, cz + 1) + map.Height(cx + 1, cz + 1)) * 0.25f;
                area.Spots.Add(new Vector3(origin.X + map.MinX + (cx + 0.5f) * map.CellSize, origin.Y + h, origin.Z + map.MinZ + (cz + 0.5f) * map.CellSize));
            }
        }
    }
}
