using System;
using System.Collections.Generic;
using Crucible;

namespace Crucible.Scripts
{
    // Run: Run.ps1 -Probe EnemyPhasesProbe -Label EnemyPhases -TimeoutSeconds 240
    // Boss phases (Assets/Scripts/Enemy/EnemyPhases.cs, EnemyData.Phases) and the enemy preview
    // (EnemyPreview.cs, run here without the Editor):
    // 1. A live golem goes through its phases as its health falls: new moves, speed, damage, the
    //    shielded pause, skipping straight to the deepest phase, never going back.
    // 2. The preview: moves are used and hit, the health setting picks the phase, running down
    //    plays each phase's transition.
    public sealed class EnemyPhasesProbe : EntityScript
    {
        public Prefab Projectile;   // Prefabs/Player/Projectile Bolt (EnemyPhasesProbe.fields.json)

        MechPlayer player;
        IEnumerator<float> steps;
        float wait;
        int pass, fail;
        readonly Vector3 site = new Vector3(-55f, 1.2f, -46f);

        public override void OnCreate() { steps = Run(); }

        public override void OnUpdate(float dt)
        {
            if (steps == null || (wait -= dt) > 0f) return;
            try { if (steps.MoveNext()) { wait = steps.Current; return; } }
            catch (Exception ex) { Check(false, ex.ToString()); }
            steps = null;
            Log.Info("[PhasesQA] " + pass + " passed; END failures=" + fail);
            System.IO.File.WriteAllText(Environment.GetEnvironmentVariable("CRUCIBLE_QA_RESULT"), fail.ToString());
        }

        void Check(bool ok, string msg)
        {
            if (ok) pass++; else fail++;
            Log.Info("[PhasesQA] " + (ok ? "PASS " : "FAIL ") + msg);
        }

        static bool Near(float a, float b) { return Math.Abs(a - b) < 1e-3f; }
        static bool Multiple(float total, float each) { return total > 0f && Math.Abs(total / each - Math.Round(total / each)) < 1e-3; }

        float damageTaken;
        IEnumerable<float> Watch(float seconds)
        {
            damageTaken = 0f;
            float last = player.Health.Current;
            float end = Time.ElapsedTime + seconds;
            while (Time.ElapsedTime < end)
            {
                float now = player.Health.Current;
                if (now < last) damageTaken += last - now;
                if (now < 50000f) { player.Health.SetMaximum(100000, true); now = player.Health.Current; }
                last = now;
                yield return 0f;
            }
            float final = player.Health.Current;
            if (final < last) damageTaken += last - final;
        }

        // Takes it down to `percent` of its health.
        static void HurtTo(Enemy e, float percent)
        {
            float want = e.MaximumHealth * percent / 100f;
            if (e.CurrentHealth > want) e.ApplyDamage(e.CurrentHealth - want);
        }

        IEnumerator<float> Run()
        {
            yield return 1.2f;
            player = Entity.Find("Player").GetComponent<MechPlayer>();
            player.Health.SetMaximum(100000, true);
            Entity second = Entity.Find("QA second player");
            if (second != null) second.SetEnabled<PlayerController>(false);
            Entity actor = Entity.Find("Combat Test - Sword Fodder").GetComponent<ZooCombatSpawnPad>()
                .enemyPrefab.Instantiate(site + new Vector3(0f, .4f, 0f), Quaternion.Identity);
            yield return .15f;
            Enemy e = actor.GetComponent<Enemy>();
            e.dropChancePercent = 0;
            e.useHordeCoordination = false;
            e.SetMaximum(1000f, true);
            e.Wake();
            yield return .3f;
            FlowFieldAgent legs = actor.GetComponent<FlowFieldAgent>();
            float walk = legs.Speed;
            float sword = e.EquippedWeapon.Damage * e.weaponDamageMultiplier;

            // No phases: nothing changes as it is hurt.
            HurtTo(e, 90f);
            Check(e.CurrentPhase == 0 && Near(legs.Speed, walk), "no phases: still its first phase at 90%");

            var heavy = new EnemyMove { Name = "Phase Two Swipe", Attack = new WeaponAttack { Melee = true, Reach = 3f, Width = 3f, Height = 4f, VerticalReach = 3f },
                                        MaxRange = 3f, Cooldown = 0.4f, Duration = 0.5f, ReleaseAt = 0.5f, FacingAngle = 60f };
            e.SetMoves(new[] { heavy });
            e.phases = new[]
            {
                new EnemyPhase { Name = "Angry", StartsAtHealthPercent = 75f, SpeedMultiplier = 2f, DamageMultiplier = 2f,
                                 PauseSeconds = 0.6f, ShieldedDuringPause = true },
                new EnemyPhase { Name = "Enraged", StartsAtHealthPercent = 40f, DamageMultiplier = 3f },
                new EnemyPhase { Name = "Last Stand", StartsAtHealthPercent = 15f, SpeedMultiplier = 0.5f },
            };

            HurtTo(e, 80f);
            Check(e.CurrentPhase == 0, "above 75%: still the first phase");
            HurtTo(e, 70f);
            Check(e.CurrentPhase == 1 && e.CurrentPhaseName == "Angry", "at 70%: phase 2 (Angry) starts");
            Check(e.Moves.Count == 1 && e.Moves[0] == heavy, "its moves stay the same (which it uses in a phase is its graph's)");
            Check(Near(legs.Speed, walk * 2f), "it walks twice as fast (" + legs.Speed + " from " + walk + ")");
            Check(e.InPhaseTransition && !e.Entity.IsEnabled<StateGraphAgent>(), "it stands still for the pause (brain off)");
            float before = e.CurrentHealth;
            Check(!e.ApplyDamage(50f) && Near(e.CurrentHealth, before), "shielded during the pause: a hit is refused");
            yield return 0.8f;
            Check(!e.InPhaseTransition && e.Entity.IsEnabled<StateGraphAgent>(), "after the pause: brain back on");
            Check(e.ApplyDamage(1f), "and it can be hurt again");

            // Each hit: the sword x 2 (the phase's Damage Multiplier).
            FlowFieldAgent pinned = legs;
            pinned.Speed = 0f;
            pinned.AngularSpeed = 0f;
            Vector3 facing = e.Facing;
            Vector3 at = e.Position + facing * 2f;
            player.Transform.WorldPosition = new Vector3(at.X, e.Position.Y + 0.6f, at.Z);
            yield return 0.15f;
            foreach (float t in Watch(1.6f)) yield return t;
            Check(Multiple(damageTaken, sword * 2f), "phase 2 hits for the sword x 2 = " + sword * 2f + " (" + damageTaken + ")");

            // One big hit past two thresholds: straight to the deepest.
            HurtTo(e, 10f);
            Check(e.CurrentPhase == 3 && e.CurrentPhaseName == "Last Stand", "a hit from 70% to 10% goes straight to phase 4");
            Check(e.Moves.Count == 1 && e.Moves[0] == heavy, "and still the same moves");
            Check(Near(pinned.Speed, 0f), "speed is scaled from what it was (pinned at 0 here)");

            // Phases only go forward.
            e.SetMaximum(e.MaximumHealth, true);   // full again
            e.ApplyDamage(1f);
            Check(e.CurrentPhase == 3, "healed to full: it stays in its last phase");
            Destroy(actor);
            yield return 0.2f;

            CheckPreview();
        }

        // The preview's simulation, ticked here at 30 frames a second (its drawing does nothing outside the Editor).
        void CheckPreview()
        {
            EnemyData sword = ScriptableObject.Load<EnemyData>("Data/Enemies/Golem Sword.asset");
            var swordPreview = new EnemyPreview(sword);
            for (int i = 0; i < 30 * 30; i++) swordPreview.Tick(1f / 30f);
            Check(swordPreview.Released >= 3 && swordPreview.Hits >= 1, "preview, Golem Sword: swings as the player walks by (" + swordPreview.Released + " swings, " + swordPreview.Hits + " hits)");

            EnemyData crossbow = ScriptableObject.Load<EnemyData>("Data/Enemies/Golem Crossbow.asset");
            var crossbowPreview = new EnemyPreview(crossbow);
            for (int i = 0; i < 30 * 30; i++) crossbowPreview.Tick(1f / 30f);
            Check(crossbowPreview.Released >= 2 && crossbowPreview.Hits >= 1, "preview, Golem Crossbow: its bolts fly and hit (" + crossbowPreview.Released + " shots, " + crossbowPreview.Hits + " hits)");

            // A boss made here: two phases, health set to 30% shows the second.
            var boss = new EnemyData
            {
                AttackRange = 3f, TurnSpeed = 240f, Weapon = sword.Weapon,
                Moves = new[] { new EnemyMove { Name = "Swing", Attack = new WeaponAttack { Melee = true }, Cooldown = 1f },
                                new EnemyMove { Name = "Shoot", Attack = new WeaponAttack { Ranged = true, Bullet = crossbow.Weapon.Bullet },
                                                MaxRange = 15f, Cooldown = 0.8f } },
                Phases = new[]
                {
                    new EnemyPhase { Name = "Two", StartsAtHealthPercent = 50f, PauseSeconds = 1f },
                    new EnemyPhase { Name = "Three", StartsAtHealthPercent = 20f },
                },
                PreviewHealthPercent = 30f,
            };
            var bossPreview = new EnemyPreview(boss);
            for (int i = 0; i < 30 * 20; i++) bossPreview.Tick(1f / 30f);
            Check(bossPreview.Phase == 1 && bossPreview.Released >= 2, "preview: health 30% shows phase 2 and uses its moves (" + bossPreview.Released + ")");
            boss.PreviewHealthRunsDown = true;
            boss.PreviewRunDownSeconds = 10f;
            var running = new EnemyPreview(boss);
            for (int i = 0; i < 30 * 9; i++) running.Tick(1f / 30f);
            Check(running.Transitions == 2 && running.Phase == 2, "preview: running down plays both phase changes (" + running.Transitions + ")");
        }
    }
}
