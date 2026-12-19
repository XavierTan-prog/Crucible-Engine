using System;
using System.Collections.Generic;
using Crucible;

namespace Crucible.Scripts
{
    // Run: Run.ps1 -Probe EnemyAbilitiesProbe -Label EnemyAbilities -TimeoutSeconds 300
    // The move types of Assets/Scripts/Enemy/EnemyAbilities.cs and the combo (EnemyMoves.cs), on a live
    // golem (the Zoo's Sword Fodder, its sword's damage), and a phase's Opening; then the preview of a
    // boss using all of them (EnemyPreview.cs, without the Editor).
    public sealed class EnemyAbilitiesProbe : EntityScript
    {
        public Prefab Projectile;   // Prefabs/Player/Projectile Bolt (EnemyAbilitiesProbe.fields.json)

        MechPlayer player;
        IEnumerator<float> steps;
        float wait;
        int pass, fail;
        readonly Vector3 site = new Vector3(-55f, 1.2f, -46f);

        public override void OnCreate() { steps = Run(); }

        // Stands in for a graph whose moves start wherever it stands (While Moving): the golem is
        // pinned, so it never walks into its Attack Range itself.
        Enemy driven;

        public override void OnUpdate(float dt)
        {
            if (driven != null && driven.IsReady && !driven.AttackInProgress) driven.TryAttack();
            if (steps == null || (wait -= dt) > 0f) return;
            try { if (steps.MoveNext()) { wait = steps.Current; return; } }
            catch (Exception ex) { Check(false, ex.ToString()); }
            steps = null;
            Log.Info("[AbilitiesQA] " + pass + " passed; END failures=" + fail);
            System.IO.File.WriteAllText(Environment.GetEnvironmentVariable("CRUCIBLE_QA_RESULT"), fail.ToString());
        }

        void Check(bool ok, string msg)
        {
            if (ok) pass++; else fail++;
            Log.Info("[AbilitiesQA] " + (ok ? "PASS " : "FAIL ") + msg);
        }

        static bool Near(float a, float b, float within = 0.05f) { return Math.Abs(a - b) <= within * Math.Max(1f, Math.Abs(b)); }
        static float FlatDistance(Vector3 a, Vector3 b) { return new Vector3(a.X - b.X, 0f, a.Z - b.Z).Length; }

        readonly List<string> started = new List<string>();
        float damageTaken;

        // Watches for `seconds`: what it plays (each new move or combo step, by name) and the damage taken.
        IEnumerable<float> Watch(Enemy e, float seconds)
        {
            started.Clear();
            damageTaken = 0f;
            string playing = null;
            float last = player.Health.Current;
            float end = Time.ElapsedTime + seconds;
            while (Time.ElapsedTime < end)
            {
                float now = player.Health.Current;
                if (now < last) damageTaken += last - now;
                if (now < 50000f) { player.Health.SetMaximum(100000, true); now = player.Health.Current; }
                last = now;
                string name = e.AttackInProgress ? e.CurrentAttackName : null;
                if (name != null && name != playing) started.Add(name);
                playing = name;
                yield return 0f;
            }
            float final = player.Health.Current;
            if (final < last) damageTaken += last - final;
        }

        // The player this many metres in front of the golem.
        IEnumerable<float> Stand(Enemy e, float distance)
        {
            Vector3 at = e.Position + e.Facing * distance;
            player.Transform.WorldPosition = new Vector3(at.X, e.Position.Y + 0.6f, at.Z);
            yield return 0.15f;
        }

        static EnemyMove Move(string name, EnemyAttack attack, float maxRange, float cooldown, float duration = 0.5f, float releaseAt = 0.6f)
        {
            return new EnemyMove { Name = name, Attack = attack, MaxRange = maxRange, Cooldown = cooldown, Duration = duration, ReleaseAt = releaseAt,
                                   FacingAngle = 180f };
        }

        static ComboStep Step(string name, EnemyAttack attack, float damage)
        {
            return new ComboStep { Name = name, Attack = attack, Duration = 0.4f, ReleaseAt = 0.5f, DamageMultiplier = damage };
        }

        static WeaponAttack Swipe() { return new WeaponAttack { Melee = true, Reach = 3.5f, Width = 4f, Height = 4f, VerticalReach = 3f }; }

        IEnumerator<float> Run()
        {
            yield return 1.2f;
            player = Entity.Find("Player").GetComponent<MechPlayer>();
            player.Health.SetMaximum(100000, true);
            Entity second = Entity.Find("QA second player");
            if (second != null) second.SetEnabled<PlayerController>(false);
            Prefab fodder = Entity.Find("Combat Test - Sword Fodder").GetComponent<ZooCombatSpawnPad>().enemyPrefab;
            Entity actor = fodder.Instantiate(site + new Vector3(0f, .4f, 0f), Quaternion.Identity);
            yield return .15f;
            Enemy e = actor.GetComponent<Enemy>();
            driven = e;
            e.dropChancePercent = 0;
            e.useHordeCoordination = false;
            e.useSpecialCoordinator = false;
            e.SetMaximum(100000f, true);
            e.Wake();
            yield return .3f;
            FlowFieldAgent legs = actor.GetComponent<FlowFieldAgent>();
            legs.Speed = 0f;
            legs.AngularSpeed = 0f;
            float sword = e.EquippedWeapon.Damage * e.weaponDamageMultiplier;

            // ---- Combo: swipe, swipe x2, slam x3 - one after another, each its own damage.
            var combo = new ComboAttack { Steps = new[] { Step("One", Swipe(), 1f), Step("Two", Swipe(), 2f), Step("Three", new SlamAttack { Radius = 4f }, 3f) } };
            e.SetMoves(new[] { Move("Combo", combo, 3f, 30f) });
            foreach (float t in Stand(e, 2f)) yield return t;
            foreach (float t in Watch(e, 2.5f)) yield return t;
            Check(string.Join(",", started.ToArray()) == "One,Two,Three", "a combo plays its steps in order (" + string.Join(", ", started.ToArray()) + ")");
            Check(Near(damageTaken, 6f * sword, 0.01f), "each step its own damage: sword x (1 + 2 + 3) = " + 6f * sword + " (" + damageTaken + ")");

            // ---- Ground Slam at the target's feet.
            e.SetMoves(new[] { Move("Stomp", new SlamAttack { Radius = 3f, AtTarget = true }, 12f, 30f, 0.6f, 0.8f) });
            foreach (float t in Stand(e, 7f)) yield return t;
            Vector3 feet = player.Transform.WorldPosition;
            foreach (float t in Watch(e, 1.2f)) yield return t;
            Check(started.Count == 1 && FlatDistance(e.CircleCentre, feet) < 0.6f, "a slam at the target: its circle at the player's feet");
            Check(Near(damageTaken, sword, 0.01f), "the slam hits for the sword's damage (" + damageTaken + ")");
            // ... and one the player is outside of misses.
            e.SetMoves(new[] { Move("Small Stomp", new SlamAttack { Radius = 1f, AtTarget = false }, 12f, 30f, 0.6f, 0.8f) });
            foreach (float t in Stand(e, 7f)) yield return t;
            foreach (float t in Watch(e, 1.2f)) yield return t;
            Check(started.Count == 0 && damageTaken == 0f, "a slam round itself is not used with the player outside its circle");

            // ---- Charge: dashes into the player 5 m away.
            Vector3 before = e.Position;
            e.SetMoves(new[] { Move("Charge", new ChargeAttack { Speed = 12f, DashSeconds = 0.75f, HitRadius = 0.8f, KnockbackSpeed = 0f, RecoverySeconds = 0.3f }, 9f, 30f, 0.5f, 1f) });
            foreach (float t in Stand(e, 5f)) yield return t;
            foreach (float t in Watch(e, 2.5f)) yield return t;
            Check(started.Count == 1 && FlatDistance(e.Position, before) > 2f, "a charge dashes forward (" + FlatDistance(e.Position, before).ToString("0.0") + " m)");
            Check(Near(damageTaken, sword, 0.01f), "the charge hits for the sword's damage once (" + damageTaken + ")");
            Check(!e.Charging && e.SpinnerStage == Enemy.SpinnerPhase.Idle, "and the charge is over");

            // ---- Leap: jumps to 2 m short of the player 10 m away and lands with a slam.
            before = e.Position;
            e.SetMoves(new[] { Move("Leap", new LeapAttack { StopShort = 2f, AirSeconds = 0.7f, Height = 3f, LandingRadius = 3f }, 14f, 30f, 0.4f, 1f) });
            foreach (float t in Stand(e, 10f)) yield return t;
            Vector3 landingFor = player.Transform.WorldPosition;
            foreach (float t in Watch(e, 2.5f)) yield return t;
            float leapt = FlatDistance(e.Position, before);
            Check(started.Count == 1 && leapt > 5f && FlatDistance(e.Position, landingFor) < 4f, "a leap lands near the player (" + leapt.ToString("0.0") + " m)");
            Check(Near(damageTaken, sword, 0.01f), "the landing slam hits (" + damageTaken + ")");

            // ---- Teleport: behind the player.
            before = e.Position;
            e.SetMoves(new[] { Move("Blink", new TeleportAttack { Place = TeleportPlace.BehindTarget, Distance = 3f }, 14f, 30f, 0.3f, 1f) });
            foreach (float t in Stand(e, 8f)) yield return t;
            Vector3 playerAt = player.Transform.WorldPosition;
            foreach (float t in Watch(e, 1f)) yield return t;
            float fromPlayer = FlatDistance(e.Position, playerAt);
            Check(started.Count == 1 && FlatDistance(e.Position, before) > 3f && fromPlayer > 1.5f && fromPlayer < 5f,
                  "a teleport puts it about 3 m from the player (" + fromPlayer.ToString("0.0") + " m, moved " + FlatDistance(e.Position, before).ToString("0.0") + " m)");
            Vector3 look = new Vector3(playerAt.X - e.Position.X, 0f, playerAt.Z - e.Position.Z).Normalized;
            Check(Vector3.Dot(look, e.Facing) > 0.9f, "and it faces the player");

            // ---- Summon: two at a time, at most three alive.
            var summon = new SummonAttack { Enemy = fodder, Count = 2, Radius = 4f, MaxAlive = 3 };
            e.SetMoves(new[] { Move("Call", summon, 14f, 1f, 0.3f, 0.5f) });
            foreach (float t in Stand(e, 6f)) yield return t;
            foreach (float t in Watch(e, 0.6f)) yield return t;
            int first = e.SummonsAlive(summon);
            foreach (float t in Watch(e, 2.5f)) yield return t;
            int capped = e.SummonsAlive(summon);
            e.SetMoves(new[] { Move("Poke", Swipe(), 3f, 30f) });   // no more summoning
            Check(first == 2, "a summon calls two (" + first + ")");
            Check(capped == 3, "and never more than three alive (" + capped + ")");
            foreach (Enemy called in new List<Enemy>(Enemy.All)) if (called != e && called.Entity.IsAlive) Destroy(called.Entity);
            yield return 0.2f;
            Check(e.SummonsAlive(summon) == 0, "its summons gone: none counted");

            // ---- Shield: all round, then front only.
            e.SetMoves(new[] { Move("Guard", new ShieldAbility { Seconds = 1.5f }, 14f, 30f, 0.2f, 0.5f) });
            foreach (float t in Stand(e, 4f)) yield return t;
            foreach (float t in Watch(e, 0.5f)) yield return t;
            float health = e.CurrentHealth;
            Check(e.Shielded && !e.ApplyDamage(10f) && e.CurrentHealth == health, "a shield refuses a hit");
            yield return 1.5f;
            Check(!e.Shielded && e.ApplyDamage(10f), "and it ends on time");
            e.SetMoves(new[] { Move("Front Guard", new ShieldAbility { Seconds = 3f, FrontOnly = true, FrontAngle = 70f }, 14f, 30f, 0.2f, 0.5f) });
            foreach (float t in Watch(e, 0.5f)) yield return t;
            health = e.CurrentHealth;
            e.ApplyMeleeHit(10f, e.Facing * -1f, Vector3.Zero, 0f);   // pushed back: hit from in front
            Check(e.Shielded && e.CurrentHealth == health, "a front shield blocks a hit from in front");
            e.ApplyMeleeHit(10f, e.Facing, Vector3.Zero, 0f);         // pushed forward: hit from behind
            Check(e.CurrentHealth < health, "... but not one from behind");
            yield return 3f;

            // ---- The weapon sets the pace, as for the player: Fire Rate, Magazine, Reload.
            PartData minigunPart = PartData.Find("minigun"), crossbowPart = PartData.Find("small_crossbow"), swordPart = e.EquippedWeapon;
            legs.AngularSpeed = 360f;

            // A Minigun (10 a second, 50 rounds, 2 s reload): one use empties the magazine, then it reloads.
            e.EquipWeapon(minigunPart);
            e.SetMoves(new[] { Move("Spray", new WeaponAttack { Ranged = true, Projectile = Projectile }, 30f, 0.1f, 0.3f, 0.5f) });
            foreach (float t in Stand(e, 8f)) yield return t;
            int shotsBefore = e.MoveShots, firstBurst = -1;
            float burstStart = -1f, burstEnd = -1f, nextShotAt = -1f;
            bool moved = false, sawReload = false;
            float limit = Time.ElapsedTime + 12f;
            while (Time.ElapsedTime < limit && nextShotAt < 0f)
            {
                int fired = e.MoveShots - shotsBefore;
                if (fired > 0 && burstStart < 0f) burstStart = Time.ElapsedTime;
                if (!moved && fired >= 5)
                {
                    // Step to its side mid-burst: the rest of the shots follow.
                    Vector3 side = Vector3.Cross(Vector3.Up, e.Facing).Normalized;
                    Vector3 to = e.Position + side * 8f;
                    player.Transform.WorldPosition = new Vector3(to.X, e.Position.Y + 0.6f, to.Z);
                    moved = true;
                }
                if (firstBurst < 0 && burstStart > 0f && !e.AttackInProgress) { firstBurst = fired; burstEnd = Time.ElapsedTime; sawReload = e.Reloading; }
                if (firstBurst >= 0 && fired > firstBurst) nextShotAt = Time.ElapsedTime;
                yield return 0f;
            }
            Check(firstBurst == 50, "a Minigun move empties its 50-round magazine in one use (" + firstBurst + ")");
            Check(burstEnd - burstStart >= 4.6f, "... at its Fire Rate, 10 a second (" + (burstEnd - burstStart) + " s)");
            Check(sawReload, "... then it reloads");
            Check(nextShotAt - burstEnd >= 1.9f, "... and fires again only after the 2 s reload (" + (nextShotAt - burstEnd) + " s)");
            Vector3 toPlayer = new Vector3(player.Transform.WorldPosition.X - e.Position.X, 0f, player.Transform.WorldPosition.Z - e.Position.Z).Normalized;
            Check(Vector3.Dot(toPlayer, e.Facing) > 0.7f, "... and it turns to follow the target while firing (facing dot " + Vector3.Dot(toPlayer, e.Facing) + ")");

            // A Crossbow (one round, 1.2 s reload, 0.6 a second): one shot per use, paced by the weapon.
            e.EquipWeapon(crossbowPart);
            e.SetMoves(new[] { Move("Bolt", new WeaponAttack { Ranged = true, Projectile = Projectile }, 30f, 0.1f, 0.3f, 0.5f) });
            foreach (float t in Stand(e, 8f)) yield return t;
            var boltTimes = new List<float>();
            int boltsBefore = e.MoveShots;
            float boltLimit = Time.ElapsedTime + 6f;
            while (Time.ElapsedTime < boltLimit)
            {
                if (e.MoveShots - boltsBefore > boltTimes.Count) boltTimes.Add(Time.ElapsedTime);
                yield return 0f;
            }
            float shortest = float.MaxValue;
            for (int i = 1; i < boltTimes.Count; i++) shortest = Math.Min(shortest, boltTimes[i] - boltTimes[i - 1]);
            Check(boltTimes.Count >= 3 && shortest >= 1.6f, "a Crossbow fires one bolt per use, at most 0.6 a second (" + boltTimes.Count + " bolts, closest " + shortest + " s apart)");

            // A sword (0.7 a second): swings wait for its Fire Rate, whatever the move's Cooldown.
            e.EquipWeapon(swordPart);
            e.SetMoves(new[] { Move("Chop", Swipe(), 4f, 0.1f, 0.3f, 0.5f) });
            foreach (float t in Stand(e, 2.5f)) yield return t;
            var swingTimes = new List<float>();
            int swingsBefore = e.Releases;
            float swingLimit = Time.ElapsedTime + 5f;
            while (Time.ElapsedTime < swingLimit)
            {
                if (e.Releases - swingsBefore > swingTimes.Count) swingTimes.Add(Time.ElapsedTime);
                if (player.Health.Current < 50000f) player.Health.SetMaximum(100000, true);
                yield return 0f;
            }
            float closest = float.MaxValue;
            for (int i = 1; i < swingTimes.Count; i++) closest = Math.Min(closest, swingTimes[i] - swingTimes[i - 1]);
            Check(swingTimes.Count >= 2 && closest >= 1.4f, "sword swings wait for its Fire Rate, 0.7 a second (" + swingTimes.Count + " swings, closest " + closest + " s apart)");
            legs.AngularSpeed = 0f;
            e.SetMoves(new[] { Move("Poke", Swipe(), 3f, 30f) });
            yield return 0.5f;

            // ---- A phase's Opening: played as the phase starts, whatever the range.
            e.SetMoves(new[] { Move("Poke", Swipe(), 3f, 30f) });
            e.phases = new[] { new EnemyPhase { Name = "Roar", StartsAtHealthPercent = 50f, Opening = new[] { Step("Opening Slam", new SlamAttack { Radius = 12f }, 1f) } } };
            foreach (float t in Stand(e, 8f)) yield return t;   // out of the Poke's reach
            e.ApplyDamage(e.CurrentHealth - e.MaximumHealth * 0.4f);
            foreach (float t in Watch(e, 1.5f)) yield return t;
            Check(e.CurrentPhase == 1 && started.Count >= 1 && started[0] == "Opening Slam", "a phase's opening plays as it starts (" + string.Join(", ", started.ToArray()) + ")");
            Check(Near(damageTaken, sword, 0.01f), "... from 8 m, with its 12 m slam (" + damageTaken + ")");
            driven = null;
            Destroy(actor);
            yield return 0.2f;

            CheckDeepData();
            CheckPreview(fodder);
            CheckMotions();
        }

        // A combo inside a boss phase is saved nine levels deep (phase, its moves, a move, the combo, its
        // steps, a step, its attack): the engine reads that far (ScriptRuntime's MaxFieldDepth).
        void CheckDeepData()
        {
            EnemyData deep = ScriptableObject.Load<EnemyData>("QA/Deep Boss.asset");
            EnemyPhase phase = deep != null && deep.Phases != null && deep.Phases.Length == 1 ? deep.Phases[0] : null;
            var combo = deep != null && deep.Moves != null && deep.Moves.Length == 1 ? deep.Moves[0].Attack as ComboAttack : null;
            ComboStep step = combo != null && combo.Steps != null && combo.Steps.Length == 1 ? combo.Steps[0] : null;
            var swing = step != null ? step.Attack as WeaponAttack : null;
            Check(swing != null && swing.Melee && Near(swing.Reach, 7.5f) && Near(step.DamageMultiplier, 2.5f) && step.Name == "Deep Swing",
                  "a combo move (with a phase beside it) loads from its asset, all the way down (reach " + (swing != null ? swing.Reach.ToString() : "-") + ")");
            var opening = phase != null && phase.Opening != null && phase.Opening.Length == 1 ? phase.Opening[0].Attack as ChargeAttack : null;
            Check(opening != null && Near(opening.Speed, 21f), "and a phase's Opening step");
        }

        // The preview presets for the figure being shot at (PreviewMotion.cs) and Reset Position.
        void CheckMotions()
        {
            Vector3 home = new Vector3(0f, 0f, 10f), shooter = Vector3.Zero;
            const float near = 2f, far = 20f, speed = 3f, width = 4f;
            Func<PreviewMotionKind, float, Vector3> at = (k, t) => PreviewMotion.Place(k, t, home, shooter, near, far, speed, width);
            Check((at(PreviewMotionKind.StandStill, 5f) - home).Length < 1e-3f, "motion: Stand Still stays at its start");
            float quarter = (float)(Math.PI / 2.0) * width / speed;   // a quarter of the way round: its widest
            Vector3 side = at(PreviewMotionKind.StrafeSideToSide, quarter);
            Check(Near(Math.Abs(side.X), width, 0.02f) && Near(side.Z, 10f, 0.01f), "motion: Strafe goes Width to the side (" + side.X + ", " + side.Z + ")");
            Vector3 eight = at(PreviewMotionKind.StrafeFigureEight, quarter * 0.5f);
            Check(Math.Abs(eight.X) > 1f && Math.Abs(eight.Z - 10f) > 1f, "motion: Figure Eight moves both across and in/out (" + eight.X + ", " + eight.Z + ")");
            Vector3 frontBack = at(PreviewMotionKind.FrontAndBack, quarter);
            Check(Near(frontBack.Z, 10f - width, 0.02f) && Math.Abs(frontBack.X) < 1e-3f, "motion: Front and Back comes Width closer (" + frontBack.Z + ")");
            Vector3 round = at(PreviewMotionKind.CircleRound, 3f);
            Check(Near(round.Length, 10f, 0.01f) && Math.Abs(round.X) > 1f, "motion: Circle Round keeps its distance (" + round.Length + ")");
            Check(Near(at(PreviewMotionKind.WalkTowards, 1f).Z, 7f, 0.01f) && Near(at(PreviewMotionKind.WalkTowards, 60f).Z, near, 0.01f),
                  "motion: Walk Towards closes in and stops at " + near + " m (" + at(PreviewMotionKind.WalkTowards, 60f).Z + ")");
            Check(Near(at(PreviewMotionKind.BackOff, 1f).Z, 13f, 0.01f) && Near(at(PreviewMotionKind.BackOff, 60f).Z, far, 0.01f),
                  "motion: Back Off moves away and stops at " + far + " m (" + at(PreviewMotionKind.BackOff, 60f).Z + ")");
            float wander = at(PreviewMotionKind.Wander, 2f).Length;
            Check(wander >= near - 0.01f && wander <= far + 0.01f, "motion: Wander stays between near and far (" + wander + ")");

            // Reset Position: back to the start, still for 0.8 s, then moving again.
            var motion = new PreviewMotion("QA Target", PreviewMotionKind.StrafeSideToSide, 3f);
            Vector3 p = home;
            for (int i = 0; i < 60; i++) p = motion.Update(1f / 30f, home, shooter, near, far, width);   // past its first wait
            for (int i = 0; i < 30; i++) p = motion.Update(1f / 30f, home, shooter, near, far, width);
            Check((p - home).Length > 0.5f, "reset: it was moving (" + (p - home).Length + " m out)");
            motion.Reset();
            for (int i = 0; i < 21; i++) p = motion.Update(1f / 30f, home, shooter, near, far, width);   // 0.7 s
            Check((p - home).Length < 1e-3f && motion.Waiting, "reset: back at its start and still 0.7 s later");
            for (int i = 0; i < 9; i++) p = motion.Update(1f / 30f, home, shooter, near, far, width);    // 1.0 s
            Check((p - home).Length > 0.05f && !motion.Waiting, "reset: moving again after " + PreviewMotion.ResetDelay + " s (" + (p - home).Length + " m)");

            // Both previews use it: the Bullet preview's target and the enemy preview's player.
            var bullet = new BulletPreview(ScriptableObject.Load<Bullet>("Data/Bullets/Weapons/Minigun.asset"));
            for (int i = 0; i < 30; i++) bullet.Tick(1f / 30f);
            var enemy = new EnemyPreview(ScriptableObject.Load<EnemyData>("Data/Enemies/Golem Sword.asset"));
            for (int i = 0; i < 30; i++) enemy.Tick(1f / 30f);
            Check(bullet.Motion.Kind == PreviewMotionKind.StrafeSideToSide && enemy.Motion.Kind == PreviewMotionKind.Wander,
                  "previews: the Bullet target strafes and the enemy's player wanders by default (" + bullet.Motion.Kind + ", " + enemy.Motion.Kind + ")");
        }

        void CheckPreview(Prefab fodder)
        {
            EnemyData sword = ScriptableObject.Load<EnemyData>("Data/Enemies/Golem Sword.asset");
            var boss = new EnemyData
            {
                AttackRange = 4f, TurnSpeed = 360f, Weapon = sword.Weapon,
                Moves = new[]
                {
                    Move("Combo", new ComboAttack { Steps = new[] { Step("A", Swipe(), 1f), Step("B", new SlamAttack { Radius = 3f }, 1f) } }, 3f, 2f),
                    Move("Charge", new ChargeAttack(), 9f, 3f, 0.5f, 1f),
                    Move("Leap", new LeapAttack(), 16f, 3f, 0.4f, 1f),
                    Move("Blink", new TeleportAttack(), 16f, 4f, 0.3f, 1f),
                    Move("Call", new SummonAttack { Enemy = fodder }, 16f, 4f, 0.3f, 1f),
                    Move("Guard", new ShieldAbility(), 16f, 6f, 0.3f, 1f),
                    Move("Stomp", new SlamAttack { Radius = 3f, AtTarget = true }, 16f, 3f),
                },
            };
            var preview = new EnemyPreview(boss);
            for (int i = 0; i < 30 * 40; i++) preview.Tick(1f / 30f);
            Check(preview.Released >= 10 && preview.Hits >= 3 && preview.Teleports >= 1 && preview.Summoned >= 1 && preview.StepsPlayed > preview.Released - 2,
                  "preview: a boss with every type plays them (" + preview.Released + " released, " + preview.Hits + " hits, "
                  + preview.Teleports + " teleports, " + preview.Summoned + " summoned, " + preview.StepsPlayed + " steps)");

            PartData gun = PartData.Find("minigun");
            var gunner = new EnemyData { AttackRange = 12f, TurnSpeed = 360f, Weapon = gun, PreviewFarthest = 10f,
                Moves = new[] { Move("Spray", new WeaponAttack { Ranged = true }, 12f, 0.1f, 0.3f, 0.5f) } };
            var sprayPreview = new EnemyPreview(gunner);
            bool reloadShown = false;
            for (int i = 0; i < 30 * 6; i++) sprayPreview.Tick(1f / 30f);
            int afterFirst = sprayPreview.ShotsFired, releasedFirst = sprayPreview.Released;
            for (int i = 0; i < 30 * 6; i++) { sprayPreview.Tick(1f / 30f); }
            reloadShown = sprayPreview.Released >= 2;
            Check(gun != null && releasedFirst == 1 && afterFirst == 50,
                  "preview: a Minigun move fires its 50-round magazine in one use (" + releasedFirst + " released, " + afterFirst + " shots)");
            Check(reloadShown, "preview: ... reloads, then fires again (" + sprayPreview.Released + " released, " + sprayPreview.ShotsFired + " shots)");
        }
    }
}
