using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    // Run: Run.ps1 -Probe WeaponMigrationProbe -Label WeaponMigration -TimeoutSeconds 400
    // Every ranged weapon fires its Bullet asset (Assets/Data/Bullets/Weapons) exactly as the classic
    // projectile did. The classic path is gone; the numbers below are what it gave, recorded by this
    // probe when it still fired both ways (same targets, distances and timing):
    //   hits and damage on a target ahead, splash on one beside it, when the hit lands, nothing past
    //   the range, the enemy Cannon's ground shot, the shotgun's pellets, the salvo's rockets, the
    //   mortar's lob and the hook's pull.
    public sealed class WeaponMigrationProbe : EntityScript, IWeaponUser
    {
        public Prefab Projectile;   // Prefabs/Player/Projectile Bolt (WeaponMigrationProbe.fields.json)

        struct Expected
        {
            public string Id;
            public float Distance, Damage, Beside, HitAt;
            public int Hits;
            public Expected(string id, float distance, float damage, int hits, float beside, float hitAt)
            { Id = id; Distance = distance; Damage = damage; Hits = hits; Beside = beside; HitAt = hitAt; }
        }

        // What the classic projectile did (this probe, both ways, before the classic path was removed).
        static readonly Expected[] Classic =
        {
            new Expected("blaster", 18f, 35f, 1, 0f, .183f),
            new Expected("cannon", 18f, 320f, 2, 120f, .183f),
            new Expected("small_crossbow", 18f, 70f, 1, 0f, .116f),
            new Expected("fishing_line", 16.8f, 10f, 1, 0f, .150f),
            new Expected("metal_blades", 18f, 90f, 2, 0f, .283f),
            new Expected("minigun", 10.8f, 9f, 1, 0f, .133f),
            new Expected("large_crossbow", 18f, 180f, 1, 0f, .117f),
            new Expected("throwing_axe", 18f, 50f, 1, 0f, .183f),
        };

        int failures, checks;
        float wait;
        bool completed;
        IEnumerator<float> steps;
        Entity front, side;
        CombatHealth frontHealth;
        float frontDamage, sideDamage, firstHit, lastHit, fireTime;
        int frontHits, hookPulls;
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
            frontHits = hookPulls = 0;
            firstHit = lastHit = -1f;
            float health = frontHealth.CurrentHealth;
            Vector3 muzzle = origin + Vector3.Up * 1.5f;
            Vector3 aim = front.Transform.WorldPosition + Vector3.Up * .25f;
            var weapon = new MechWeapon(part);
            fireTime = Time.ElapsedTime;
            if (enemy)
            {
                Vector3 ground = front.Transform.WorldPosition - Vector3.Up * 0.3f;
                WeaponShots.Fire(this, weapon, Projectile, muzzle, (ground - muzzle).Normalized, ground, WeaponMechanic.ShotsFor(weapon), 1f, random,
                                 enemyTarget: frontHealth, groundTarget: ground);
            }
            else WeaponShots.Fire(this, weapon, Projectile, muzzle, (aim - muzzle).Normalized, aim, WeaponMechanic.ShotsFor(weapon), 1f, random);
            float speed = part.Bullet != null ? Math.Max(1f, part.Bullet.Main.Speed) : 25f;
            yield return part.Bullet != null && part.Bullet.Main.UsePattern ? 3.5f : Math.Min(2.5f, distance / speed + 1.2f);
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
            var result = new Result[1];

            foreach (Expected e in Classic)
            {
                PartData part = PartData.FindQuiet(e.Id);
                Check(part != null && part.Bullet != null && part.Bullet.Main != null && part.Bullet.Main.Count == 1 && !part.Bullet.Main.UsePattern,
                      e.Id + ": fires its Bullet, one shot an attack");
                if (part == null || part.Bullet == null) continue;
                var run = Fire(part, e.Distance, false, result);
                while (run.MoveNext()) yield return run.Current;
                Log.Info("[MigrateQA] NOTE " + e.Id + ": " + result[0].Front + " in " + result[0].Hits + " (beside " + result[0].Side + ", at " + result[0].FirstHit.ToString("0.000") + " s)");
                Check(result[0].Hits == e.Hits && Math.Abs(result[0].Front - e.Damage) < 1e-3f,
                      e.Id + ": the classic shot's hits and damage (" + result[0].Front + " in " + result[0].Hits + ", was " + e.Damage + " in " + e.Hits + ")");
                Check(Math.Abs(result[0].Side - e.Beside) < 1e-3f, e.Id + ": the same splash beside (" + result[0].Side + ", was " + e.Beside + ")");
                Check(Math.Abs(result[0].FirstHit - e.HitAt) <= 0.05f, e.Id + ": the hit lands when it did (" + result[0].FirstHit.ToString("0.000") + ", was " + e.HitAt.ToString("0.000") + " s)");
                run = Fire(part, part.Range + 2.5f, false, result);
                while (run.MoveNext()) yield return run.Current;
                Check(result[0].Hits == 0, e.Id + ": a target past the range isn't hit");
            }

            // The enemy Cannon's committed ground shot: 320, as the classic shell.
            var ground = Fire(PartData.FindQuiet("cannon"), 12f, true, result);
            while (ground.MoveNext()) yield return ground.Current;
            Check(Math.Abs(result[0].Front - 320f) < 1e-3f, "enemy Cannon ground shot: 320 damage, as before (" + result[0].Front + ")");

            // Shotgun: 6 pellets of 25 (it was 150 split 6 ways): 150 at 4 m.
            PartData shotgun = PartData.FindQuiet("shotgun");
            Check(shotgun.Damage == 25f && shotgun.Mechanic == null && shotgun.Bullet.Main.Count == 6, "shotgun: 25 a pellet, 6 pellets, no mechanic");
            var pellets = Fire(shotgun, 4f, false, result);
            while (pellets.MoveNext()) yield return pellets.Current;
            Check(result[0].Hits == 6 && Math.Abs(result[0].Front - 150f) < 1e-3f, "shotgun: 6 pellets hit at 4 m for 150, as before (" + result[0].Front + ")");

            // Katyusha: one rocket per loaded round, launched upward, homing in.
            PartData katyusha = PartData.FindQuiet("katyusha");
            var salvo = Fire(katyusha, 25f, false, result);
            while (salvo.MoveNext()) yield return salvo.Current;
            float rocket = katyusha.Damage + katyusha.SplashDamage;
            Check(Math.Abs(result[0].Front - 10f * rocket) < 1e-3f, "katyusha: all 10 rockets land (" + result[0].Front + " of " + 10f * rocket + ")");
            Check(result[0].FirstHit > 25f / katyusha.Bullet.Main.Speed + 0.1f && result[0].LastHit - result[0].FirstHit > 0.5f,
                  "katyusha: they climb first and land one after another");
            Check(katyusha.Bullet.BulletsPerAttack(7) == 7, "katyusha: 7 loaded rounds fire 7 rockets (one per round)");

            // Mortar: lands on the aim point at the classic arc's moment, 200 damage.
            var lob = Fire(PartData.FindQuiet("mortar"), 30f, false, result);
            while (lob.MoveNext()) yield return lob.Current;
            Check(Math.Abs(result[0].Front - 200f) < 1e-3f && Math.Abs(result[0].FirstHit - .733f) <= 0.05f,
                  "mortar: 200 at 0.733 s, as the old arc (" + result[0].Front + " at " + result[0].FirstHit.ToString("0.000") + " s)");

            // Hook: one pull started on contact, 30 damage.
            var hook = Fire(PartData.FindQuiet("hook"), 15f, false, result);
            while (hook.MoveNext()) yield return hook.Current;
            Check(hookPulls == 1 && Math.Abs(result[0].Front - 30f) < 1e-3f, "hook: the pull starts on contact, 30 damage (pulls " + hookPulls + ")");

            // A part with no Bullet still fires: the plain default bullet.
            PartData bare = PartData.FindQuiet("blaster").Copy();
            bare.Bullet = null;
            var plain = Fire(bare, 10f, false, result);
            while (plain.MoveNext()) yield return plain.Current;
            Check(result[0].Hits == 1 && Math.Abs(result[0].Front - bare.Damage) < 1e-3f, "a weapon without a Bullet fires the plain default one");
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
