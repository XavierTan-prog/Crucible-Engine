using System;
using System.Collections.Generic;
using Crucible;
using Crucible.AI;

namespace Crucible.Scripts
{
    // Run: Run.ps1 -Probe ShieldBearerProbe -Label ShieldBearer -TimeoutSeconds 240
    // The Shield Bearer (Data/Enemies/Golem Shield Bearer.asset, StateGraphs/Golem Shield Bearer.stategraph):
    // Guard Ally puts it between a crossbow golem and the player, facing the player, shield up; the
    // crossbow's shots go through it and the player's line to the crossbow hits it; a second bearer
    // doesn't stack on the same crossbow; it brawls when the player comes close and fights alone
    // once its crossbow is dead.
    public sealed class ShieldBearerProbe : EntityScript
    {
        const ulong BearerGraph = 6565822997435839205UL;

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
            Log.Info("[ShieldBearerQA] " + pass + " passed; END failures=" + fail);
            System.IO.File.WriteAllText(Environment.GetEnvironmentVariable("CRUCIBLE_QA_RESULT"), fail.ToString());
        }

        void Check(bool ok, string msg)
        {
            if (ok) pass++; else fail++;
            Log.Info("[ShieldBearerQA] " + (ok ? "PASS " : "FAIL ") + msg);
        }

        static Vector3 Flat(Vector3 v) { return new Vector3(v.X, 0f, v.Z); }

        // Metres across the ground from p to the segment a-b, and how far along it (0..1) the nearest point is.
        static float FromLine(Vector3 p, Vector3 a, Vector3 b, out float t)
        {
            Vector3 ab = Flat(b - a), ap = Flat(p - a);
            float length2 = Vector3.Dot(ab, ab);
            t = length2 > 1e-4f ? Math.Max(0f, Math.Min(1f, Vector3.Dot(ap, ab) / length2)) : 0f;
            return Flat(ap - ab * t).Length;
        }

        bool Condition(string type, Enemy e, string field = null, string value = null, string field2 = null, string value2 = null)
        {
            int id = NodeHost.Create(type, (int)e.Entity.Index, (int)e.Entity.Generation);
            if (id == 0) return false;
            if (field != null) NodeHost.SetField(id, field, value);
            if (field2 != null) NodeHost.SetField(id, field2, value2);
            bool result = NodeHost.IsTrue(id, 0f, 0, 0) != 0;
            NodeHost.Release(id);
            return result;
        }

        // Its scripts only exist from the next frame: GetComponent<Enemy>() after a wait.
        static Entity Spawn(EnemyData data, Vector3 at) { return data.Prefab.Instantiate(at, Quaternion.Identity); }

        static void Settle(Enemy e)
        {
            e.dropChancePercent = 0;
            e.SetMaximum(5000f, true);
            e.Wake();
        }

        void PlacePlayer(Vector3 at) { player.Transform.WorldPosition = new Vector3(at.X, at.Y + 0.6f, at.Z); }

        IEnumerator<float> Run()
        {
            yield return 1.2f;
            player = Entity.Find("Player").GetComponent<MechPlayer>();
            player.Health.SetMaximum(100000, true);

            // ---- The asset: its graph, its two moves, its own prefab.
            EnemyData bearerData = ScriptableObject.Load<EnemyData>("Data/Enemies/Golem Shield Bearer.asset");
            EnemyData bowData = ScriptableObject.Load<EnemyData>("Data/Enemies/Golem Crossbow.asset");
            Check(bearerData != null && bearerData.Behaviour != null && bearerData.Behaviour.Id == BearerGraph,
                  "Golem Shield Bearer's Behaviour is its graph (" + (bearerData != null && bearerData.Behaviour != null ? bearerData.Behaviour.Name : "none") + ")");
            Check(bearerData.Moves != null && bearerData.Moves.Length == 2 && bearerData.Moves[0].Name == "Shield Bash"
                  && bearerData.Moves[1].Name == "Raise Shield" && bearerData.Moves[1].Attack is ShieldAbility
                  && ((ShieldAbility)bearerData.Moves[1].Attack).FrontOnly,
                  "its moves: Shield Bash and Raise Shield (a front-only Shield)");
            Check(bearerData.Prefab != null && bearerData.Prefab.Name == "Golem Shield Bearer", "its own prefab (" + (bearerData.Prefab != null ? bearerData.Prefab.Name : "none") + ")");
            string listed = NodeHost.Choices("enemy_use_move", "Move", BearerGraph.ToString());
            Check(listed == "Shield Bash\nRaise Shield", "the graph's Use Move dropdown lists its moves (" + listed.Replace("\n", ", ") + ")");

            // ---- A crossbow, a bearer beside it, the player 14 m in front of the crossbow.
            Vector3 bowAt = new Vector3(-62f, 1.6f, -40f);
            Entity bowBody = Spawn(bowData, bowAt);
            Entity bearerBody = Spawn(bearerData, bowAt + new Vector3(4f, 0f, -2f));
            PlacePlayer(new Vector3(-62f, 1.6f, -26f));
            yield return 0.3f;
            Enemy bow = bowBody.GetComponent<Enemy>(), bearer = bearerBody.GetComponent<Enemy>();
            Settle(bow); Settle(bearer);
            PartData quick = bow.EquippedWeapon.Copy();   // a shot every 0.5 s, so the window sees several
            quick.FireRate = 2f;
            bow.EquipWeapon(quick);
            // No aim spread (in memory, this run only), so a shot that passes the guard can only hit the player.
            WeaponAttack bowShot = bowData.Moves[0].Attack as WeaponAttack;
            float bowSpread = bowShot != null ? bowShot.AimSpread : 0f;
            if (bowShot != null) bowShot.AimSpread = 0f;
            StateGraphAgent brain = bearer.GetComponent<StateGraphAgent>();
            Check(brain.Graph != null && brain.Graph.Id == BearerGraph, "the bearer runs its graph (" + brain.Graph + ")");
            Check(Condition("enemy_ally_to_guard", bearer) && !Condition("enemy_ally_to_guard", bearer, "not", "true"),
                  "Ally To Guard passes with a crossbow nearby (and Not doesn't)");
            Check(!Condition("enemy_ally_to_guard", bow), "a crossbow alone has no ally to guard (the bearer is melee)");

            // 6 s to get into place, then 7 s more in place: the crossbow fires through it meanwhile.
            float health0 = player.Health.Current, healthInPlace = health0;
            bool shieldSeen = false, inLineSeen = false;
            float worst = 0f;
            for (float t = 0f; t < 13f; t += Time.DeltaTime)
            {
                if (t < 6f) healthInPlace = player.Health.Current;
                shieldSeen |= bearer.Shielded;
                if (t > 6f)
                {
                    float along;
                    float off = FromLine(bearer.Position, bow.Position, player.Transform.WorldPosition, out along);
                    worst = Math.Max(worst, off);
                    inLineSeen = true;
                }
                yield return 0f;
            }
            Vector3 toPlayer = Flat(player.Transform.WorldPosition - bearer.Position).Normalized;
            float fromBow = Flat(bearer.Position - bow.Position).Length;
            Check(brain.CurrentState == "Guard" && bearer.IsGuarding && bearer.GuardedAlly == bow && bow.GuardedBy == bearer,
                  "it goes to Guard and claims the crossbow (" + brain.CurrentState + ", " + bearer.CurrentAction + ")");
            float bowToPlayer = Flat(player.Transform.WorldPosition - bow.Position).Length;
            Check(inLineSeen && worst < 1.0f && fromBow > 1.2f && fromBow < bowToPlayer * 0.5f,
                  "it stands in the line from the crossbow to the player, nearer the crossbow (worst " + worst.ToString("0.00") + " m off the line, "
                  + fromBow.ToString("0.00") + " m from the crossbow)");
            Check(Vector3.Dot(bearer.Facing, toPlayer) > 0.8f, "it faces the player (" + Vector3.Dot(bearer.Facing, toPlayer).ToString("0.00") + ")");
            Check(shieldSeen, "it raises its shield while guarding");
            Check(player.Health.Current < healthInPlace, "the crossbow's shots pass through it and hit the player (" + (healthInPlace - player.Health.Current).ToString("0")
                  + " damage while it stood in the line)");

            if (bowShot != null) bowShot.AimSpread = bowSpread;

            // The player's line to the crossbow runs into the bearer first.
            Vector3 eye = player.Transform.WorldPosition + Vector3.Up * 0.4f;
            Vector3 aim = bow.Position + Vector3.Up * 0.4f;
            RaycastHit hit;
            bool blocked = Physics.Raycast(eye, (aim - eye).Normalized, out hit, (aim - eye).Length, LayerMask.All, player.Entity)
                           && CombatHealth.Find(hit.Entity) == bearer;
            Check(blocked, "the player's line to the crossbow hits the bearer first (" + (CombatHealth.Find(hit.Entity) != null ? CombatHealth.Find(hit.Entity).Entity.Name : "nothing") + ")");
            Check(Enemy.LetsAlliedShotsThrough(bearer.Entity) && !Enemy.LetsAlliedShotsThrough(bow.Entity), "enemy shots pass through a guard only");

            // ---- A second bearer doesn't stack on the same crossbow.
            Entity secondBody = Spawn(bearerData, bowAt + new Vector3(-4f, 0f, -2f));
            yield return 0.3f;
            Enemy second = secondBody.GetComponent<Enemy>();
            Settle(second);
            yield return 2.5f;
            StateGraphAgent secondBrain = second.GetComponent<StateGraphAgent>();
            Check(!second.IsGuarding && bow.GuardedBy == bearer && secondBrain.CurrentState == "Fight" && !Condition("enemy_ally_to_guard", second),
                  "a second bearer finds the crossbow taken and fights instead (" + secondBrain.CurrentState + ")");
            Destroy(second.Entity);
            yield return 0.2f;

            // ---- The player walks up to the bearer: it leaves its post to brawl; back off and it returns.
            PlacePlayer(bearer.Position + bearer.Facing * 2f);
            yield return 1.0f;
            Check(brain.CurrentState == "Fight" && !bearer.IsGuarding, "the player within 2.5 m: it fights (" + brain.CurrentState + ")");
            PlacePlayer(new Vector3(-62f, 1.6f, -24f));
            yield return 3.0f;
            Check(brain.CurrentState == "Guard" && bearer.IsGuarding, "the player back beyond 5 m: it guards again (" + brain.CurrentState + ")");

            // ---- The crossbow dies: no ally, so it fights on its own.
            bow.ApplyDamage(bow.CurrentHealth + 10f);
            yield return 1.0f;
            Check(brain.CurrentState == "Fight" && !bearer.IsGuarding && Condition("enemy_ally_to_guard", bearer, "not", "true"),
                  "its crossbow dead: it fights alone (" + brain.CurrentState + ")");
            Destroy(bearer.Entity);
            yield return 0f;
        }
    }
}
