using System;
using System.Collections.Generic;
using Crucible;
using Crucible.AI;

namespace Crucible.Scripts
{
    // Run: Run.ps1 -Probe EnemyGraphMovesProbe -Label EnemyGraphMoves -TimeoutSeconds 240
    // Stage 3: the behaviour graph uses the EnemyData's moves (Assets/Scripts/AI/EnemyMoveNodes.cs).
    // EnemyData.Behaviour puts its graph on the enemy; Use Move uses only the move it names; a
    // Health Below arrow switches state (EnemyGraphMovesProbe.assets/QA Moves.stategraph); the
    // conditions read the enemy; the dropdowns list the moves of the enemies using the graph.
    public sealed class EnemyGraphMovesProbe : EntityScript
    {
        const ulong MaceGraph = 4968574966415897207UL, CrossbowGraph = 8368320002347871704UL, QAGraph = 9024810977026662152UL;

        MechPlayer player;
        IEnumerator<float> steps;
        float wait;
        int pass, fail;

        public override void OnCreate() { steps = Run(); }

        public override void OnUpdate(float dt)
        {
            if (steps == null || (wait -= dt) > 0f) return;
            try { if (steps.MoveNext()) { wait = steps.Current; return; } }
            catch (Exception ex) { Check(false, ex.ToString()); }
            steps = null;
            Log.Info("[GraphMovesQA] " + pass + " passed; END failures=" + fail);
            System.IO.File.WriteAllText(Environment.GetEnvironmentVariable("CRUCIBLE_QA_RESULT"), fail.ToString());
        }

        void Check(bool ok, string msg)
        {
            if (ok) pass++; else fail++;
            Log.Info("[GraphMovesQA] " + (ok ? "PASS " : "FAIL ") + msg);
        }

        static EnemyMove Move(string name, float damage)
        {
            return new EnemyMove { Name = name, Attack = new WeaponAttack { Melee = true, Reach = 3.5f, Width = 4f, Height = 4f, VerticalReach = 3f },
                                   MaxRange = 4f, Cooldown = 0.1f, Duration = 0.3f, ReleaseAt = 0.5f, FacingAngle = 180f, DamageMultiplier = damage };
        }

        readonly List<string> started = new List<string>();

        IEnumerable<float> Watch(Enemy e, float seconds)
        {
            started.Clear();
            string playing = null;
            float end = Time.ElapsedTime + seconds;
            while (Time.ElapsedTime < end)
            {
                if (player.Health.Current < 50000f) player.Health.SetMaximum(100000, true);
                string name = e.AttackInProgress ? e.CurrentAttackName : null;
                if (name != null && name != playing) started.Add(name);
                playing = name;
                yield return 0f;
            }
        }

        static int Count(List<string> names, string name) { int n = 0; foreach (string s in names) if (s == name) n++; return n; }

        bool Condition(string type, Enemy e, string field = null, string value = null)
        {
            int id = NodeHost.Create(type, (int)e.Entity.Index, (int)e.Entity.Generation);
            if (id == 0) return false;
            if (field != null) NodeHost.SetField(id, field, value);
            bool result = NodeHost.IsTrue(id, 0f, 0, 0) != 0;
            NodeHost.Release(id);
            return result;
        }

        IEnumerator<float> Run()
        {
            yield return 1.2f;
            player = Entity.Find("Player").GetComponent<MechPlayer>();
            player.Health.SetMaximum(100000, true);

            // ---- EnemyData.Behaviour puts its graph on the enemy (it beats the prefab's).
            EnemyData crossbowData = ScriptableObject.Load<EnemyData>("Data/Enemies/Golem Crossbow.asset");
            Check(crossbowData != null && crossbowData.Behaviour != null && crossbowData.Behaviour.Id == CrossbowGraph,
                  "Golem Crossbow's data names its graph (" + (crossbowData != null && crossbowData.Behaviour != null ? crossbowData.Behaviour.Name : "none") + ")");
            StateGraph saved = crossbowData.Behaviour;
            crossbowData.Behaviour = StateGraph.FromAssetId(MaceGraph);
            Entity bow = crossbowData.Prefab.Instantiate(new Vector3(-70f, 1.6f, -46f), Quaternion.Identity);
            yield return 0.3f;                    // its OnCreate (ApplyData) runs a frame after Instantiate
            crossbowData.Behaviour = saved;
            StateGraphAgent bowBrain = bow.GetComponent<StateGraphAgent>();
            Check(bowBrain.Graph != null && bowBrain.Graph.Id == MaceGraph, "a data Behaviour replaces the prefab's graph at spawn (" + bowBrain.Graph + ")");
            Destroy(bow);

            // ---- Dropdowns: the moves of the enemies whose Behaviour is the graph.
            var maceMoves = new List<string>();
            foreach (EnemyData data in ScriptableObject.LoadAll<EnemyData>())
                if (data.Behaviour != null && data.Behaviour.Id == MaceGraph && data.Moves != null)
                    foreach (EnemyMove m in data.Moves) if (m != null && !string.IsNullOrEmpty(m.Name) && !maceMoves.Contains(m.Name)) maceMoves.Add(m.Name);
            string listed = NodeHost.Choices("enemy_use_move", "Move", MaceGraph.ToString());
            var names = new List<string>(listed.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries));
            bool same = names.Count == maceMoves.Count;
            foreach (string n in maceMoves) same &= names.Contains(n);
            Check(names.Count > 0 && same, "Use Move lists the Mace graph's enemies' moves (" + string.Join(", ", names.ToArray()) + ")");
            string everyone = NodeHost.Choices("enemy_use_move", "Move", "123");
            Check(everyone.Split('\n').Length >= names.Count, "a graph no enemy names lists every enemy's moves (" + everyone.Split('\n').Length + ")");
            string phases = NodeHost.Choices("enemy_in_phase", "Phase", "0");
            Check(phases.StartsWith("First"), "In Phase lists First and the phase names (" + phases.Replace("\n", ", ") + ")");
            Check(NodeHost.Choices("enemy_move_ready", "Move", MaceGraph.ToString()) == listed, "Move Ready lists the same moves");

            // ---- A golem running the QA graph: Use Move "Poke" only; below 50% health, "Big" only.
            Prefab fodder = Entity.Find("Combat Test - Sword Fodder").GetComponent<ZooCombatSpawnPad>().enemyPrefab;
            Entity actor = fodder.Instantiate(new Vector3(-55f, 1.6f, -46f), Quaternion.Identity);
            yield return 0.15f;
            Enemy e = actor.GetComponent<Enemy>();
            e.dropChancePercent = 0;
            e.useHordeCoordination = false;
            e.useSpecialCoordinator = false;
            e.SetMaximum(1000f, true);
            PartData fast = e.EquippedWeapon.Copy();
            fast.FireRate = 20f;
            e.EquipWeapon(fast);
            e.SetMoves(new[] { Move("Poke", 1f), Move("Big", 2f) });
            e.Wake();
            FlowFieldAgent legs = actor.GetComponent<FlowFieldAgent>();
            legs.Speed = 0f;
            legs.AngularSpeed = 360f;
            StateGraphAgent brain = actor.GetComponent<StateGraphAgent>();
            brain.Graph = StateGraph.FromAssetId(QAGraph);
            Vector3 at = e.Position + e.Facing * Math.Min(2.5f, e.attackRange);   // inside its Attack Range: it stops to swing
            player.Transform.WorldPosition = new Vector3(at.X, e.Position.Y + 0.6f, at.Z);
            yield return 0.4f;
            Check(brain.Graph != null && brain.Graph.Id == QAGraph && brain.CurrentState == "Poke State", "the QA graph runs (" + brain.CurrentState + ")");

            // The conditions, read straight from the enemy.
            Check(Condition("enemy_move_ready", e, "move", "Big") && !Condition("enemy_move_ready", e, "move", "Nope"),
                  "Move Ready: a ready move passes, an unknown one doesn't");
            Check(Condition("enemy_in_phase", e, "phase", "First") && !Condition("enemy_in_phase", e, "phase", "Rage"), "In Phase: First while in the first phase");
            Check(!Condition("enemy_reloading", e), "Reloading: a sword never reloads");
            Check(!Condition("enemy_magazine_below", e, "percent", "50") && Condition("enemy_magazine_below", e, "percent", "101"),
                  "Magazine Below: no magazine counts as full");
            Check(!Condition("enemy_health_below", e, "percent", "50"), "Health Below 50: not at full health");

            foreach (float t in Watch(e, 4f)) yield return t;
            Check(Count(started, "Poke") >= 3 && Count(started, "Big") == 0,
                  "Use Move uses only the move it names (" + Count(started, "Poke") + " Poke, " + Count(started, "Big") + " Big)");

            e.ApplyDamage(e.CurrentHealth - e.MaximumHealth * 0.4f);
            Check(Condition("enemy_health_below", e, "percent", "50"), "Health Below 50: at 40%");
            yield return 0.6f;
            foreach (float t in Watch(e, 4f)) yield return t;
            Check(brain.CurrentState == "Big State" && Count(started, "Big") >= 3 && Count(started, "Poke") == 0,
                  "the Health Below arrow switches state, and that state's Use Move takes over (" + brain.CurrentState + ": "
                  + Count(started, "Big") + " Big, " + Count(started, "Poke") + " Poke)");

            // Below 20%: Pick Move with Use Move "Poke" (Weight 3) and "Big" (Weight 1), both While Moving.
            // The player stands out of its Attack Range (it never gets "in position", being pinned) but
            // inside both moves' reach: While Moving lets them start anyway.
            Vector3 off = e.Position + e.Facing * 3.2f;
            player.Transform.WorldPosition = new Vector3(off.X, e.Position.Y + 0.6f, off.Z);
            e.ApplyDamage(e.CurrentHealth - e.MaximumHealth * 0.1f);
            yield return 0.6f;
            foreach (float t in Watch(e, 12f)) yield return t;
            int pokes = Count(started, "Poke"), bigs = Count(started, "Big"), total = pokes + bigs;
            Check(brain.CurrentState == "Pick State" && total >= 20 && pokes > total * 0.6f && pokes < total * 0.9f,
                  "Pick Move picks by its children's Weights, 3 : 1 (" + pokes + " Poke, " + bigs + " Big), from 3.2 m (While Moving)");

            // A Use Move naming a move it doesn't have fails (logged once) instead of hanging.
            int bad = NodeHost.Create("enemy_use_move", (int)actor.Index, (int)actor.Generation);
            NodeHost.SetField(bad, "move", "Nope");
            int status = 0;
            for (int i = 0; i < 60 && status == 0; i++) { status = NodeHost.Tick(bad, 1f / 60f); if (status == 0) yield return 0f; }   // past a hit stop
            NodeHost.Release(bad);
            Check(status == (int)Node.Status.Failure, "Use Move with no such move fails at once (" + status + ")");
            Destroy(actor);
            yield return 0f;
            CheckMoveTester();
        }

        // The preview's move tester: Test Move limits it to one move; Use Now plays it at once.
        void CheckMoveTester()
        {
            var data = new EnemyData { AttackRange = 12f, TurnSpeed = 360f, PreviewFarthest = 3f,
                Moves = new[] { Move("Poke", 1f), Move("Big", 2f), Move("Far", 1f) } };
            data.Moves[2].MinRange = 30f;   // never in reach in the preview
            var preview = new EnemyPreview(data);
            preview.TestMove(1);
            for (int i = 0; i < 60 * 6; i++) preview.Tick(1f / 60f);
            Check(preview.Played("Big") >= 3 && preview.Played("Poke") == 0, "preview Test Move: only that move (" + preview.Played("Big") + " Big, " + preview.Played("Poke") + " Poke)");
            preview.TestMove(2, true);
            for (int i = 0; i < 60; i++) preview.Tick(1f / 60f);
            Check(preview.Played("Far") == 1, "preview Use Now: plays it once even out of its range (" + preview.Played("Far") + ")");
            preview.TestMove(-1);
            for (int i = 0; i < 60 * 8; i++) preview.Tick(1f / 60f);
            Check(preview.Played("Poke") >= 2 && preview.Played("Far") == 1, "preview Any move: whichever it can (" + preview.Played("Poke") + " Poke)");
        }
    }
}
