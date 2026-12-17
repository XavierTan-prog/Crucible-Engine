using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    // Run: Run.ps1 -Probe BulletPatternProbe -Label Bullets -TimeoutSeconds 120
    // The single Bullet asset (Assets/Scripts/Bullets):
    // 1. The example assets (Assets/Data/Bullets, Data/Zoo) load, with their children and steps.
    // 2. Firing (FiringRun): one volley without a pattern; patterns' counts, turns, waits, repeats.
    // 3. Flight (BulletFlight): homing, range, gravity, a sine weave, the boomerang's out-hang-back.
    // 4. In the game: a part with a Bullet fires real MechProjectiles at a dummy target: damage,
    //    child bullets from events, the boomerang hitting again while it hangs, and coming back.
    public sealed class BulletPatternProbe : EntityScript, IWeaponUser
    {
        public Prefab Projectile;   // Prefabs/Player/Projectile Bolt (BulletPatternProbe.fields.json)

        int failures, stage;
        float age, stageAge;
        bool finished;
        Entity dummy;
        int hits;
        float damageTaken;
        BulletVolleys volleys;
        readonly Random random = new Random(7);

        void Check(bool ok, string text)
        {
            if (!ok) failures++;
            Log.Info("[BulletQA] " + (ok ? "PASS " : "FAIL ") + text);
        }

        void Finish()
        {
            finished = true;
            if (dummy != null) { MechCombatTargets.Unregister(dummy); Destroy(dummy); }
            Log.Info("[BulletQA] END failures=" + failures);
            string result = Environment.GetEnvironmentVariable("CRUCIBLE_QA_RESULT");
            if (!string.IsNullOrEmpty(result)) System.IO.File.WriteAllText(result, failures.ToString());
        }

        static Bullet Asset(string path) { return ScriptableObject.Load<Bullet>("Data/" + path + ".asset"); }
        static float Deg(Vector3 a, Vector3 b)
        {
            double d = Math.Max(-1.0, Math.Min(1.0, Vector3.Dot(a.Normalized, b.Normalized)));
            return (float)(Math.Acos(d) * 180.0 / Math.PI);
        }
        static float Yaw(Vector3 d) { return (float)(Math.Atan2(d.X, d.Z) * 180.0 / Math.PI); }

        // ---- 1
        void CheckAssets()
        {
            foreach (string name in new[] { "Bullets/Spiral", "Bullets/Triple Burst", "Bullets/Ring Waves", "Bullets/Cluster Shell",
                                            "Bullets/Homing Pair", "Bullets/Weaver", "Bullets/Sparkler", "Zoo/Zoo Axe Bullet", "Zoo/Zoo Cannon Bullet" })
            {
                Bullet b = Asset(name);
                bool ok = b != null && b.Main != null;
                if (ok && b.Main.UseEvents && b.Main.Events != null)
                    foreach (BulletEvent e in b.Main.Events) if (e.Do == BulletAction.FireChild && b.Child(e.Child) == null) ok = false;
                if (ok && b.Main.UsePattern && b.Main.Steps != null)
                    foreach (PatternStep s in b.Main.Steps) if (s.Do == PatternStepKind.FireChild && b.Child(s.Child) == null) ok = false;
                Check(ok, name + " loads, and every child it names exists");
            }
            Bullet shell = Asset("Bullets/Cluster Shell");
            Check(shell != null && shell.Child("shard") != null && shell.Child("Shard").Count == 10 && shell.Child("Shard").Layout == VolleyLayout.Ring,
                  "a child found by name (any case), with its own settings");
            Bullet spiral = Asset("Bullets/Spiral");
            Check(spiral != null && spiral.Main.UsePattern && spiral.Main.Steps.Length == 5 && spiral.Main.Steps[0].Times == 36
                  && Math.Abs(spiral.Main.Speed - 34f) < 1e-4f && spiral.Main.Tint.B > 0.99f && Math.Abs(spiral.Main.Spread - 30f) < 1e-4f,
                  "values from the file, unwritten ones at their defaults");
            Bullet axe = Asset("Zoo/Zoo Axe Bullet");
            Check(axe != null && axe.Main.UseMovement && axe.Main.ReturnToShooter && axe.Main.SpeedOverLife.Points.Length == 6
                  && Math.Abs(axe.Main.SpeedOverLife.Period - 4f) < 1e-4f, "a curve field loads");
            PartData part = PartData.FindQuiet("zoo_pattern_axe");
            Check(part != null && part.Bullet == axe, "the Zoo's Pattern Axe part fires the Zoo Axe Bullet (shared asset)");
        }

        // ---- 2
        static List<BulletSpawn> Run(Bullet asset, Vector3? target, out float seconds)
        {
            var all = new List<BulletSpawn>();
            var frame = new List<BulletSpawn>();
            var run = new FiringRun(asset, asset.Main, 1);
            seconds = 0f;
            const float dt = 1f / 60f;
            do
            {
                frame.Clear();
                run.Update(dt, Vector3.Zero, new Vector3(0f, 0f, 1f), target, frame);
                all.AddRange(frame);
                seconds += dt;
            } while (!run.Finished && seconds < 20f);
            return all;
        }

        void CheckFiring()
        {
            float seconds;
            var single = Run(new Bullet { Main = new BulletSpec { Count = 5, Spread = 40f } }, new Vector3(10f, 0f, 10f), out seconds);
            Check(single.Count == 5 && seconds < 0.02f, "no pattern: one volley, at once");
            Check(single.Count == 5 && Math.Abs(Yaw(single[2].Direction) - 45f) < 0.5f && Math.Abs(Deg(single[0].Direction, single[4].Direction) - 40f) < 0.5f,
                  "a Spread volley aims at the target, 40 degrees across");

            var spiral = Run(Asset("Bullets/Spiral"), null, out seconds);
            bool turning = spiral.Count == 36;
            for (int i = 1; turning && i < spiral.Count; i++) turning = Math.Abs(Deg(spiral[i - 1].Direction, spiral[i].Direction) - 20f) < 0.5f;
            Check(turning && seconds > 1.3f && seconds < 1.6f, "Spiral: 36 bullets, each 20 degrees round, over 36 x 0.04 s (" + spiral.Count + ", " + seconds.ToString("0.00") + " s)");

            var burst = Run(Asset("Bullets/Triple Burst"), new Vector3(10f, 0f, 10f), out seconds);
            Check(burst.Count == 15 && Math.Abs(Yaw(burst[12].Direction) - 45f) < 0.5f, "Triple Burst: 3 aimed volleys of 5 (" + burst.Count + ")");

            var rings = Run(Asset("Bullets/Ring Waves"), null, out seconds);
            Check(rings.Count == 48 && Math.Abs(Deg(rings[0].Direction, rings[16].Direction) - 11.25f) < 0.5f
                  && Math.Abs(rings[0].Position.Length - 0.4f) < 0.01f, "Ring Waves: 3 rings of 16, each turned 11.25 degrees, 0.4 m out");

            // Turn over seconds: the aim keeps turning while the pattern goes on.
            var gradual = new Bullet { Main = new BulletSpec { Aim = BulletAim.Forward, UsePattern = true, Steps = new[] {
                new PatternStep { Do = PatternStepKind.Turn, Degrees = 90f, OverSeconds = 1f },
                new PatternStep { Do = PatternStepKind.Fire }, new PatternStep { Do = PatternStepKind.Wait, Seconds = 0.5f },
                new PatternStep { Do = PatternStepKind.Fire }, new PatternStep { Do = PatternStepKind.Wait, Seconds = 0.6f },
                new PatternStep { Do = PatternStepKind.Fire } } } };
            var turned = Run(gradual, null, out seconds);
            Check(turned.Count == 3 && Math.Abs(Yaw(turned[0].Direction)) < 3f && Math.Abs(Yaw(turned[1].Direction) - 45f) < 3f
                  && Math.Abs(Yaw(turned[2].Direction) - 90f) < 3f, "Turn over 1 s: 0, 45 and 90 degrees at 0, 0.5 and 1.1 s");

            var forever = new Bullet { Main = new BulletSpec { UsePattern = true, MaxSeconds = 1f, Steps = new[] {
                new PatternStep { Do = PatternStepKind.Repeat, Times = 0 }, new PatternStep { Do = PatternStepKind.Fire },
                new PatternStep { Do = PatternStepKind.Wait, Seconds = 0.25f }, new PatternStep { Do = PatternStepKind.EndRepeat } } } };
            var repeated = Run(forever, null, out seconds);
            Check(repeated.Count == 4 && seconds < 1.1f, "Repeat 0 goes on until Max Seconds (" + repeated.Count + " volleys)");

            var big = new BulletSpec { Size = 1f, Count = 3, Layout = VolleyLayout.Ring };
            var mixed = new Bullet { Main = new BulletSpec(), Children = new[] { new ChildBullet { Name = "Big", Bullet = big } } };
            mixed.Main.UsePattern = true;
            mixed.Main.Steps = new[] { new PatternStep { Do = PatternStepKind.Fire }, new PatternStep { Do = PatternStepKind.FireChild, Child = "Big" } };
            var both = Run(mixed, null, out seconds);
            Check(both.Count == 4 && both[0].Spec == mixed.Main && both[1].Spec == big && both[3].Spec.Size == 1f, "Fire Child fires a child's own volley");
        }

        // ---- 3
        void CheckFlight()
        {
            var target = new Vector3(0f, 0f, 15f);
            var homing = new BulletFlight(Asset("Bullets/Homing Pair"), Asset("Bullets/Homing Pair").Main, Vector3.Zero, new Vector3(1f, 0f, 0f), 14f, 0f, target);
            float nearest = 1e9f;
            for (int i = 0; i < 240 && homing.Step(1f / 60f, target, null); i++) nearest = Math.Min(nearest, (homing.Position - target).Length);
            Check(nearest < 1f, "homing turns onto a target fired 90 degrees off (closest " + nearest.ToString("0.00") + " m)");

            var spec = new BulletSpec { Speed = 22f, Lifetime = 5f };
            var ranged = new BulletFlight(null, spec, Vector3.Zero, new Vector3(0f, 0f, 1f), 22f, 10f, null);
            while (ranged.Step(1f / 60f, null, null)) { }
            Check(Math.Abs(ranged.Position.Z - 10f) < 0.5f, "the weapon's 10 m range ends it (" + ranged.Position.Z.ToString("0.0") + ")");

            var falling = new BulletFlight(null, new BulletSpec { Speed = 10f, Gravity = 9.8f, Lifetime = 1f }, Vector3.Zero, new Vector3(0f, 0f, 1f), 10f, 0f, null);
            float t = 0f;
            while (falling.Step(1f / 60f, null, null)) t += 1f / 60f;
            Check(falling.Position.Y < -4f && t > 0.95f && t < 1.05f, "gravity pulls it down, Lifetime ends it at 1 s");

            Bullet weaver = Asset("Bullets/Weaver");
            var weave = new BulletFlight(weaver, weaver.Main, Vector3.Zero, new Vector3(0f, 0f, 1f), 20f, 0f, null);
            float widest = 0f;
            for (int i = 0; i < 90 && weave.Step(1f / 60f, null, null); i++) widest = Math.Max(widest, Math.Abs(weave.Position.X));
            Check(widest > 0.3f && widest < 4f && weave.Position.Z > 20f, "Weaver weaves side to side as it flies on (" + widest.ToString("0.00") + " m)");

            // The boomerang: out ~23 m, hangs, then flies back to whoever threw it and is caught.
            Bullet axe = Asset("Zoo/Zoo Axe Bullet");
            var home = new Vector3(3f, 0f, 0f);   // the thrower stepped aside meanwhile
            var boomerang = new BulletFlight(axe, axe.Main, Vector3.Zero, new Vector3(0f, 0f, 1f), axe.Main.Speed, 32f, null);
            float far = 0f, hangStart = 0f, hangEnd = 0f, clock = 0f;
            Vector3 last = Vector3.Zero;
            while (boomerang.Step(1f / 60f, null, home) && clock < 5f)
            {
                clock += 1f / 60f;
                far = Math.Max(far, boomerang.Position.Z);
                bool still = (boomerang.Position - last).Length < 1e-3f;
                if (still && hangStart == 0f) hangStart = clock;
                if (!still && hangStart > 0f && hangEnd == 0f) hangEnd = clock;
                last = boomerang.Position;
            }
            Check(far > 22f && far < 25f, "boomerang: out about 23 m (" + far.ToString("0.0") + ")");
            Check(hangStart > 0.8f && hangEnd - hangStart > 1.3f, "it hangs about 1.5 s (" + hangStart.ToString("0.00") + " to " + hangEnd.ToString("0.00") + " s)");
            Check(boomerang.Caught && (boomerang.Position - home).Length < 2f, "it comes back to the thrower where it is now, and is caught");
        }

        // ---- 4
        PartData Weapon(Bullet bullet)
        {
            return new PartData { Id = "QA bullet", Name = "QA bullet", Kind = MechPartKind.Arm, Attack = MechAttackType.Projectile,
                                  Damage = 5f, RangeGolems = 40f / PartData.MetresPerGolem, ProjectileSpeed = 30f, ProjectileSize = .2f, Bullet = bullet };
        }

        void FireAt(Bullet bullet, float distance)
        {
            hits = 0;
            damageTaken = 0f;
            dummy.Transform.WorldPosition = Entity.Transform.WorldPosition + new Vector3(0f, 1.5f, distance);
            Vector3 muzzle = Entity.Transform.WorldPosition + Vector3.Up * 1.5f;
            Vector3 aim = dummy.Transform.WorldPosition;
            bool fired = WeaponShots.Fire(this, new MechWeapon(Weapon(bullet)), Projectile, muzzle, (aim - muzzle).Normalized, aim, 1, 1f, random);
            Check(fired, "the weapon fires its Bullet");
        }

        public override void OnCreate() { volleys = new BulletVolleys(Entity); }

        public override void OnUpdate(float deltaTime)
        {
            if (finished) return;
            age += deltaTime;
            stageAge += deltaTime;
            volleys.Update(deltaTime);
            if (age > 100f) { Check(false, "timed out in stage " + stage); Finish(); return; }
            switch (stage)
            {
                case 0:
                    if (age < 1f) return;
                    CheckAssets();
                    CheckFiring();
                    CheckFlight();
                    if (Projectile == null) { Check(false, "the probe has its Projectile prefab"); Finish(); return; }
                    // High in the air, so nothing else in the Zoo is near.
                    Entity.Transform.WorldPosition = new Vector3(0f, 60f, 0f);
                    dummy = Projectile.Instantiate(new Vector3(0f, 61.5f, 10f), Quaternion.LookRotation(new Vector3(0f, 0f, 1f), Vector3.Up));
                    MechCombatTargets.Register(dummy, (amount, from) => { hits++; damageTaken += amount; }, 0f);
                    stage = 1; stageAge = 0f;
                    return;
                case 1:
                    if (stageAge < 0.3f) return;
                    FireAt(Asset("Bullets/Triple Burst"), 10f);
                    stage = 2; stageAge = 0f;
                    return;
                case 2:
                    if (stageAge < 2.5f) return;
                    Check(volleys.Count == 0, "Triple Burst: the firing ended");
                    Check(hits == 3 && Math.Abs(damageTaken - 15f) < 1e-3f, "the middle bullet of each spread hits, for the part's 5 damage (" + hits + " hits, " + damageTaken + ")");
                    FireAt(Asset("Bullets/Cluster Shell"), 8f);
                    stage = 3; stageAge = 0f;
                    return;
                case 3:
                    if (stageAge < 2f) return;
                    Check(hits >= 2, "Cluster Shell: the shell hits and the shards it bursts into hit too (" + hits + ")");
                    FireAt(Asset("Zoo/Zoo Axe Bullet"), 23.5f);   // where the boomerang hangs
                    stage = 4; stageAge = 0f;
                    return;
                case 4:
                    if (stageAge < 4.5f) return;
                    Check(hits >= 3, "boomerang: it keeps hitting a target where it hangs, every 0.5 s (" + hits + " hits)");
                    FireAt(Asset("Zoo/Zoo Axe Bullet"), 12f);
                    stage = 5; stageAge = 0f;
                    return;
                case 5:
                    if (stageAge < 4.5f) return;
                    Check(hits == 2, "boomerang: a target on its path is hit going out and coming back (" + hits + ")");
                    Finish();
                    return;
            }
        }

        // ---- IWeaponUser: just enough for projectile weapons
        Vector3 IWeaponUser.AttackOrigin { get { return Entity.Transform.WorldPosition + Vector3.Up * .5f; } }
        Vector3 IWeaponUser.AttackFacing { get { return new Vector3(0f, 0f, 1f); } }
        bool IWeaponUser.SupportsLastingEffects { get { return false; } }
        BulletVolleys IWeaponUser.Volleys { get { return volleys; } }
        MechCombatTargets.Target IWeaponUser.FindWeaponTarget(Vector3 origin, float range, MechCombatTargets.Target preferred,
                                                              List<MechCombatTargets.Target> excluded)
        {
            MechCombatTargets.Target found = dummy != null ? MechCombatTargets.Owning(dummy) : null;
            return found != null && (found.AimPosition - origin).Length <= range ? found : null;
        }
        bool IWeaponUser.HasWeaponLine(Vector3 origin, Vector3 point) { return true; }
        float IWeaponUser.HitWithWeapon(MechCombatTargets.Target target, float damage, Vector3 origin, MechHitKind kind, Vector3 direction) { return 0f; }
        void IWeaponUser.ResolveWeaponBox(MechWeapon weapon, Vector3 origin, Vector3 forward, float reach, float width,
                                          float damage, float splashRadius, float splashDamage) {}
        void IWeaponUser.Heal(float amount) {}
        bool IWeaponUser.StartHookPull(MechWeapon weapon, HookMechanic hook, Vector3 point) { return false; }
        bool IWeaponUser.StartDamageBlock(MechWeapon weapon, float seconds) { return false; }
        bool IWeaponUser.StartRockSweep(MechWeapon weapon, RockRingMechanic ring, float damage) { return false; }
        bool IWeaponUser.StartPunchCombo(MechWeapon weapon, PunchComboMechanic combo, Vector3 direction, float damageScale) { return false; }
    }
}
