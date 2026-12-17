using System;
using System.Collections.Generic;
using System.Reflection;

namespace Crucible.Scripts
{
    // Run: Run.ps1 -Probe WeaponMigrationProbe -Label WeaponMigration -TimeoutSeconds 300
    // The real weapons that now fire a Bullet asset (PartData.Bullet, Assets/Data/Bullets/Weapons)
    // behave as they did with the classic projectile: each is fired both ways (a copy of the part
    // without its Bullet = the classic path) at the same targets, and the results must match -
    // hits, damage, splash on a target beside, when the hit lands, the range limit, and the enemy
    // Cannon's committed ground shot bursting at its point.
    public sealed class WeaponMigrationProbe : EntityScript, IWeaponUser
    {
        public Prefab Projectile;   // Prefabs/Player/Projectile Bolt (WeaponMigrationProbe.fields.json)

        static readonly string[] Moved = { "blaster", "cannon", "small_crossbow", "fishing_line", "metal_blades", "minigun", "large_crossbow", "throwing_axe" };

        int failures, checks;
        float wait;
        bool completed;
        IEnumerator<float> steps;
        Entity front, side;
        CombatHealth frontHealth;
        float frontDamage, sideDamage, firstHit;
        int frontHits;
        float fireTime, lastHit;
        int hookPulls;
        BulletVolleys volleys;
        readonly Random random = new Random(3);

        public override void OnCreate()
        {
            volleys = new BulletVolleys(Entity);
            steps = CheckAll();
        }

        public override void OnUpdate(float deltaTime)
        {
            if (completed) return;
            volleys.Update(deltaTime);
            wait -= deltaTime;
            if (wait > 0f) return;
            try { if (steps.MoveNext()) { wait = steps.Current; return; } }
            catch (Exception error) { Check(false, "exception " + error); }
            completed = true;
            if (checks < 40) { failures++; Log.Error("[MigrateQA] Only " + checks + " checks ran"); }
            Log.Info("[MigrateQA] " + checks + " checks; END failures=" + failures);
            System.IO.File.WriteAllText(Environment.GetEnvironmentVariable("CRUCIBLE_QA_RESULT"), failures.ToString());
        }

        void Check(bool ok, string text)
        {
            checks++;
            if (!ok) failures++;
            Log.Info("[MigrateQA] " + (ok ? "PASS " : "FAIL ") + text);
        }

        static PartData Copy(PartData source, bool withBullet)
        {
            var copy = new PartData();
            foreach (FieldInfo f in typeof(PartData).GetFields(BindingFlags.Instance | BindingFlags.Public))
                f.SetValue(copy, f.GetValue(source));
            if (!withBullet) copy.Bullet = null;
            return copy;
        }

        struct Result { public float Front, Side, FirstHit, LastHit; public int Hits; }

        // Fires the part once from the probe at `front` placed `distance` ahead (side 2.5 m beside it) and
        // waits for the shot to land. enemy: an enemy's shot at front's CombatHealth, committed to the
        // ground point under it (the Heavy Cannon).
        IEnumerator<float> Fire(PartData part, float distance, bool enemy, Result[] into)
        {
            Vector3 origin = Entity.Transform.WorldPosition;
            front.Transform.WorldPosition = origin + new Vector3(0f, 1.5f, distance);
            side.Transform.WorldPosition = origin + new Vector3(2.5f, 1.5f, distance);
            yield return 0.1f;
            frontDamage = sideDamage = 0f;
            frontHits = 0;
            firstHit = -1f;
            lastHit = -1f;
            hookPulls = 0;
            float health = frontHealth.CurrentHealth;
            Vector3 muzzle = origin + Vector3.Up * 1.5f;
            Vector3 aim = front.Transform.WorldPosition + Vector3.Up * .25f;
            fireTime = Time.ElapsedTime;
            if (enemy)
            {
                Vector3 ground = front.Transform.WorldPosition - Vector3.Up * 0.3f;
                WeaponShots.Fire(this, new MechWeapon(part), Projectile, muzzle, (ground - muzzle).Normalized, ground, WeaponMechanic.ShotsFor(new MechWeapon(part)), 1f, random,
                                 enemyTarget: frontHealth, groundTarget: ground);
            }
            else WeaponShots.Fire(this, new MechWeapon(part), Projectile, muzzle, (aim - muzzle).Normalized, aim, WeaponMechanic.ShotsFor(new MechWeapon(part)), 1f, random);
            yield return part.Bullet != null && part.Bullet.Main.UsePattern ? 3.5f : Math.Min(2.5f, distance / Math.Max(1f, part.ProjectileSpeed) + 1.2f);
            into[0] = new Result { Front = enemy ? health - frontHealth.CurrentHealth : frontDamage, Side = sideDamage, Hits = frontHits, FirstHit = firstHit, LastHit = lastHit };
        }

        IEnumerator<float> CheckAll()
        {
            yield return 0.8f;
            front = Entity.Find("QA target A");
            side = Entity.Find("QA target B");
            Check(front != null && side != null && Projectile != null, "two targets and the projectile prefab");
            if (front == null || side == null || Projectile == null) yield break;
            frontHealth = front.GetComponent<CombatHealth>();
            frontHealth.SetMaximum(1000000f, true);
            side.GetComponent<CombatHealth>().SetMaximum(1000000f, true);
            MechCombatTargets.Register(front, (d, from) => { frontDamage += d; frontHits++; lastHit = Time.ElapsedTime - fireTime; if (firstHit < 0f) firstHit = lastHit; }, .25f);
            MechCombatTargets.Register(side, (d, from) => { sideDamage += d; }, .25f);
            Entity.Transform.WorldPosition = new Vector3(0f, 60f, 0f);   // high up, away from the Zoo
            Entity.Transform.WorldRotation = Quaternion.LookRotation(new Vector3(0f, 0f, 1f), Vector3.Up);

            foreach (string id in Moved)
            {
                PartData part = PartData.FindQuiet(id);
                Check(part != null && part.Bullet != null && part.Bullet.Main != null, id + ": the part fires a Bullet asset");
                if (part == null || part.Bullet == null) continue;
                BulletSpec b = part.Bullet.Main;
                Check(Math.Abs(b.Speed - part.ProjectileSpeed) < 1e-4f && Math.Abs(b.Size - part.ProjectileSize) < 1e-4f && b.Count == 1
                      && !b.UsePattern && !b.UseMovement && !b.UseHoming && !b.UseEvents && b.Range == 0f && b.DamageMultiplier == 1f,
                      id + ": its Bullet is the part's own shot (speed, size, one bullet, the weapon's range)");

                var classic = new Result[1];
                var bullet = new Result[1];
                float distance = Math.Min(part.Range * 0.6f, 18f);
                var run = Fire(Copy(part, false), distance, false, classic);
                while (run.MoveNext()) yield return run.Current;
                run = Fire(Copy(part, true), distance, false, bullet);
                while (run.MoveNext()) yield return run.Current;
                Log.Info("[MigrateQA] NOTE " + id + " at " + distance.ToString("0.0") + " m: classic " + classic[0].Front + " in " + classic[0].Hits
                         + " (beside " + classic[0].Side + ", at " + classic[0].FirstHit.ToString("0.000") + " s); bullet " + bullet[0].Front + " in "
                         + bullet[0].Hits + " (beside " + bullet[0].Side + ", at " + bullet[0].FirstHit.ToString("0.000") + " s)");
                Check(classic[0].Hits > 0 && bullet[0].Hits == classic[0].Hits && Math.Abs(bullet[0].Front - classic[0].Front) < 1e-3f,
                      id + ": the same hits and damage on the target (" + bullet[0].Front + " vs " + classic[0].Front + ")");
                Check(Math.Abs(bullet[0].Side - classic[0].Side) < 1e-3f, id + ": the same splash on the target beside (" + bullet[0].Side + " vs " + classic[0].Side + ")");
                Check(Math.Abs(bullet[0].FirstHit - classic[0].FirstHit) <= 0.05f, id + ": the hit lands at the same moment");

                // Out of range: neither reaches a target just past the weapon's range.
                run = Fire(Copy(part, false), part.Range + 2.5f, false, classic);
                while (run.MoveNext()) yield return run.Current;
                run = Fire(Copy(part, true), part.Range + 2.5f, false, bullet);
                while (run.MoveNext()) yield return run.Current;
                Check(classic[0].Hits == 0 && bullet[0].Hits == 0, id + ": a target past the range isn't hit either way");
            }

            // The enemy Cannon's committed ground shot: flies to the ground point under the target and
            // bursts there (splash on the target), both ways.
            PartData cannon = PartData.FindQuiet("cannon");
            if (cannon != null)
            {
                var classic = new Result[1];
                var bullet = new Result[1];
                var run = Fire(Copy(cannon, false), 12f, true, classic);
                while (run.MoveNext()) yield return run.Current;
                run = Fire(Copy(cannon, true), 12f, true, bullet);
                while (run.MoveNext()) yield return run.Current;
                Check(classic[0].Front > 0f && Math.Abs(bullet[0].Front - classic[0].Front) < 1e-3f,
                      "enemy Cannon ground shot: the same damage either way (" + bullet[0].Front + " vs " + classic[0].Front + ")");
            }

            // ---- The four that had mechanics. The classic part is rebuilt as it was (old damage, old mechanic).
            var classicResult = new Result[1];
            var bulletResult = new Result[1];

            // Shotgun: 6 pellets, 25 each (it was 150 split 6 ways).
            PartData shotgun = PartData.FindQuiet("shotgun");
            if (shotgun != null)
            {
                PartData old = Copy(shotgun, false);
                old.Damage = 150f;
                old.Mechanic = ScriptableObject.Load<ShotgunMechanic>("Data/Mechanics/Shotgun.asset");
                var run = Fire(old, 4f, false, classicResult);
                while (run.MoveNext()) yield return run.Current;
                run = Fire(Copy(shotgun, true), 4f, false, bulletResult);
                while (run.MoveNext()) yield return run.Current;
                Log.Info("[MigrateQA] NOTE shotgun at 4 m: classic " + classicResult[0].Front + " in " + classicResult[0].Hits + "; bullet " + bulletResult[0].Front + " in " + bulletResult[0].Hits);
                Check(shotgun.Damage == 25f && shotgun.Mechanic == null && shotgun.Bullet != null && shotgun.Bullet.Main.Count == 6,
                      "shotgun: the part deals 25 a pellet, its Bullet fires 6");
                Check(bulletResult[0].Hits == 6 && classicResult[0].Hits == 6 && Math.Abs(bulletResult[0].Front - classicResult[0].Front) < 1e-3f,
                      "shotgun: 6 pellets hit at 4 m for the same 150 either way (" + bulletResult[0].Front + " vs " + classicResult[0].Front + ")");
            }

            // Katyusha: 10 rockets, one after another, launched upward, homing onto the target.
            PartData katyusha = PartData.FindQuiet("katyusha");
            if (katyusha != null)
            {
                var run = Fire(Copy(katyusha, true), 25f, false, bulletResult);
                while (run.MoveNext()) yield return run.Current;
                float direct = katyusha.Damage + katyusha.SplashDamage;   // a rocket that lands: its hit plus its splash
                Log.Info("[MigrateQA] NOTE katyusha at 25 m: " + bulletResult[0].Front + " in " + bulletResult[0].Hits + " hits, from "
                         + bulletResult[0].FirstHit.ToString("0.00") + " to " + bulletResult[0].LastHit.ToString("0.00") + " s");
                Check(Math.Abs(bulletResult[0].Front - 10f * direct) < 1e-3f, "katyusha: all 10 rockets land on the target (" + bulletResult[0].Front + " of " + 10f * direct + ")");
                Check(bulletResult[0].FirstHit > 25f / katyusha.Bullet.Main.Speed + 0.1f, "katyusha: they arrive later than a straight shot would (they go up first)");
                Check(bulletResult[0].LastHit - bulletResult[0].FirstHit > 0.5f, "katyusha: one after another, not all at once");
                Check(WeaponMechanic.AmmoFor(new MechWeapon(katyusha), WeaponMechanic.ShotsFor(new MechWeapon(katyusha))) == 10,
                      "katyusha: an attack still uses the whole 10-round magazine (Salvo mechanic)");
            }

            // Mortar: a lob that lands on the aim point, as the old arc did.
            PartData mortar = PartData.FindQuiet("mortar");
            if (mortar != null)
            {
                PartData old = Copy(mortar, false);
                old.Mechanic = ScriptableObject.Load<ArcMechanic>("Data/Mechanics/Arc Shot.asset");
                var run = Fire(old, 30f, false, classicResult);
                while (run.MoveNext()) yield return run.Current;
                run = Fire(Copy(mortar, true), 30f, false, bulletResult);
                while (run.MoveNext()) yield return run.Current;
                Log.Info("[MigrateQA] NOTE mortar at 30 m: classic " + classicResult[0].Front + " at " + classicResult[0].FirstHit.ToString("0.000")
                         + " s; bullet " + bulletResult[0].Front + " at " + bulletResult[0].FirstHit.ToString("0.000") + " s");
                Check(mortar.Mechanic == null && mortar.Bullet != null && mortar.Bullet.Main.LobToTarget, "mortar: its Bullet lobs (no Arc mechanic)");
                Check(classicResult[0].Front > 0f && Math.Abs(bulletResult[0].Front - classicResult[0].Front) < 1e-3f,
                      "mortar: the same damage on the target (" + bulletResult[0].Front + " vs " + classicResult[0].Front + ")");
                Check(Math.Abs(bulletResult[0].FirstHit - classicResult[0].FirstHit) <= 0.05f, "mortar: it lands at the same moment");
            }

            // Hook: the pull starts when it hits (the Hook mechanic runs on the Bullet's contact).
            PartData hook = PartData.FindQuiet("hook");
            if (hook != null)
            {
                var run = Fire(Copy(hook, false), 15f, false, classicResult);
                while (run.MoveNext()) yield return run.Current;
                int classicPulls = hookPulls;
                run = Fire(Copy(hook, true), 15f, false, bulletResult);
                while (run.MoveNext()) yield return run.Current;
                Check(hook.Bullet != null && WeaponMechanic.Find<HookMechanic>(hook) != null, "hook: fires its Bullet and keeps the Hook mechanic");
                Check(classicPulls == 1 && hookPulls == 1 && Math.Abs(bulletResult[0].Front - classicResult[0].Front) < 1e-3f,
                      "hook: one pull started on contact, the same damage, either way (pulls " + hookPulls + " / " + classicPulls + ")");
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
            foreach (var t in MechCombatTargets.All)
                if ((t.AimPosition - origin).Length <= range) return t;
            return null;
        }
        bool IWeaponUser.HasWeaponLine(Vector3 origin, Vector3 point) { return true; }
        float IWeaponUser.HitWithWeapon(MechCombatTargets.Target target, float damage, Vector3 origin, MechHitKind kind, Vector3 direction) { return 0f; }
        void IWeaponUser.ResolveWeaponBox(MechWeapon weapon, Vector3 origin, Vector3 forward, float reach, float width,
                                          float damage, float splashRadius, float splashDamage) {}
        void IWeaponUser.Heal(float amount) {}
        bool IWeaponUser.StartHookPull(MechWeapon weapon, HookMechanic hook, Vector3 point) { hookPulls++; return false; }
        bool IWeaponUser.StartDamageBlock(MechWeapon weapon, float seconds) { return false; }
        bool IWeaponUser.StartRockSweep(MechWeapon weapon, RockRingMechanic ring, float damage) { return false; }
        bool IWeaponUser.StartPunchCombo(MechWeapon weapon, PunchComboMechanic combo, Vector3 direction, float damageScale) { return false; }
    }
}
