using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    // Run: Run.ps1 -Probe ProjectilePoolProbe -Label ProjectilePool -TimeoutSeconds 120
    // ProjectilePool (Assets/Scripts/Bullets): finished projectiles are switched off and reused by the
    // next shots instead of being destroyed and spawned again; at most MaxIdlePerPrefab are kept.
    public sealed class ProjectilePoolProbe : EntityScript
    {
        public Prefab Projectile;    // Prefabs/Player/Projectile Bolt
        public Prefab SameProjectile;   // the same prefab file through another field

        int failures, frame;
        double coldMs, warmMs;
        int createdBefore, reusedBefore;
        bool done;

        void Check(bool ok, string text)
        {
            if (!ok) failures++;
            Log.Info("[PoolQA] " + (ok ? "PASS " : "FAIL ") + text);
        }

        static PartData Weapon(float lifetime)
        {
            var bullet = new Bullet { Main = new BulletSpec { Speed = 5f, Size = 0.1f, Lifetime = lifetime } };
            return new PartData { Id = "QA pool", Name = "QA pool", Kind = MechPartKind.Arm, Attack = MechAttackType.Projectile,
                                  Damage = 1f, RangeGolems = 10f, ProjectileSpeed = 5f, ProjectileSize = .1f, Bullet = bullet };
        }

        // Fires `count` bullets straight up into the sky from high above the Zoo; returns the milliseconds it took.
        double Burst(int count)
        {
            PartData part = Weapon(0.3f);
            long start = DateTime.UtcNow.Ticks;
            for (int i = 0; i < count; i++)
            {
                var at = new Vector3(i * 0.5f - count * 0.25f, 120f, 0f);
                Entity shot = ProjectilePool.Spawn(Projectile, at, Quaternion.LookRotation(Vector3.Up, new Vector3(0f, 0f, 1f)));
                MechProjectile.Fire(shot, part, Entity, Vector3.Up, 1f, bullet: part.Bullet);
            }
            return (DateTime.UtcNow.Ticks - start) / 10000.0;
        }

        public override void OnUpdate(float deltaTime)
        {
            if (done) return;
            frame++;
            if (frame == 20)
            {
                Check(Projectile != null && SameProjectile != null && Projectile.Equals(SameProjectile) && !ReferenceEquals(Projectile, SameProjectile)
                      && Projectile.GetHashCode() == SameProjectile.GetHashCode(), "two references to one prefab file are equal (one pool)");
                createdBefore = ProjectilePool.Created;
                reusedBefore = ProjectilePool.Reused;
                coldMs = Burst(300);
                Check(ProjectilePool.Created - createdBefore == 300 && ProjectilePool.Reused == reusedBefore, "the first 300 shots: 300 new projectiles");
            }
            else if (frame == 120)   // > 0.3 s later: all 300 have finished
            {
                Check(ProjectilePool.IdleCount(Projectile) == ProjectilePool.MaxIdlePerPrefab,
                      "finished ones wait idle, at most " + ProjectilePool.MaxIdlePerPrefab + " kept (" + ProjectilePool.IdleCount(Projectile) + ")");
                createdBefore = ProjectilePool.Created;
                reusedBefore = ProjectilePool.Reused;
                warmMs = Burst(300);
                Check(ProjectilePool.Reused - reusedBefore == ProjectilePool.MaxIdlePerPrefab && ProjectilePool.Created - createdBefore == 300 - ProjectilePool.MaxIdlePerPrefab,
                      "the next 300: " + (ProjectilePool.Reused - reusedBefore) + " reused, " + (ProjectilePool.Created - createdBefore) + " new");
                Log.Info("[PoolQA] NOTE 300 shots: " + coldMs.ToString("0.0") + " ms new, " + warmMs.ToString("0.0") + " ms with " + ProjectilePool.MaxIdlePerPrefab + " reused");
                Check(warmMs < coldMs * 0.6, "reusing is faster (" + warmMs.ToString("0.0") + " vs " + coldMs.ToString("0.0") + " ms)");
            }
            else if (frame == 220)
            {
                // A reused projectile flies like a new one: they all went up and came back as idle again.
                Check(ProjectilePool.IdleCount(Projectile) == ProjectilePool.MaxIdlePerPrefab, "the reused ones finished and went back too");
                done = true;
                Log.Info("[PoolQA] END failures=" + failures);
                System.IO.File.WriteAllText(Environment.GetEnvironmentVariable("CRUCIBLE_QA_RESULT"), failures.ToString());
            }
        }
    }
}
