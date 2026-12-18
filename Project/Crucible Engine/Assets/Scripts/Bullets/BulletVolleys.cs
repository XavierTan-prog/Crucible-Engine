/*************************************************************************
* \file:         BulletVolleys.cs
* \brief         A shooter's Bullet firings in the game (PartData.Bullet):
*                each attack starts one (FiringRun, BulletRuntime.cs), which
*                fires its volleys from the shooter's muzzle as the pattern
*                says - following the shooter as it moves and turns - until
*                its steps are done. Used by MechPlayer and Enemy alike; the
*                bullets are the weapon's projectile prefab (or a bullet's own
*                Visual) flown by MechProjectile.
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class BulletVolleys
    {
        sealed class Running
        {
            public FiringRun Run;
            public PartData Part;
            public Prefab Projectile;
            public float DamageScale, SpeedMultiplier;
            public Func<Vector3> Muzzle;
            public Func<Vector3> Forward;
            public Func<Vector3?> Target;
            public CombatHealth EnemyTarget;
            public MechPart HitSoundPart;
            public int HitSoundAttack;
            public Vector3? GroundTarget;
            public Action<Entity, Vector3> OnContact;
        }

        readonly List<Running> running = new List<Running>();
        readonly List<BulletSpawn> spawns = new List<BulletSpawn>();
        readonly List<AudioClip> sounds = new List<AudioClip>();
        readonly Entity owner;
        int seed = Environment.TickCount;

        public BulletVolleys(Entity owner) { this.owner = owner; }

        /// <summary>Firings still going (a pattern part-way through).</summary>
        public int Count { get { return running.Count; } }

        /// <summary>
        /// Fires part.Bullet. muzzle / forward / target are asked again every frame, so a pattern
        /// follows the shooter. enemyTarget: an enemy's shot (what it hits and homes on). groundTarget:
        /// an enemy's committed ground point (its bullets fly no farther and burst there).
        /// </summary>
        public bool Start(PartData part, Prefab projectile, float damageScale, Func<Vector3> muzzle, Func<Vector3> forward,
                          Func<Vector3?> target, CombatHealth enemyTarget = null, float speedMultiplier = 1f,
                          MechPart hitSoundPart = null, int hitSoundAttack = 0, Vector3? groundTarget = null,
                          Action<Entity, Vector3> onContact = null, int rounds = 1)
        {
            if (part == null || muzzle == null || forward == null) return false;
            Bullet bullet = part.Bullet != null && part.Bullet.Main != null ? part.Bullet : Bullet.Default;
            var r = new Running
            {
                Run = new FiringRun(bullet, bullet.Main, ++seed, rounds), Part = part, Projectile = projectile,
                DamageScale = damageScale, SpeedMultiplier = speedMultiplier <= 0f ? 1f : speedMultiplier,
                Muzzle = muzzle, Forward = forward, Target = target, EnemyTarget = enemyTarget,
                HitSoundPart = hitSoundPart, HitSoundAttack = hitSoundAttack, GroundTarget = groundTarget, OnContact = onContact
            };
            running.Add(r);
            Step(r, 0f);   // the first volley leaves now, not next frame
            if (r.Run.Finished) running.Remove(r);
            return true;
        }

        public void Update(float deltaTime)
        {
            for (int i = running.Count - 1; i >= 0; i--)
            {
                Running r = running[i];
                Step(r, deltaTime);
                if (r.Run.Finished) running.RemoveAt(i);
            }
        }

        /// <summary>Stops every firing (the shooter died, respawned or lost the weapon).</summary>
        public void Clear() { running.Clear(); }

        /// <summary>Stops the firings of one part (it was swapped off).</summary>
        public void Stop(PartData part) { running.RemoveAll(r => ReferenceEquals(r.Part, part)); }

        void Step(Running r, float deltaTime)
        {
            spawns.Clear();
            sounds.Clear();
            Vector3 muzzle = r.Muzzle();
            r.Run.Update(deltaTime, muzzle, r.Forward(), r.Target != null ? r.Target() : null, spawns, sounds);
            foreach (AudioClip clip in sounds) Audio.PlayClipAtPoint(clip, muzzle, 1f, AudioBus.SFX);
            foreach (BulletSpawn s in spawns)
            {
                Prefab prefab = s.Spec.Visual ?? r.Projectile;
                if (prefab == null) continue;
                Entity shot = ProjectilePool.Spawn(prefab, s.Position, Quaternion.LookRotation(s.Direction, Vector3.Up));   // reused if one is idle
                MechProjectile.Fire(shot, r.Part, owner, s.Direction, r.DamageScale, speedMultiplier: r.SpeedMultiplier,
                    enemyTarget: r.EnemyTarget, groundTarget: r.GroundTarget, onContact: r.OnContact,
                    hitSoundPart: r.HitSoundPart, hitSoundAttack: r.HitSoundAttack,
                    bullet: s.Asset, spec: s.Spec, bulletSpeed: s.Speed * r.SpeedMultiplier, self: r.Projectile, aimTarget: r.Target);
            }
        }
    }
}
