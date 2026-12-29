/*************************************************************************
* \file:         MechProjectile.cs
* \author:       Tok Duan Jie Nelson
* \par:          Email: t.duanjienelson@digipen.edu
* \author:       Hugo Low Ren Hao (M3: no falloff, Damage Amp, hit stop)
* \par:          Email: low.h@digipen.edu
* \date          8 November 2026
* \version       1.2
* \brief         Shared projectile flight for player and enemy weapons.
*                Weapon definitions supply damage, range and flight data.
*                Each launch captures its actor's modifiers and target.
*
* \details
*    Prefab setup (Assets/Prefabs/Player/Projectile *.cprefab, written by
*    Tools/SceneGen/SceneGen.Player.ps1):
*
*        Projectile Bolt   Script: MechProjectile   (no collider of its own)
*        '- Visual         MeshRenderer: the model (CrossbowBolt / ThrowingAxe /
*                          a sphere for the cannon); spun by its Bullet's Spin
*
*    MechPlayer spawns it at the weapon's muzzle and calls Launch. Each frame
*    it raycasts the step ahead (raycasts ignore triggers, so pickup zones do
*    not stop it) and also checks the damageable targets within its radius
*    (MechCombatTargets), since a thin shot can pass a capsule between rays.
*    On impact: the direct target takes the weapon's damage, and with Splash
*    every target inside the splash radius takes the splash damage too (the
*    direct one takes both - Unity's CombatBlast).
*
*    groundTarget (enemy launches only, the Heavy Cannon): the shell flies no
*    farther than that committed point and bursts there if nothing stopped it
*    first, so a missing ground hit still detonates where the warning showed.
*    Its direct hit on the target is tested against the target's actual
*    capsule (not the 0.9 m aim sphere), so a shell landing at the feet is a
*    ground hit (splash only) unless the target steps into its path.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class MechProjectile : EntityScript
    {
        public float targetRadius = 0.9f;         // how close to a target's centre counts as a hit
        // The burst where a Splash shot lands (Docs/Effects.md, "The cannon's explosion"): one effect
        // prefab for a player's shell and one for an enemy's. Decoration only: it is spawned on each
        // machine that runs the impact and is never a network object. Either can be left empty.
        public Prefab playerExplosion;
        public Prefab enemyExplosion;
        public float explosionGroundSnap = 1.5f;  // metres: ground this close under the impact takes the burst, so its ring lies on it (0 = never)
        public float explosionFit = 1f;           // the burst's fire reaches this share of the weapon's splash radius (1 = all of it; 0 = the size the effect was made)

        PartData definition;
        Entity owner;
        CombatHealth enemyTarget;
        Action<Entity, Vector3> onContact;
        MechPart hitSoundPart;    // the player's part that fired this (its hit sound), or null
        int hitSoundAttack;       // and which of its attacks, so a shotgun / piercing bolt plays it once
        Vector3 direction;
        float radius, remaining, damageScale;
        bool groundShot;
        bool shieldable;          // an enemy's shot: a Shield head's dome stops it (MechProjectileShields)
        bool enemyShot;           // an enemy fired it: its streak and its burst are in the enemy's colour
        Dictionary<ulong, float> pierced;   // piercing: who it went through, and when
        RaycastHit[] piercingHits;
        bool live;
        Transform visual;
        Vector3 visualScale;      // the visual's own scale (Size Over Life scales it; a reused projectile starts from it again)
        bool visualScaleKnown;
        // The Bullet it flies by (Bullets/Bullet.cs: the one it was fired with, else its part's, else
        // Bullet.Default): its rules move it (BulletFlight) and it runs its events.
        BulletFlight flight;
        float[] everyTimers;      // its Every events' clocks
        Prefab selfPrefab;        // what its child bullets are made of when they have no Visual
        int generation;           // how many bullets deep (bullets that fire bullets stop at MaxGenerations)
        bool endedOnHit;
        float baseDamageScale;
        float rehitSeconds;       // piercing: hits the same target again after this long (0 = once)
        Func<Vector3?> aimTarget; // the shooter's target (its aim point or locked enemy): what a Bullet homes on and lobs at
        const int MaxGenerations = 4;
        static readonly Random childRandom = new Random();

        // Prefab scripts may run OnCreate after the firing script returns.
        sealed class PendingLaunch
        {
            public PartData Definition;
            public Entity Owner;
            public Vector3 Direction;
            public float DamageScale, SpeedMultiplier;
            public CombatHealth EnemyTarget;
            public Action<Entity, Vector3> OnContact;
            public Vector3? GroundTarget;
            public MechPart HitSoundPart;
            public int HitSoundAttack;
            public Bullet Asset;
            public BulletSpec Spec;
            public float BulletSpeed;
            public Prefab Self;
            public int Generation;
            public Func<Vector3?> AimTarget;
        }

        static readonly Dictionary<ulong, PendingLaunch> pending = new Dictionary<ulong, PendingLaunch>();
        static ulong Key(Entity e) { return ((ulong)e.Generation << 32) | e.Index; }

        public static void Fire(Entity shot, MechWeapon source, Entity shooter, Vector3 shotDirection, float damageScale)
        {
            Fire(shot, source.Def, shooter, shotDirection, damageScale);
        }

        public static void Fire(Entity shot, PartData definition, Entity shooter, Vector3 shotDirection, float damageScale,
                                float speedMultiplier = 1f, CombatHealth enemyTarget = null,
                                Action<Entity, Vector3> onContact = null,
                                Vector3? groundTarget = null, MechPart hitSoundPart = null, int hitSoundAttack = 0,
                                Bullet bullet = null, BulletSpec spec = null, float bulletSpeed = 0f, Prefab self = null, int generation = 0,
                                Func<Vector3?> aimTarget = null)
        {
            if (shot == null) return;
            var launch = new PendingLaunch
            {
                Definition = definition, Owner = shooter, Direction = shotDirection, DamageScale = damageScale,
                SpeedMultiplier = speedMultiplier, EnemyTarget = enemyTarget, OnContact = onContact,
                GroundTarget = enemyTarget != null ? groundTarget : null,
                HitSoundPart = hitSoundPart, HitSoundAttack = hitSoundAttack,
                Asset = bullet, Spec = spec ?? (bullet != null ? bullet.Main : null), BulletSpeed = bulletSpeed, Self = self, Generation = generation,
                AimTarget = aimTarget
            };
            MechProjectile ready = shot.GetComponent<MechProjectile>();
            if (ready != null) ready.Launch(launch);
            else pending[Key(shot)] = launch;
        }

        public override void OnCreate()
        {
            if (!pending.TryGetValue(Key(Entity), out PendingLaunch launch)) return;
            pending.Remove(Key(Entity));
            Launch(launch);
        }

        public override void OnDestroy()
        {
            pending.Remove(Key(Entity));
        }

        public void Launch(MechWeapon source, Entity shooter, Vector3 shotDirection, float shotDamageScale)
        {
            Launch(new PendingLaunch { Definition = source.Def, Owner = shooter, Direction = shotDirection,
                DamageScale = shotDamageScale, SpeedMultiplier = 1f });
        }

        void Launch(PendingLaunch launch)
        {
            definition = launch.Definition;
            owner = launch.Owner;
            enemyTarget = launch.EnemyTarget;
            onContact = launch.OnContact;
            hitSoundPart = launch.HitSoundPart;
            hitSoundAttack = launch.HitSoundAttack;
            // Enemy launches aim at a CombatHealth; anything the player did not fire counts as an enemy's.
            shieldable = enemyTarget != null || owner == null || !owner.IsAlive || owner.GetComponent<MechPlayer>() == null;
            // Whose colour its effects take. Asked separately: a NetMechPlayer is a player too, and
            // shieldable does not say so.
            enemyShot = enemyTarget != null || (owner != null && owner.IsAlive && CombatHealth.Find(owner) is Enemy);
            damageScale = Math.Max(0f, launch.DamageScale);
            direction = launch.Direction.Normalized;
            remaining = definition.Range;
            groundShot = launch.GroundTarget.HasValue;
            if (groundShot) remaining = Math.Min(remaining, (launch.GroundTarget.Value - Transform.WorldPosition).Length + 0.05f);
            // What it flies by: the Bullet it was fired with, else its part's, else the plain default.
            Bullet asset = launch.Asset ?? (launch.Spec == null ? definition.Bullet : null) ?? (launch.Spec == null ? Bullet.Default : null);
            BulletSpec spec = launch.Spec ?? (asset != null && asset.Main != null ? asset.Main : Bullet.Default.Main);
            bool piercing = spec.Piercing;
            pierced = piercing ? new Dictionary<ulong, float>() : null;
            piercingHits = piercing ? new RaycastHit[64] : null;
            rehitSeconds = piercing ? Math.Max(0f, spec.RehitSeconds) : 0f;
            baseDamageScale = damageScale;
            flight = null;
            everyTimers = null;
            endedOnHit = false;
            selfPrefab = launch.Self;
            generation = launch.Generation;
            aimTarget = launch.AimTarget;
            // The bullet's own speed, size, damage share and flight.
            damageScale *= Math.Max(0f, spec.DamageMultiplier);
            radius = Math.Max(0.01f, spec.Size);
            float launchSpeed = launch.BulletSpeed > 0f ? launch.BulletSpeed : spec.Speed * launch.SpeedMultiplier;
            flight = new BulletFlight(asset, spec, Transform.WorldPosition, direction, launchSpeed, definition.Range, TargetPoint());
            direction = flight.Direction;
            if (spec.UseEvents && spec.Events != null) everyTimers = new float[spec.Events.Length];
            // A ground shot flies no farther than its committed point and bursts there (below).
            if (groundShot) flight.MaxRange = flight.MaxRange > 0f ? Math.Min(flight.MaxRange, remaining) : remaining;
            live = MechMath.SqrLength(direction) > 0f;
            if (live) Transform.WorldRotation = Quaternion.LookRotation(direction, Vector3.Up);
            // A weapon whose shot leaves a streak (the Sniper): from here to where this flight would
            // end, in the shooter's colour. Every shot comes through here, the player's and the golems'.
            if (live && definition.ShotBeam && generation == 0 && !spec.LobToTarget)
                CombatVfx.ShotFired(Transform.WorldPosition, direction, flight.MaxRange > 0f ? flight.MaxRange : remaining, enemyShot, owner);
            Entity child = Entity.FindChild("Visual");
            visual = child != null ? child.Transform : null;
            if (visual != null)
            {
                if (!visualScaleKnown) { visualScale = visual.Scale; visualScaleKnown = true; }
                else visual.Scale = visualScale;
            }
            if (!live) { Retire(); return; }
            RunEvents(BulletTrigger.OnFire, Transform.WorldPosition);
        }

        public override void OnUpdate(float deltaTime)
        {
            if (!live || deltaTime <= 0f) return;
            float spin = flight.Spec.Spin;   // degrees a second the visual tumbles (the axe: 720)
            if (visual != null && spin != 0f)
                visual.Rotation = visual.Rotation * Quaternion.AngleAxis(spin * deltaTime, new Vector3(1f, 0f, 0f));

            {
                // The bullet's rules move it; the step between there and here is swept for hits, and a
                // bullet barely moving (hanging in the air) touches what is around it.
                bool flying = flight.Step(deltaTime, TargetPoint(), Home());
                radius = Math.Max(0.01f, flight.CurrentSize);
                if (visual != null && flight.Spec.UseMovement && flight.Spec.Size > 0f)
                    visual.Scale = visualScale * (flight.CurrentSize / flight.Spec.Size);
                Vector3 from = Transform.WorldPosition;
                Vector3 move = flight.Position - from;
                float length = move.Length;
                if (length > 0.0001f)
                {
                    direction = move * (1f / length);
                    Transform.WorldRotation = Quaternion.LookRotation(flight.Direction, Vector3.Up);
                    Advance(length);
                }
                if (live && length < radius * 0.5f) TouchAround();
                if (live && !flying && (groundShot || flight.Landed))
                {
                    // An enemy's committed ground shot that reached its point without touching anything:
                    // it bursts where the warning was shown (as the classic path).
                    Impact(null, Transform.WorldPosition);
                    RunEvents(BulletTrigger.OnHit, Transform.WorldPosition);
                    endedOnHit = true;
                    Finish();
                    return;
                }
                if (live && everyTimers != null)
                    for (int e = 0; e < everyTimers.Length; e++)
                    {
                        BulletEvent ev = flight.Spec.Events[e];
                        if (ev == null || ev.When != BulletTrigger.Every) continue;
                        everyTimers[e] += deltaTime;
                        if (everyTimers[e] < Math.Max(0.02f, ev.Seconds)) continue;
                        everyTimers[e] = 0f;
                        DoEvent(ev, Transform.WorldPosition);
                    }
                if (live && !flying) Finish();
            }
        }

        void Advance(float step)
        {
            if (!(step > 0f)) return;
            Vector3 from = Transform.WorldPosition;
            // A Shield head's dome in the way (and nothing before it): the shot stops on it, harmlessly.
            Vector3 blocked;
            if (shieldable && MechProjectileShields.Blocks(from, from + direction * step, out blocked)
                && !FindContact(from, (blocked - from).Length, out _, out _))
            {
                Transform.WorldPosition = blocked;
                MechProjectileShields.CountAbsorbed();
                Finish();
                return;
            }
            // Resolve the nearest contact first so aim volumes do not hit through geometry.
            while (FindContact(from, step, out Entity hit, out Vector3 point))
            {
                Entity target = Damageable(hit);
                bool passThrough = pierced != null && target != null && !WasPierced(target);
                if (passThrough) pierced[Key(target)] = Time.ElapsedTime;
                Impact(hit, point);
                RunEvents(BulletTrigger.OnHit, point);
                if (!live) return;
                if (!passThrough)
                {
                    Transform.WorldPosition = point;
                    endedOnHit = true;
                    Finish();
                    return;
                }
            }
            Transform.WorldPosition = from + direction * step;
        }

        bool FindContact(Vector3 from, float length, out Entity found, out Vector3 point)
        {
            found = null;
            point = from;
            float nearest = length;
            if (piercingHits != null)
            {
                int count = Physics.RaycastNonAlloc(from, direction, piercingHits, length, LayerMask.All, owner);
                for (int i = 0; i < count; i++)
                {
                    RaycastHit hit = piercingHits[i];
                    if (WasPierced(hit.Entity) || (enemyShot && Enemy.LetsAlliedShotsThrough(hit.Entity))) continue;
                    found = hit.Entity;
                    point = hit.Point;
                    nearest = hit.Distance;
                    break;
                }
            }
            else
            {
                // An enemy's shot goes on through a golem guarding its side (EnemyGuard.cs): cast
                // again from past that body, a few times at most.
                float skipped = 0f;
                for (int pass = 0; pass < 4 && skipped < length; pass++)
                {
                    Vector3 start = from + direction * skipped;
                    if (!Physics.SphereCast(start, radius, direction, out RaycastHit contact, length - skipped, LayerMask.All, owner)) break;
                    if (enemyShot && Enemy.LetsAlliedShotsThrough(contact.Entity))
                    {
                        Enemy guard = CombatHealth.Find(contact.Entity) as Enemy;
                        skipped = Math.Max(skipped + contact.Distance + 0.05f, guard != null ? guard.PastBody(from, direction) : 0f);
                        continue;
                    }
                    found = contact.Entity;
                    point = contact.Point;
                    nearest = skipped + contact.Distance;
                    break;
                }
            }

            if (enemyTarget != null)
            {
                Entity victim = enemyTarget.Entity;
                float along = 0f;
                if (!enemyTarget.IsDead && victim != null && victim.IsActive && !WasPierced(victim)
                    && (groundShot ? NearCapsule(from, victim, nearest, out along)
                                   : NearSegment(from, EnemyAimCentre(victim), nearest, out along)))
                {
                    found = victim;
                    point = from + direction * along;
                }
            }
            else
            {
                foreach (var target in MechCombatTargets.All)
                {
                    if (!target.Entity.IsAlive || !target.Entity.IsActive || MechCombatTargets.Same(target.Entity, owner)
                        || WasPierced(target.Entity) || !NearSegment(from, target.AimPosition, nearest, out float along)) continue;
                    found = target.Entity;
                    point = from + direction * along;
                    nearest = along;
                }
            }
            return found != null;
        }

        static Vector3 EnemyAimCentre(Entity victim)
        {
            Transform transform = victim.Transform;
            return victim.HasComponent<CharacterController>()
                ? transform.WorldPosition + transform.WorldRotation * victim.CharacterController.Center
                : transform.WorldPosition;
        }

        // The step against the victim's upright capsule (CharacterController), sampled every 5 cm:
        // the first point within its radius plus the shell's. Without a controller: the aim sphere.
        bool NearCapsule(Vector3 from, Entity victim, float limit, out float along)
        {
            along = 0f;
            if (victim == null || !victim.HasComponent<CharacterController>())
                return NearSegment(from, EnemyAimCentre(victim), limit, out along);
            CharacterController capsule = victim.CharacterController;
            Vector3 centre = EnemyAimCentre(victim);
            float half = Math.Max(0f, capsule.Height * 0.5f - capsule.Radius);
            float reach = capsule.Radius + radius;
            int samples = Math.Max(1, (int)Math.Ceiling(limit / 0.05f));
            for (int i = 0; i <= samples; i++)
            {
                float t = limit * i / samples;
                Vector3 p = from + direction * t;
                float y = MechMath.Clamp(p.Y - centre.Y, -half, half);
                Vector3 axis = new Vector3(centre.X, centre.Y + y, centre.Z);
                if ((p - axis).Length > reach) continue;
                along = t;
                return true;
            }
            return false;
        }

        bool NearSegment(Vector3 from, Vector3 centre, float limit, out float along)
        {
            Vector3 offset = centre - from;
            along = Vector3.Dot(offset, direction);
            return along >= 0f && along < limit && (offset - direction * along).Length <= targetRadius + radius;
        }

        // Already went through it (and, with Rehit Seconds, not long enough ago to hit it again).
        bool WasPierced(Entity entity)
        {
            if (pierced == null) return false;
            for (Entity part = entity; part != null; part = part.Transform.Parent)
                if (pierced.TryGetValue(Key(part), out float when))
                    return rehitSeconds <= 0f || Time.ElapsedTime - when < rehitSeconds;
            return false;
        }

        // A bullet hanging in the air (a boomerang at the end of its throw) sweeps no path: it hits
        // the targets it is touching.
        void TouchAround()
        {
            Vector3 at = Transform.WorldPosition;
            if (enemyTarget != null)
            {
                Entity victim = enemyTarget.Entity;
                if (!enemyTarget.IsDead && victim != null && victim.IsActive && !WasPierced(victim)
                    && (EnemyAimCentre(victim) - at).Length <= targetRadius + radius)
                    TouchHit(victim, at);
                return;
            }
            foreach (var target in new List<MechCombatTargets.Target>(MechCombatTargets.All))
            {
                if (!live) return;
                if (target.Entity == null || !target.Entity.IsAlive || !target.Entity.IsActive || MechCombatTargets.Same(target.Entity, owner)
                    || WasPierced(target.Entity) || (target.AimPosition - at).Length > targetRadius + radius) continue;
                TouchHit(target.Entity, at);
            }
        }

        void TouchHit(Entity victim, Vector3 at)
        {
            bool passThrough = pierced != null;
            if (passThrough) pierced[Key(victim)] = Time.ElapsedTime;
            Impact(victim, at);
            RunEvents(BulletTrigger.OnHit, at);
            if (!passThrough && live) { endedOnHit = true; Finish(); }
        }

        Entity Damageable(Entity entity)
        {
            if (enemyTarget == null) return MechCombatTargets.Owning(entity)?.Entity;
            CombatHealth health = CombatHealth.Find(entity);
            return health != null && !(health is IEnemyTeam) && !health.IsDead ? health.Entity : null;
        }

        void Impact(Entity hitEntity, Vector3 point)
        {
            float damage = definition.Damage * damageScale;
            bool splash = definition.Attack == MechAttackType.Splash && definition.SplashRadius > 0f;
            if (splash) SpawnExplosion(point);
            if (enemyTarget != null)
            {
                Entity direct = Damageable(hitEntity);
                if (direct != null) CombatHealth.Find(direct).ApplyDamageFrom(damage, direction, HitStyles.Of(definition));
                Entity victim = enemyTarget.Entity;
                // Also when the shell itself just killed it (which changes nothing): the mech's wreck flies further for it.
                if (splash && victim != null && victim.IsActive
                    && (EnemyAimCentre(victim) - point).Length <= definition.SplashRadius + targetRadius)
                    enemyTarget.ApplyDamageFrom(definition.SplashDamage * damageScale, direct != null ? direction : BlastDirection(victim, point), HitStyle.Blast);
                return;
            }

            Vector3 from = owner != null && owner.IsAlive ? owner.Transform.WorldPosition : point - direction;
            MechPlayer shooter = owner != null && owner.IsAlive ? owner.GetComponent<MechPlayer>() : null;
            var directTarget = MechCombatTargets.Owning(hitEntity);
            int kills = 0;   // for the explosion shake: each target this shot killed, once
            if (damage > 0f && directTarget != null)
            {
                bool wasDead = IsDead(directTarget.Entity);
                directTarget.OnDamage(damage, from);
                if (!wasDead && IsDead(directTarget.Entity)) kills++;
                shooter?.ConfirmHit(directTarget.Entity, MechHitKind.Projectile, hitSoundPart, hitSoundAttack);
            }

            // Splash is additive for the direct target, as in CombatBlast.
            if (splash)
            {
                var targets = new List<MechCombatTargets.Target>(MechCombatTargets.All);
                foreach (var target in targets)
                {
                    if (!target.Entity.IsAlive || !target.Entity.IsActive || MechCombatTargets.Same(target.Entity, owner)) continue;
                    if ((target.AimPosition - point).Length > definition.SplashRadius + targetRadius) continue;
                    bool wasDead = IsDead(target.Entity);
                    target.OnDamage(definition.SplashDamage * damageScale, from);
                    if (!wasDead && IsDead(target.Entity)) kills++;
                    shooter?.ConfirmHit(target.Entity, MechHitKind.Blast, hitSoundPart, hitSoundAttack);
                }
                shooter?.ConfirmExplosion(point, kills);
            }
            onContact?.Invoke(hitEntity, point);
        }

        // Which way a blast at point throws the victim: away from it, or on along the shot if it burst right on the victim.
        Vector3 BlastDirection(Entity victim, Vector3 point)
        {
            Vector3 away = MechMath.Flat(EnemyAimCentre(victim) - point);
            return away.Length > 0.3f ? away : direction;
        }

        static bool IsDead(Entity entity)
        {
            CombatHealth health = entity != null && entity.IsAlive ? CombatHealth.Find(entity) : null;
            return health != null && health.IsDead;
        }

        // What a bullet aims and homes at: the enemy's target, or for the player's bullets the
        // nearest target ahead of it.
        Vector3? TargetPoint()
        {
            Vector3? shooters = aimTarget != null ? aimTarget() : null;
            if (shooters.HasValue) return shooters;
            if (enemyTarget != null)
                return enemyTarget.IsDead || enemyTarget.Entity == null || !enemyTarget.Entity.IsActive
                    ? (Vector3?)null : EnemyAimCentre(enemyTarget.Entity);
            Vector3 at = Transform.WorldPosition;
            Vector3? best = null;
            float bestDistance = 60f;
            foreach (var target in MechCombatTargets.All)
            {
                if (target.Entity == null || !target.Entity.IsActive || MechCombatTargets.Same(target.Entity, owner)) continue;
                Vector3 offset = target.AimPosition - at;
                float distance = offset.Length;
                if (distance >= bestDistance || Vector3.Dot(offset, flight != null ? flight.Direction : direction) < 0f) continue;
                best = target.AimPosition;
                bestDistance = distance;
            }
            return best;
        }

        // Where a returning bullet goes back to: its shooter's chest.
        Vector3? Home()
        {
            return owner != null && owner.IsAlive ? owner.Transform.WorldPosition + Vector3.Up * 1.0f : (Vector3?)null;
        }

        // ---- Events (Bullet.cs: BulletEvent) -------------------------------------------------

        void RunEvents(BulletTrigger when, Vector3 at)
        {
            if (flight == null || !flight.Spec.UseEvents || flight.Spec.Events == null) return;
            foreach (BulletEvent ev in flight.Spec.Events)
                if (ev != null && ev.When == when) DoEvent(ev, at);
        }

        void DoEvent(BulletEvent ev, Vector3 at)
        {
            switch (ev.Do)
            {
                case BulletAction.PlaySound:
                    if (ev.Sound != null) Audio.PlayClipAtPoint(ev.Sound, at, 1f, AudioBus.SFX);
                    break;
                case BulletAction.SpawnEffect:
                    if (ev.Effect != null) ev.Effect.Instantiate(at, Quaternion.LookRotation(direction, Vector3.Up));
                    break;
                case BulletAction.Splash:
                    // The weapon's own splash (its Splash Damage within its Splash Radius), set off here.
                    SplashAt(at, definition.SplashRadius, definition.SplashDamage * baseDamageScale);
                    break;
                case BulletAction.FireChild:
                    FireChild(ev.Child, at);
                    break;
            }
        }

        // Damages every target within radius of at (the enemy's victim, for an enemy's bullet).
        void SplashAt(Vector3 at, float splashRadius, float damage)
        {
            if (splashRadius <= 0f || damage <= 0f) return;
            if (enemyTarget != null)
            {
                Entity victim = enemyTarget.Entity;
                if (!enemyTarget.IsDead && victim != null && victim.IsActive && (EnemyAimCentre(victim) - at).Length <= splashRadius + targetRadius)
                    enemyTarget.ApplyDamageFrom(damage, BlastDirection(victim, at), HitStyle.Blast);
                return;
            }
            MechPlayer shooter = owner != null && owner.IsAlive ? owner.GetComponent<MechPlayer>() : null;
            Vector3 from = owner != null && owner.IsAlive ? owner.Transform.WorldPosition : at - direction;
            int kills = 0;
            foreach (var target in new List<MechCombatTargets.Target>(MechCombatTargets.All))
            {
                if (target.Entity == null || !target.Entity.IsAlive || !target.Entity.IsActive || MechCombatTargets.Same(target.Entity, owner)) continue;
                if ((target.AimPosition - at).Length > splashRadius + targetRadius) continue;
                bool wasDead = IsDead(target.Entity);
                target.OnDamage(damage, from);
                if (!wasDead && IsDead(target.Entity)) kills++;
                shooter?.ConfirmHit(target.Entity, MechHitKind.Blast, hitSoundPart, hitSoundAttack);
            }
            shooter?.ConfirmExplosion(at, kills);
        }

        // A volley of a child bullet of the same asset, from here: new projectiles of the child's
        // Visual (or this projectile's prefab), MaxGenerations deep at most.
        void FireChild(string name, Vector3 at)
        {
            BulletSpec child = flight != null && flight.Asset != null ? flight.Asset.Child(name) : null;
            if (child == null || generation + 1 >= MaxGenerations) return;
            var spawns = new List<BulletSpawn>();
            Volley.Emit(flight.Asset, child, at, Volley.AimOf(child, at, direction, TargetPoint()), childRandom, spawns);
            foreach (BulletSpawn s in spawns)
            {
                Prefab prefab = s.Spec.Visual ?? selfPrefab;
                if (prefab == null) continue;
                Entity shot = ProjectilePool.Spawn(prefab, s.Position, Quaternion.LookRotation(s.Direction, Vector3.Up));   // reused if one is idle
                Fire(shot, definition, owner, s.Direction, baseDamageScale, enemyTarget: enemyTarget, onContact: onContact,
                     hitSoundPart: hitSoundPart, hitSoundAttack: hitSoundAttack,
                     bullet: s.Asset, spec: s.Spec, bulletSpeed: s.Speed, self: prefab, generation: generation + 1, aimTarget: aimTarget);
            }
        }

        // The burst of a Splash shot, in the colour of whoever fired it. The effect plays and removes
        // itself (EffectLife on the prefab). Ground close under the impact takes it, so that its ring
        // lies on the ground; a hit high up bursts where it is.
        void SpawnExplosion(Vector3 point)
        {
            // A weapon with a rune may show its own (the Fire rune's column of fire).
            MechPlayer shooter = !enemyShot && owner != null && owner.IsAlive ? owner.GetComponent<MechPlayer>() : null;
            if (shooter != null && shooter.ShowRuneBlast(hitSoundPart, point, definition.SplashRadius, explosionGroundSnap)) return;
            // (CombatVfx.BlastLanded: by who fired, on the ground under it, sized to the damage.)
            CombatVfx.BlastLanded(playerExplosion, enemyExplosion, point, definition.SplashRadius, explosionFit, enemyShot, explosionGroundSnap, Entity);
        }

        void Finish()
        {
            if (!live) return;
            live = false;
            if (!endedOnHit) RunEvents(BulletTrigger.OnExpire, Transform.WorldPosition);
            Retire();
        }

        // Back to the pool to be fired again (ProjectilePool.cs), or destroyed if it isn't the pool's.
        // What it held on to is dropped either way.
        void Retire()
        {
            live = false;
            owner = null;
            enemyTarget = null;
            onContact = null;
            aimTarget = null;
            flight = null;
            hitSoundPart = null;
            pierced = null;
            if (!ProjectilePool.Release(Entity)) Destroy(Entity);
        }
    }
}
