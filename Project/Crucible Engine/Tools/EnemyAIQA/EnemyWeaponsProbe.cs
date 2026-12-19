using System;
using System.Collections.Generic;
using Crucible;

namespace Crucible.Scripts
{
    // Run: Run.ps1 -Probe EnemyWeaponsProbe -Label EnemyWeapons -TimeoutSeconds 600
    // Every weapon part (Assets/Data/Parts, Attack not None) on a live golem, then in the Data Asset
    // preview: an enemy uses it as the player does - its Fire Rate between shots or swings, a magazine
    // emptied in one use then its Reload, its Damage on the player. A weapon an enemy can't carry out
    // (a Special, or a mechanic needing a mech body) must be refused, and is listed.
    public sealed class EnemyWeaponsProbe : EntityScript
    {
        public Prefab Projectile;   // Prefabs/Player/Projectile Bolt (EnemyWeaponsProbe.fields.json)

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
            Log.Info("[WeaponsQA] " + pass + " passed; END failures=" + fail);
            System.IO.File.WriteAllText(Environment.GetEnvironmentVariable("CRUCIBLE_QA_RESULT"), fail.ToString());
        }

        void Check(bool ok, string msg)
        {
            if (ok) pass++; else fail++;
            Log.Info("[WeaponsQA] " + (ok ? "PASS " : "FAIL ") + msg);
        }

        static EnemyMove Move(string name, EnemyAttack attack, float maxRange)
        {
            return new EnemyMove { Name = name, Attack = attack, MaxRange = maxRange, Cooldown = 0.05f, Duration = 0.3f, ReleaseAt = 0.5f,
                                   FacingAngle = 180f };
        }

        static WeaponAttack Swipe() { return new WeaponAttack { Melee = true, Reach = 3.5f, Width = 4f, Height = 4f, VerticalReach = 3f }; }

        static bool IsSalvo(PartData part) { return WeaponMechanic.Find<SalvoMechanic>(part) != null; }

        // What one use should fire: the whole magazine (more than one round, not a salvo), else one pull.
        static int PullsPerUse(PartData part)
        {
            bool ammo = part.Ammo > 0 || part.Magazine > 0;
            return ammo && part.Magazine > 1 && !IsSalvo(part) ? part.Magazine : 1;
        }

        // Shortest wait between two uses: the reload after an emptied magazine, else the fire rate.
        static float GapBetweenUses(PartData part)
        {
            float interval = 1f / EnemyFireRate(part);
            bool ammo = part.Ammo > 0 || part.Magazine > 0;
            bool emptiesEachUse = ammo && part.Magazine > 0;   // a magazine weapon's use ends with it empty
            return emptiesEachUse ? Math.Max(interval, part.Reload) : interval;
        }

        static float EnemyFireRate(PartData part) { return part.FireRate > 0f ? part.FireRate : 1f; }

        IEnumerator<float> Run()
        {
            yield return 1.2f;
            player = Entity.Find("Player").GetComponent<MechPlayer>();
            player.Health.SetMaximum(100000, true);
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
            legs.AngularSpeed = 360f;

            var refused = new List<string>();
            var weapons = new List<PartData>();
            foreach (PartData part in PartData.All) if (part.IsWeapon) weapons.Add(part);
            Check(weapons.Count >= 16, weapons.Count + " weapon parts found");

            foreach (PartData part in weapons)
            {
                e.EquipWeapon(part);
                yield return 0.1f;
                string name = part.AssetName + " (" + part.Id + ")";
                bool special = part.Attack == MechAttackType.Special;
                bool needsBody = !WeaponMechanic.Usable(part, e);
                if (special || needsBody)
                {
                    Check(!e.HasUsableWeapon, name + ": refused by enemies (" + (special ? "Special attack" : "mechanic needs a mech body") + ")");
                    refused.Add(part.AssetName);
                    continue;
                }
                Check(e.HasUsableWeapon && e.WeaponIsMelee == (part.Attack == MechAttackType.Melee),
                      name + ": equipped (" + part.Attack + ", rate " + part.FireRate + "/s, magazine " + part.Magazine + ", reload " + part.Reload + " s)");
                if (part.Attack == MechAttackType.Melee) foreach (float t in Melee(e, part, name)) yield return t;
                else foreach (float t in Ranged(e, part, name)) yield return t;
                e.SetMoves(new[] { Move("Idle", Swipe(), 0.01f) });
                yield return 0.5f;
            }
            Log.Info("[WeaponsQA] refused by enemies: " + string.Join(", ", refused.ToArray()));
            driven = null;
            Destroy(actor);
            yield return 0.2f;

            foreach (PartData part in weapons)
                if (part.Attack != MechAttackType.Special && WeaponMechanic.Usable(part, e)) CheckPreview(part);
        }

        // Melee: each swing is the weapon's Damage (x the enemy's multiplier), no faster than its Fire Rate.
        IEnumerable<float> Melee(Enemy e, PartData part, string name)
        {
            e.SetMoves(new[] { Move("Swing", Swipe(), 4f) });
            Stand(e, 2.5f);
            yield return 0.15f;
            var times = new List<float>();
            int before = e.Releases;
            float taken = 0f, last = player.Health.Current;
            float window = Math.Min(8f, 3.2f / EnemyFireRate(part) + 1f);
            float end = Time.ElapsedTime + window;
            while (Time.ElapsedTime < end)
            {
                if (e.Releases - before > times.Count) times.Add(Time.ElapsedTime);
                float now = player.Health.Current;
                if (now < last) taken += last - now;
                if (now < 50000f) { player.Health.SetMaximum(100000, true); now = player.Health.Current; }
                last = now;
                yield return 0f;
            }
            float closest = Closest(times);
            float interval = 1f / EnemyFireRate(part);
            Check(times.Count >= 2 && closest >= interval - 0.05f,
                  name + ": swings at its Fire Rate (" + times.Count + " swings, closest " + closest.ToString("0.00") + " s, needs " + interval.ToString("0.00") + ")");
            float each = part.Damage * e.weaponDamageMultiplier;
            float expected = each * times.Count;
            Check(times.Count > 0 && Math.Abs(taken - expected) <= Math.Max(1f, expected * 0.02f),
                  name + ": each swing does its Damage x " + e.weaponDamageMultiplier + " (" + taken.ToString("0.0") + " taken, " + expected.ToString("0.0") + " expected)");
        }

        // Ranged: one use fires the whole magazine at the Fire Rate (a salvo or a single round: one pull),
        // then the next waits for the reload; the shots reach and hurt the player.
        IEnumerable<float> Ranged(Enemy e, PartData part, string name)
        {
            float reach = part.Range > 0f ? part.Range : 40f;
            e.SetMoves(new[] { Move("Shoot", new WeaponAttack { Ranged = true, Projectile = Projectile }, reach) });
            Stand(e, Math.Max(3f, Math.Min(10f, reach * 0.5f)));
            yield return 0.15f;

            int perUse = PullsPerUse(part);
            float interval = 1f / EnemyFireRate(part);
            float gap = GapBetweenUses(part);
            var pulls = new List<float>();
            int before = e.MoveShots, firstUse = -1;
            float firstUseEnd = -1f, secondUseAt = -1f, taken = 0f, last = player.Health.Current;
            bool reloadSeen = false;
            float end = Time.ElapsedTime + Math.Min(30f, perUse * interval + gap + interval + 4f);
            while (Time.ElapsedTime < end && secondUseAt < 0f)
            {
                int fired = e.MoveShots - before;
                while (pulls.Count < fired) pulls.Add(Time.ElapsedTime);
                if (firstUse < 0 && fired > 0 && !e.AttackInProgress) { firstUse = fired; firstUseEnd = pulls[pulls.Count - 1]; reloadSeen = e.Reloading; }
                if (firstUse >= 0 && fired > firstUse) secondUseAt = pulls[firstUse];
                float now = player.Health.Current;
                if (now < last) taken += last - now;
                if (now < 50000f) { player.Health.SetMaximum(100000, true); now = player.Health.Current; }
                last = now;
                yield return 0f;
            }
            // Let the last shots land.
            float settle = Time.ElapsedTime + 1.5f;
            while (Time.ElapsedTime < settle)
            {
                float now = player.Health.Current;
                if (now < last) taken += last - now;
                last = now;
                yield return 0f;
            }

            Check(firstUse == perUse, name + ": one use fires " + perUse + (perUse > 1 ? " rounds (its magazine)" : " pull") + " (" + firstUse + ")");
            if (perUse > 1)
            {
                float closest = Closest(pulls.GetRange(0, Math.Max(0, firstUse)));
                Check(closest >= interval - 0.03f, name + ": at its Fire Rate (closest " + closest.ToString("0.000") + " s, needs " + interval.ToString("0.000") + ")");
                Check(reloadSeen, name + ": then reloads");
            }
            Check(secondUseAt > 0f && secondUseAt - firstUseEnd >= gap - 0.05f,
                  name + ": the next use waits " + gap.ToString("0.00") + " s (" + (secondUseAt > 0f ? (secondUseAt - firstUseEnd).ToString("0.00") : "never") + ")");
            Check(taken > 0f, name + ": its shots hurt the player (" + taken.ToString("0.0") + " taken, Damage " + part.Damage + ")");
        }

        // The Data Asset preview fires it the same way (EnemyPreview's own clock).
        void CheckPreview(PartData part)
        {
            string name = "preview " + part.AssetName;
            bool melee = part.Attack == MechAttackType.Melee;
            var data = new EnemyData { AttackRange = 12f, TurnSpeed = 360f, Weapon = part, PreviewFarthest = melee ? 2.5f : 8f,
                Moves = new[] { melee ? Move("Swing", Swipe(), 4f) : Move("Shoot", new WeaponAttack { Ranged = true }, 40f) } };
            var preview = new EnemyPreview(data);
            float dt = 1f / 60f;
            if (melee)
            {
                for (int i = 0; i < (int)(4f / dt); i++) preview.Tick(dt);
                int most = (int)Math.Floor(4f * EnemyFireRate(part)) + 1;
                Check(preview.Released >= 1 && preview.Released <= most,
                      name + ": swings no faster than its Fire Rate (" + preview.Released + " in 4 s, at most " + most + ")");
                return;
            }
            int perUse = PullsPerUse(part);
            // From the first shot: the rest of the magazine at the Fire Rate, and a little - less than the wait before the next use.
            for (int i = 0; i < (int)(10f / dt) && preview.Released == 0; i++) preview.Tick(dt);
            float useTime = (perUse - 1) / EnemyFireRate(part) + Math.Min(0.5f, GapBetweenUses(part) * 0.5f);
            for (int i = 0; i < (int)(useTime / dt); i++) preview.Tick(dt);
            int firstShots = preview.ShotsFired;
            Check(preview.Released == 1 && firstShots == perUse,
                  name + ": one use fires " + perUse + " (" + preview.Released + " released, " + firstShots + " shots)");
            for (int i = 0; i < (int)((GapBetweenUses(part) + 2f) / dt); i++) preview.Tick(dt);
            Check(preview.Released >= 2, name + ": fires again after its reload (" + preview.Released + " released)");
        }

        void Stand(Enemy e, float distance)
        {
            Vector3 at = e.Position + e.Facing * distance;
            player.Transform.WorldPosition = new Vector3(at.X, e.Position.Y + 0.6f, at.Z);
        }

        static float Closest(List<float> times)
        {
            float closest = float.MaxValue;
            for (int i = 1; i < times.Count; i++) closest = Math.Min(closest, times[i] - times[i - 1]);
            return closest;
        }
    }
}
