/*************************************************************************
* \file:         LiberationObjective.cs
* \author:       Jean David Vidal Cruzado
* \par:          Email: jeandavidvidal.c@digipen.edu
* \date          29 November 2026
* \version       1.0
* \brief         Liberation's objective: a global kill counter. Once enough
*                enemies are killed the area is liberated and the extract
*                opens. Put it on the same entity as the SubLevelGenerator.
*
* \details
*    The GDD's M3 Liberation ("global enemy % counter that ticks up when
*    players kill enemies"; Kills count 200; states Waiting -> Holding ->
*    Complete; no grace, no fail - the walled map is the whole objective
*    area, so the players are always inside it). Unity's M2 EliminationZone
*    counted each camp wave enemy's spawn cost instead; here every enemy
*    killed counts 1.
*      Waiting  until the level is built (generator.ChunksReady);
*      Holding  every enemy that dies counts (Enemy.All, each counted
*               once: a dead golem stays as a corpse for a while);
*               enemies already dead when it starts don't count;
*      Complete at killsRequired: stays, and the extract opens
*               (MissionController, through MissionObjectives).
*    A new map (Generate) starts it again from 0.
*    HUD (Mission HUD box): "Liberate the area (37%)" and
*    "Enemies killed: 74 / 200"; the bar fills blue, green when done.
*    Hooks: Started, KillCounted(kills), Liberated; Kills, KillsRequired,
*    Remaining, Progress, HasStarted, IsComplete, BuildCount.
*
* \history
*    -v1.0       new: the GDD's kill counter
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.@Scripts
{
    public sealed class LiberationObjective : EntityScript, IMissionObjective
    {
        public int killsRequired = 200;         // GDD: Kills count 200

        public event Action Started;
        public event Action<int> KillCounted;   // kills so far
        public event Action Liberated;

        public int Kills { get; private set; }
        public int KillsRequired { get { return Math.Max(1, killsRequired); } }
        public int Remaining { get { return Math.Max(0, KillsRequired - Kills); } }
        public float Progress { get { return Math.Min(1f, (float)Kills / KillsRequired); } }
        public bool HasStarted { get; private set; }
        public bool IsComplete { get; private set; }
        public int BuildCount { get; private set; }

        private SubLevelGenerator generator;
        private int builtFor = -1;
        private bool warnedNoGenerator;
        // Enemies already counted (or dead before the start), by entity: a corpse stays in Enemy.All.
        private readonly Dictionary<ulong, bool> counted = new Dictionary<ulong, bool>();
        private float pruneTimer;

        public override void OnCreate() { MissionObjectives.Register(Entity, this); }
        public override void OnDestroy() { MissionObjectives.Unregister(this); }

        // --- IMissionObjective: the Mission HUD's lines and bar ----------------- //
        public string Title
        {
            get { return "Liberate the area  (" + (int)Math.Floor(Progress * 100f) + "%)"; }
        }
        public string Detail
        {
            get { return HasStarted ? "Enemies killed: " + Kills + " / " + KillsRequired : "Clear the area of the Aunocracy"; }
        }
        public bool ShowBar { get { return HasStarted && !IsComplete; } }
        public float BarProgress { get { return Progress; } }
        public HoldZoneState BarState { get { return IsComplete ? HoldZoneState.Complete : HasStarted ? HoldZoneState.Holding : HoldZoneState.Waiting; } }

        public override void OnUpdate(float deltaTime)
        {
            if (generator == null)
            {
                generator = Entity.GetComponent<SubLevelGenerator>();
                if (generator == null)
                {
                    if (!warnedNoGenerator) Log.Warning("LiberationObjective: put it on the entity with the SubLevelGenerator");
                    warnedNoGenerator = true;
                    return;
                }
            }
            if (!generator.ChunksReady) return;
            if (generator.Generation != builtFor) Begin();
            if (IsComplete) return;

            foreach (Enemy enemy in Enemy.All)
            {
                if (enemy == null || !enemy.IsDead) continue;
                ulong key = Key(enemy.Entity);
                if (counted.ContainsKey(key)) continue;
                counted[key] = true;
                Kills++;
                if (KillCounted != null) KillCounted(Kills);
                if (Kills >= KillsRequired) { Finish(); return; }
            }

            pruneTimer -= deltaTime;
            if (pruneTimer <= 0f) { pruneTimer = 5f; Prune(); }
        }

        // A new map: from 0, the enemies already dead don't count.
        private void Begin()
        {
            builtFor = generator.Generation;
            BuildCount++;
            Kills = 0;
            IsComplete = false;
            counted.Clear();
            foreach (Enemy enemy in Enemy.All)
                if (enemy != null && enemy.IsDead) counted[Key(enemy.Entity)] = true;
            HasStarted = true;
            Log.Info("LiberationObjective: liberate the area - " + KillsRequired + " kills");
            if (Started != null) Started();
        }

        private void Finish()
        {
            IsComplete = true;
            Log.Info("LiberationObjective: the area is liberated (" + Kills + " kills)");
            if (Liberated != null) Liberated();
        }

        // Forget corpses that are gone (destroyed entities leave Enemy.All).
        private void Prune()
        {
            if (counted.Count == 0) return;
            Dictionary<ulong, bool> alive = new Dictionary<ulong, bool>();
            foreach (Enemy enemy in Enemy.All) if (enemy != null) alive[Key(enemy.Entity)] = true;
            List<ulong> gone = new List<ulong>();
            foreach (KeyValuePair<ulong, bool> pair in counted) if (!alive.ContainsKey(pair.Key)) gone.Add(pair.Key);
            foreach (ulong key in gone) counted.Remove(key);
        }

        private static ulong Key(Entity e)
        {
            return ((ulong)e.Generation << 32) | e.Index;
        }
    }
}
