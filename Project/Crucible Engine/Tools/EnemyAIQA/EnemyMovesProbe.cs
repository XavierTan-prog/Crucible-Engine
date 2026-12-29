using System;
using System.Collections.Generic;
using Crucible;

namespace Crucible.Scripts
{
    // An attack type that exists only in this probe: it shows a new EnemyAttack class plugs in with
    // no other change (it would also be in every move's Attack dropdown).
    [Serializable]
    public sealed class ProbePoke : EnemyAttack
    {
        public static int Released;
        public float Reach = 6f;
        public override AttackShape Shape(Enemy enemy) { return AttackShape.Box(Reach, 3f, 3f, 3f); }
        public override void Release(Enemy enemy) { Released++; }
    }

    // Run: Run.ps1 -Probe EnemyMovesProbe -Label EnemyMoves -TimeoutSeconds 240
    // Enemy moves (Assets/Scripts/Enemy/EnemyMoves.cs, EnemyData.Moves):
    // 1. Every enemy asset has its old attack as one move, with the same numbers.
    // 2. The weighted pick.
    // 3. A live golem with two moves (a close swipe and a ranged spit) picks by range, cooldown and
    //    facing, and each does its own damage; an attack type defined in this probe works too.
    public sealed class EnemyMovesProbe : EntityScript
    {
        public Prefab Projectile;   // Prefabs/Player/Projectile Bolt (EnemyMovesProbe.fields.json)

        MechPlayer player;
        IEnumerator<float> steps;
        float wait;
        int pass, fail;
        readonly Vector3 site = new Vector3(-55f, 1.2f, -46f);

        public override void OnCreate() { steps = Run(); }

        // Stands in for a graph whose moves start wherever it stands (Use Move / Pick Move with While
        // Moving): the golem is pinned, so it never walks into its Attack Range itself.
        Enemy driven;
        IList<int> driveAmong;
        IList<float> driveWeights;

        public override void OnUpdate(float dt)
        {
            if (driven != null && driven.IsReady && !driven.AttackInProgress)
            {
                if (driveAmong != null) driven.TryMoves(driveAmong, driveWeights);
                else driven.TryAttack();
            }
            if (steps == null || (wait -= dt) > 0f) return;
            try { if (steps.MoveNext()) { wait = steps.Current; return; } }
            catch (Exception ex) { Check(false, ex.ToString()); }
            steps = null;
            Log.Info("[MovesQA] " + pass + " passed; END failures=" + fail);
            System.IO.File.WriteAllText(Environment.GetEnvironmentVariable("CRUCIBLE_QA_RESULT"), fail.ToString());
        }

        void Check(bool ok, string msg)
        {
            if (ok) pass++; else fail++;
            Log.Info("[MovesQA] " + (ok ? "PASS " : "FAIL ") + msg);
        }

        static bool Near(float a, float b) { return Math.Abs(a - b) < 1e-3f; }
        static EnemyData Data(string name) { return ScriptableObject.Load<EnemyData>("Data/Enemies/" + name + ".asset"); }

        void CheckAssets()
        {
            foreach (string name in new[] { "Golem Cannon", "Golem Crossbow", "Golem Elite Melee", "Golem Elite Ranged", "Golem Heavy Crossbow",
                                            "Golem Mace", "Golem Mace (No Rare Drop)", "Golem Sword", "Golem Throwing Axe",
                                            "Net Golem Crossbow", "Net Golem Mace", "Spinner Wind-up Test" })
            {
                EnemyData d = Data(name);
                bool armed = d != null && d.Weapon != null;
                if (name == "Spinner Wind-up Test")
                {
                    var charge = d != null && d.Moves != null && d.Moves.Length == 1 ? d.Moves[0].Attack as ChargeAttack : null;
                    Check(charge != null && Near(charge.Speed, 12f) && Near(charge.DashSeconds, 0.75f) && charge.Spin && Near(d.Moves[0].Cooldown, 3.5f)
                          && Near(d.Moves[0].Duration, 0.9f) && Near(d.UnarmedDamage, 18f),
                          name + ": one Charge move with the Spinner's numbers (12 m/s for 0.75 s, 3.5 s pace, 0.9 s wind-up, 18 damage)");
                    continue;
                }
                var attack = d != null && d.Moves != null && d.Moves.Length == 1 ? d.Moves[0].Attack as WeaponAttack : null;
                bool swings = !armed || d.Weapon.Attack == MechAttackType.Melee;
                Check(attack != null && attack.Melee == swings && attack.Ranged == !swings,
                      name + ": one weapon move, " + (swings ? "Melee" : "Ranged") + " ticked only (" + (attack != null ? d.Moves[0].Name : "-") + ")");
            }
            EnemyMove cannon = Data("Golem Cannon").Moves[0];
            var shell = cannon.Attack as WeaponAttack;
            Check(Near(cannon.Cooldown, 2.5f) && Near(cannon.Duration, 1.4f) && Near(cannon.ReleaseAt, 0.7f) && shell != null && shell.GroundTargetSplash,
                  "Golem Cannon: 2.5 s pace, 1.4 s wind-up, shot at 0.7, aimed at the ground");
            EnemyMove crossbow = Data("Golem Crossbow").Moves[0];
            Check(Near(crossbow.Cooldown, 16f / 3f) && Near(((WeaponAttack)crossbow.Attack).AimSpread, 12f), "Golem Crossbow: its pace and 12 degree spread");
            EnemyMove elite = Data("Golem Elite Melee").Moves[0];
            Check(Near(elite.Duration, 1.3f) && Near(elite.ReleaseAt, 0.44f) && Near(((WeaponAttack)elite.Attack).Reach, 5f), "Golem Elite Melee: 1.3 s swing landing at 0.44, 5 m box");
            EnemyData net = Data("Net Golem Crossbow");
            Check(net.Weapon == null && Near(net.UnarmedDamage, 20f) && ((WeaponAttack)net.Moves[0].Attack).Melee, "an unarmed test golem keeps its unarmed damage (20)");
            var crossbowShot = (WeaponAttack)crossbow.Attack;
            Check(crossbowShot.Projectile != null && crossbowShot.Projectile.Name == "Projectile Bolt" && Near(crossbowShot.ProjectileSpeedMultiplier, 1f),
                  "Golem Crossbow: its projectile moved onto its Ranged move");

            // Drops: rows with their own chance.
            EnemyData cannonData = Data("Golem Cannon");
            Check(cannonData.Drops.Length == 1 && cannonData.Drops[0].Item == null && Near(cannonData.Drops[0].ChancePercent, 25f)
                  && cannonData.RareDrops.Length == 1 && cannonData.RareDrops[0].Item != null && Near(cannonData.RareDrops[0].ChancePercent, 4f),
                  "Golem Cannon: drops its weapon 25%, rare row 4%");
            Check(Data("Golem Crossbow").Drops[0].Item != null, "Golem Crossbow: keeps its own drop item");
        }

        // The drop roll (DropChance.Roll): each row on its own chance; a rare one replaces the usual rows.
        void CheckDrops(Prefab weaponPickup)
        {
            var random = new Random(9);
            var got = new List<Prefab>();
            var rows = new[] { new DropChance { ChancePercent = 50f }, new DropChance { Item = Projectile, ChancePercent = 100f } };
            int weapons = 0, extras = 0, rolls = 4000;
            for (int i = 0; i < rolls; i++)
            {
                got.Clear();
                DropChance.Roll(rows, null, weaponPickup, -1f, random, got);
                foreach (Prefab p in got) if (p == weaponPickup) weapons++; else if (p == Projectile) extras++;
            }
            Check(Math.Abs(weapons / (float)rolls - 0.5f) < 0.03f && extras == rolls, "drops: an empty row is its weapon at 50%, a 100% row always (" + weapons + " / " + extras + ")");
            var rare = new[] { new DropChance { Item = Projectile, ChancePercent = 100f } };
            got.Clear();
            DropChance.Roll(new[] { new DropChance { ChancePercent = 100f } }, rare, weaponPickup, -1f, random, got);
            Check(got.Count == 1 && got[0] == Projectile, "a rare drop that rolls replaces the usual ones");
            got.Clear();
            DropChance.Roll(rows, null, weaponPickup, 0f, random, got);
            Check(got.Count == 0, "a test's 0% override drops nothing");

            // Several succeed: one drops, each as likely as the other.
            var both = new List<Prefab> { weaponPickup, Projectile };
            int first = 0;
            for (int i = 0; i < rolls; i++) if (DropChance.PickOne(both, random) == weaponPickup) first++;
            Check(Math.Abs(first / (float)rolls - 0.5f) < 0.03f && DropChance.PickOne(new List<Prefab>(), random) == null,
                  "one of the successes is picked evenly (" + first + " of " + rolls + "), none from none");
        }

        // The pickups an elite could drop, found by their names (they are triggers: physics queries skip them).
        static List<Entity> DroppedBy(List<string> names)
        {
            var found = new List<Entity>();
            foreach (string name in names) { Entity part = Entity.Find(name); if (part != null) found.Add(part); }
            return found;
        }

        // Live elites with every chance at 100%: weapon, worn weapon, head and legs all succeed, one drops.
        IEnumerator<float> CheckEliteDrops()
        {
            Vector3 at = site + new Vector3(0f, .4f, 0f);
            foreach (string name in new[] { "Golem Elite Melee", "Golem Elite Ranged" })
            {
                int kills = 12, single = 0, before = 0;
                var kinds = new List<string>();
                for (int i = 0; i < kills; i++)
                {
                    Entity elite = Data(name).Prefab.Instantiate(at, Quaternion.Identity);
                    yield return .15f;
                    Enemy enemy = elite.GetComponent<Enemy>();
                    enemy.dropChancePercent = 100f;
                    enemy.eliteExtraDropChance = 100f;
                    var names = new List<string>();
                    foreach (Prefab p in new[] { enemy.dropPrefab, enemy.eliteWornDrop1, enemy.eliteWornDrop2, enemy.eliteWornDrop3, enemy.eliteWornDrop4,
                                                 enemy.eliteHeadDrop1, enemy.eliteHeadDrop2, enemy.eliteLegsDrop1, enemy.eliteLegsDrop2 })
                        if (p != null && !names.Contains(p.Name)) names.Add(p.Name);
                    // The scene's own ones out of the way (this runs in a copy of it).
                    for (int n = 0; n < 200; n++) { List<Entity> old = DroppedBy(names); if (old.Count == 0) break; foreach (Entity o in old) Entity.Destroy(o); yield return .02f; }
                    before += DroppedBy(names).Count;
                    enemy.ApplyDamage(1e9f);
                    yield return .2f;
                    List<Entity> parts = DroppedBy(names);
                    if (parts.Count == 1) single++;
                    foreach (Entity part in parts) { if (!kinds.Contains(part.Name)) kinds.Add(part.Name); Entity.Destroy(part); }
                    if (elite.IsAlive) Entity.Destroy(elite);
                    yield return .1f;
                }
                Check(before == 0 && single == kills && kinds.Count >= 3, name + ": one item per kill with every chance at 100% (" + single + " of " + kills + "; " + string.Join(", ", kinds) + ")");
            }
        }

        void CheckPicker()
        {
            var weights = new List<float> { 3f, 1f, 0f };
            var all = new List<int> { 0, 1, 2 };
            var random = new Random(5);
            int first = 0, zero = 0, evenFirst = 0;
            for (int i = 0; i < 4000; i++)
            {
                int pick = EnemyMovePicker.Pick(all, weights, random);
                if (pick == 0) first++;
                if (pick == 2) zero++;
                if (EnemyMovePicker.Pick(all, null, random) == 0) evenFirst++;
            }
            Check(Math.Abs(first / 4000f - 0.75f) < 0.03f && zero == 0, "weights 3 : 1 : 0 pick 75% / 25% / never (" + (first / 40f).ToString("0.0") + "%)");
            Check(Math.Abs(evenFirst / 4000f - 1f / 3f) < 0.03f, "no weights (Use Any Move): all equally likely (" + (evenFirst / 40f).ToString("0.0") + "% first)");
            Check(EnemyMovePicker.Pick(new List<int> { 2 }, new List<float> { 0f }, random) == 2, "a weight-0 move is still used when it is the only one");
            Check(EnemyMovePicker.Pick(new List<int>(), null, random) == -1, "nothing usable: no move");
        }

        readonly List<string> started = new List<string>();
        float damageTaken;

        // Watches for `seconds`: the moves the golem starts (by name) and the damage the player takes
        // (topped up, so it never runs out).
        IEnumerable<float> Watch(Enemy e, float seconds)
        {
            started.Clear();
            damageTaken = 0f;
            int seen = e.MovesStarted;
            float last = player.Health.Current;
            float end = Time.ElapsedTime + seconds;
            while (Time.ElapsedTime < end)
            {
                float now = player.Health.Current;
                if (now < last) damageTaken += last - now;
                if (now < 50000f) { player.Health.SetMaximum(100000, true); now = player.Health.Current; }
                last = now;
                if (e.MovesStarted != seen && e.CurrentMove != null) started.Add(e.CurrentMove.Name);
                seen = e.MovesStarted;
                yield return 0f;
            }
            float final = player.Health.Current;
            if (final < last) damageTaken += last - final;
        }

        int Count(string name) { int n = 0; foreach (string s in started) if (s == name) n++; return n; }
        static bool Multiple(float total, float each) { return total > 0f && Math.Abs(total / each - Math.Round(total / each)) < 1e-3; }

        IEnumerator<float> Run()
        {
            yield return 1.2f;
            CheckAssets();
            CheckPicker();
            IEnumerator<float> eliteDrops = CheckEliteDrops();
            while (eliteDrops.MoveNext()) yield return eliteDrops.Current;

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
            e.Wake();
            yield return .3f;
            // Its own brain asks for attacks; pinned in place (no walking or turning), so the probe sets the distance.
            FlowFieldAgent legs = actor.GetComponent<FlowFieldAgent>();
            legs.Speed = 0f;
            legs.AngularSpeed = 0f;
            Vector3 facing = e.Facing;

            Bullet spitBullet = ScriptableObject.Load<Bullet>("Data/Bullets/Weapons/Crossbow Arm.asset");
            // The weapon sets the slowest pace (its Fire Rate: the sword's 0.7 a second). These checks are
            // about which move it picks, paced by the moves' own Cooldowns, so it gets a fast copy of its sword.
            PartData fastSword = e.EquippedWeapon.Copy();
            fastSword.FireRate = 20f;
            e.EquipWeapon(fastSword);
            // Its sword: a swipe (Melee) and, from the same sword, a spit (Ranged with its own Bullet) at half damage.
            float sword = e.EquippedWeapon.Damage * e.weaponDamageMultiplier;
            var close = new EnemyMove { Name = "Close Swipe", Attack = new WeaponAttack { Melee = true, Reach = 3f, Width = 3f, Height = 4f, VerticalReach = 3f },
                                        MaxRange = 3f, Cooldown = 0.4f, Duration = 0.5f, ReleaseAt = 0.5f, FacingAngle = 60f };
            var spit = new EnemyMove { Name = "Spit", Attack = new WeaponAttack { Ranged = true, Bullet = spitBullet, Projectile = Projectile },
                                       MinRange = 5f, MaxRange = 20f, Cooldown = 0.6f, Duration = 0.5f, ReleaseAt = 0.4f, FacingAngle = 60f,
                                       DamageMultiplier = 0.5f };
            e.SetMoves(new[] { close, spit });
            driven = e;   // its moves start wherever it stands (a graph's While Moving)
            Check(e.Moves.Count == 2 && e.CurrentMove == close, "SetMoves: two moves, the first one's shape kept between attacks");

            // Close: only the swipe, 7 a hit.
            foreach (float t in Stand(e, facing, 2f)) yield return t;
            foreach (float t in Watch(e, 1.6f)) yield return t;
            Check(Count("Close Swipe") >= 2 && Count("Spit") == 0, "at 2 m it only swipes (" + string.Join(", ", started.ToArray()) + ")");
            Check(Multiple(damageTaken, sword), "each swipe hits for the sword's damage, " + sword + " (" + damageTaken + ")");

            // Between the two: neither reaches.
            foreach (float t in Stand(e, facing, 4f)) yield return t;
            foreach (float t in Watch(e, 1.2f)) yield return t;
            Check(started.Count == 0 && !e.TargetInReach(), "at 4 m neither move reaches (swipe up to 3, spit from 5)");

            // Far: only the spit (a Bullet asset fired from the golem), paced by its 0.6 s cooldown, 3 a hit.
            foreach (float t in Stand(e, facing, 10f)) yield return t;
            foreach (float t in Watch(e, 2.0f)) yield return t;
            int spits = Count("Spit");
            Check(spits >= 2 && spits <= 4 && Count("Close Swipe") == 0, "at 10 m it only spits, about every 0.6 s (" + spits + " in 2 s)");
            Check(Multiple(damageTaken, sword * 0.5f), "each spit's bullet hits for half the sword's (the move's Damage Multiplier 0.5) (" + damageTaken + ")");

            // Its own graph alone (Use Any Move, While Moving off) waits until the golem is in position
            // (its Attack Range, 2.2 m) - the rule every enemy had.
            var patient = new EnemyMove { Name = "Patient Spit", Attack = spit.Attack, MinRange = 5f, MaxRange = 20f, Cooldown = 0.6f,
                                          Duration = 0.5f, ReleaseAt = 0.4f, FacingAngle = 60f };
            e.SetMoves(new[] { close, patient });
            driven = null;
            foreach (float t in Watch(e, 1.5f)) yield return t;
            Check(started.Count == 0, "without While Moving it only attacks from its position - the old rule");
            driven = e;

            // Behind it: no move faces that way.
            foreach (float t in Stand(e, facing, -6f)) yield return t;
            foreach (float t in Watch(e, 1.0f)) yield return t;
            Check(started.Count == 0, "a target behind it gets no move (facing)");

            // Weighted (a graph's Pick Move): two spits it can always use, picked 3 : 1.
            var heavy = new EnemyMove { Name = "Heavy", Attack = new WeaponAttack { Ranged = true, Bullet = spitBullet, Projectile = Projectile }, DamageMultiplier = 0.01f,
                                        MinRange = 5f, MaxRange = 20f, Cooldown = 0f, Duration = 0.12f, ReleaseAt = 0.5f, FacingAngle = 60f };
            var light = new EnemyMove { Name = "Light", Attack = new WeaponAttack { Ranged = true, Bullet = spitBullet, Projectile = Projectile }, DamageMultiplier = 0.01f,
                                        MinRange = 5f, MaxRange = 20f, Cooldown = 0f, Duration = 0.12f, ReleaseAt = 0.5f, FacingAngle = 60f };
            e.SetMoves(new[] { heavy, light });
            driveAmong = new List<int> { 0, 1 };
            driveWeights = new List<float> { 3f, 1f };
            foreach (float t in Stand(e, facing, 10f)) yield return t;
            foreach (float t in Watch(e, 10f)) yield return t;
            int heavies = Count("Heavy"), total = started.Count;
            Check(total >= 30 && heavies > total * 0.6f && heavies < total * 0.9f, "weights 3 : 1 in play: " + heavies + " of " + total + " heavy");
            driveAmong = null;
            driveWeights = null;

            // A new attack type (defined only in this probe) needs nothing else.
            ProbePoke.Released = 0;
            e.SetMoves(new[] { new EnemyMove { Name = "Poke", Attack = new ProbePoke(), MaxRange = 6f, Cooldown = 0.3f, Duration = 0.3f, ReleaseAt = 0.5f } });
            foreach (float t in Stand(e, facing, 4f)) yield return t;
            foreach (float t in Watch(e, 1.2f)) yield return t;
            Check(Count("Poke") >= 1 && ProbePoke.Released >= 1, "a new attack class is picked and released like any other (" + ProbePoke.Released + ")");

            // Empty moves: one attack made from its weapon again.
            e.SetMoves(null);
            Check(e.Moves.Count == 1 && e.Moves[0].Attack is WeaponAttack && ((WeaponAttack)e.Moves[0].Attack).Melee, "no moves: one built from its weapon (a sword: Melee)");
            CheckDrops(e.dropPrefab);
            driven = null;
            Destroy(actor);
        }

        // The player this many metres along the golem's facing (negative = behind it).
        IEnumerable<float> Stand(Enemy e, Vector3 facing, float distance)
        {
            Vector3 at = e.Position + facing * distance;
            player.Transform.WorldPosition = new Vector3(at.X, e.Position.Y + 0.6f, at.Z);
            yield return 0.15f;
        }
    }
}
