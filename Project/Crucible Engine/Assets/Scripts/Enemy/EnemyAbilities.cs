/*************************************************************************
* \file:         EnemyAbilities.cs
* \brief         More things a move can do (the Attack dropdown): a charge,
*                a ground slam, a leap, a teleport, summoning and a shield.
*
* \details
*    Each is an EnemyAttack (EnemyMoves.cs): its fields show in the
*    Inspector, and the move around it says when it is used. The hits use the
*    enemy's weapon damage (Damage = the weapon's Damage x the enemy's Damage
*    Multiplier x the move's), or its Unarmed Damage while it has no weapon.
*
*      Charge     winds up, then dashes along a lane, hitting what it runs
*                 into (the Spinner's charge, for any enemy)
*      Ground Slam  a circle of damage round itself or at the target's feet
*      Leap       jumps to the target and lands with a slam
*      Teleport   vanishes and appears behind, beside, in front of or away
*                 from the target
*      Summon     calls other enemies round itself (up to a number alive)
*      Shield     takes no damage for a time (or only from the front)
*
*    The enemy keeps the state of each (the attack objects are shared by
*    every enemy of the asset).
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    /// <summary>Winds up, then dashes straight at the target's position, hitting it once if it runs into it.</summary>
    [Serializable]
    public sealed class ChargeAttack : EnemyAttack
    {
        [Min(0.1f)] [Tooltip("Dash speed, metres per second")] public float Speed = 12f;
        [Min(0.05f)] [Tooltip("Longest dash, seconds (distance = Speed x this)")] public float DashSeconds = 0.75f;
        [Min(0.1f)] [Tooltip("How close counts as running into the target, metres")] public float HitRadius = 0.8f;
        [Min(0f)] [Tooltip("The target is knocked away this fast, m/s (0 = no knockback)")] public float KnockbackSpeed = 32f;
        [Min(0f)] [Tooltip("... for this long, seconds")] public float KnockbackSeconds = 0.65f;
        [Min(0f)] [Tooltip("Seconds it stands after the dash")] public float RecoverySeconds = 0.8f;
        [Tooltip("Spins its body while winding up and dashing (the Spinner)")] public bool Spin;

        public float Length { get { return Speed * DashSeconds; } }

        public override AttackShape Shape(Enemy enemy) { return AttackShape.Box(Length, 2f * HitRadius, 4f, 2.5f); }
        public override AttackShape PreviewShape(PartData weapon) { return Shape(null); }
        public override bool Begin(Enemy enemy) { return enemy.BeginCharge(this); }
        public override void Release(Enemy enemy) { enemy.StartCharge(); }
        public override bool Tick(Enemy enemy, float deltaTime, bool released) { return enemy.TickCharge(deltaTime, released); }
        public override void End(Enemy enemy) { enemy.EndCharge(); }
        public override void PreviewRelease(AttackPreview preview) { preview.Dash(Length, DashSeconds, HitRadius, 0f, 0f); }
    }

    /// <summary>A circle of damage on the ground: round the enemy, or at the target's feet.</summary>
    [Serializable]
    public sealed class SlamAttack : EnemyAttack
    {
        [Min(0.1f)] [Tooltip("Radius of the circle, metres")] public float Radius = 4f;
        [Tooltip("At the target's feet (where it stood as the wind-up began). Off: round the enemy itself")] public bool AtTarget;
        [Min(0f)] [Tooltip("The target is knocked away this fast, m/s (0 = none)")] public float KnockbackSpeed;
        [ShowIf("KnockbackSpeed")] [Min(0f)] [Tooltip("... for this long, seconds")] public float KnockbackSeconds = 0.4f;
        [Tooltip("Spawned in the middle of the circle as it lands (empty = none)")] public Prefab Effect;

        public override AttackShape Shape(Enemy enemy) { return ShapeOf(); }
        public override AttackShape PreviewShape(PartData weapon) { return ShapeOf(); }

        AttackShape ShapeOf()
        {
            AttackShape shape = AtTarget ? AttackShape.Shot(0f) : AttackShape.Box(Radius, 2f * Radius, 4f, 3f);
            return shape.WithCircle(Radius, AtTarget);
        }

        public override void Release(Enemy enemy) { enemy.SlamAt(enemy.CircleCentre, Radius, KnockbackSpeed, KnockbackSeconds, Effect); }
        public override void PreviewRelease(AttackPreview preview) { preview.Circle(AtTarget, Radius); }
    }

    /// <summary>Jumps to the target (stopping short of it) and lands with a slam.</summary>
    [Serializable]
    public sealed class LeapAttack : EnemyAttack
    {
        [Min(0f)] [Tooltip("Lands this far short of the target, metres")] public float StopShort = 2f;
        [Min(0.1f)] [Tooltip("Seconds in the air")] public float AirSeconds = 0.8f;
        [Min(0f)] [Tooltip("How high the jump looks, metres")] public float Height = 3f;
        [Min(0f)] [Tooltip("Radius of the landing slam, metres (0 = it lands without a hit)")] public float LandingRadius = 3f;
        [Tooltip("Spawned where it lands (empty = none)")] public Prefab Effect;

        public override AttackShape Shape(Enemy enemy) { return AttackShape.Shot(0f).WithCircle(Math.Max(0.5f, LandingRadius), true); }
        public override AttackShape PreviewShape(PartData weapon) { return Shape(null); }
        public override bool Begin(Enemy enemy) { return enemy.BeginLeap(this); }
        public override void Release(Enemy enemy) { enemy.StartLeap(); }
        public override bool Tick(Enemy enemy, float deltaTime, bool released) { return released && enemy.TickLeap(deltaTime); }
        public override void End(Enemy enemy) { enemy.EndLeap(); }
        public override void PreviewRelease(AttackPreview preview) { preview.Leap(StopShort, AirSeconds, Height, LandingRadius); }
    }

    public enum TeleportPlace { BehindTarget, BesideTarget, InFrontOfTarget, AwayFromTarget }

    /// <summary>Vanishes and appears somewhere else near the target, facing it.</summary>
    [Serializable]
    public sealed class TeleportAttack : EnemyAttack
    {
        [Tooltip("Where it appears")] public TeleportPlace Place = TeleportPlace.BehindTarget;
        [Min(0.5f)] [Tooltip("Metres from the target (Away: from where it stands now)")] public float Distance = 3f;
        [Tooltip("Spawned where it leaves (empty = none)")] public Prefab LeaveEffect;
        [Tooltip("Spawned where it appears (empty = none)")] public Prefab ArriveEffect;

        public override AttackShape Shape(Enemy enemy) { return AttackShape.Ability(); }
        public override AttackShape PreviewShape(PartData weapon) { return AttackShape.Ability(); }
        public override bool Begin(Enemy enemy) { return true; }
        public override void Release(Enemy enemy) { enemy.Teleport(this); }
        public override void PreviewRelease(AttackPreview preview) { preview.Teleport(Place, Distance); }
    }

    /// <summary>Calls other enemies round itself.</summary>
    [Serializable]
    public sealed class SummonAttack : EnemyAttack
    {
        [Tooltip("The enemy prefab it calls (Prefabs/...)")] public Prefab Enemy;
        [Min(1)] [Tooltip("How many each time")] public int Count = 2;
        [Min(0.5f)] [Tooltip("They appear this far round it, metres")] public float Radius = 4f;
        [Min(1)] [Tooltip("No more than this many of its summons alive at once (it won't use the move while that many are)")] public int MaxAlive = 4;
        [Tooltip("Spawned where each appears (empty = none)")] public Prefab Effect;

        public override AttackShape Shape(Enemy enemy) { return AttackShape.Ability(); }
        public override AttackShape PreviewShape(PartData weapon) { return AttackShape.Ability(); }
        public override bool Usable(Enemy enemy) { return Enemy != null && enemy.SummonsAlive(this) < MaxAlive; }
        public override bool PreviewUsable() { return Enemy != null; }
        public override bool Begin(Enemy enemy) { return true; }
        public override void Release(Enemy enemy) { enemy.Summon(this); }
        public override void PreviewRelease(AttackPreview preview) { preview.Spawn(Count, Radius); }
    }

    /// <summary>Takes no damage for a time: from anywhere, or only from in front.</summary>
    [Serializable]
    public sealed class ShieldAbility : EnemyAttack
    {
        [Min(0.1f)] [Tooltip("Seconds the shield lasts")] public float Seconds = 4f;
        [Tooltip("Only blocks hits from in front (a hit from behind gets through)")] public bool FrontOnly;
        [ShowIf("FrontOnly")] [Min(0f)] [Tooltip("Degrees either side of straight ahead it covers")] public float FrontAngle = 70f;
        [Tooltip("Shown on it while the shield is up (empty = none)")] public Prefab Effect;

        public override AttackShape Shape(Enemy enemy) { return AttackShape.Ability(); }
        public override AttackShape PreviewShape(PartData weapon) { return AttackShape.Ability(); }
        public override bool Usable(Enemy enemy) { return !enemy.Shielded; }
        public override bool Begin(Enemy enemy) { return true; }
        public override void Release(Enemy enemy) { enemy.RaiseShield(this); }
        public override void PreviewRelease(AttackPreview preview) { preview.Bubble(Seconds); }
    }

    public sealed partial class Enemy
    {
        /// <summary>The damage of one hit of the current move: its weapon's (x the multipliers), or its Unarmed Damage.</summary>
        public float HitDamage { get { return (HasUsableWeapon ? equippedWeapon.Damage * weaponDamageMultiplier : damage) * moveDamageScale; } }

        /// <summary>A move's default Begin: a place in the horde's melee ring for a melee move.</summary>
        internal bool AdmitMove() { return AdmitMeleeAttack(); }

        /// <summary>Where the current move's circle is (its warning, and where it lands).</summary>
        public Vector3 CircleCentre { get { return circleCentre; } }
        Vector3 circleCentre;

        // The ground straight under a point (or the point itself if there is none in reach).
        Vector3 GroundUnder(Vector3 at)
        {
            RaycastHit hit;
            if (Physics.Raycast(at + Vector3.Up * 2f, Vector3.Up * -1f, out hit, 8f, MovementQueryMask, Entity)) return hit.Point;
            return at;
        }

        // A spot the enemy can stand on: ground under it that is flat enough (and on the nav mesh, if
        // there is one). origin = where its root would be standing there.
        bool StandableAt(Vector3 at, out Vector3 origin)
        {
            origin = at;
            RaycastHit hit;
            if (!Physics.Raycast(at + Vector3.Up * 3f, Vector3.Up * -1f, out hit, 10f, MovementQueryMask, Entity) || hit.Normal.Y < .7f) return false;
            if (Navigation.IsBaked && !Navigation.IsWalkable(hit.Point)) return false;
            origin = hit.Point + Vector3.Up * physicalBaseOffset;
            return true;
        }

        // Hits the move's target if it stands inside a circle on the ground.
        internal void SlamAt(Vector3 centre, float radius, float knockbackSpeed, float knockbackSeconds, Prefab effect)
        {
            if (effect != null) effect.Instantiate(centre, Quaternion.Identity);
            if (attackTarget == null || attackTarget.IsDead || attackTarget.Entity == null || !attackTarget.Entity.IsActive) return;
            Entity victim = attackTarget.Entity;
            Vector3 offset = victim.Transform.WorldPosition - centre;
            Vector3 flat = new Vector3(offset.X, 0f, offset.Z);
            if (flat.Length > radius + 0.5f || Math.Abs(offset.Y) > 3f) return;
            Vector3 outward = flat.Length > 0.01f ? flat.Normalized : strikeFacing;
            if (!attackTarget.ApplyDamageFrom(HitDamage, outward, HitStyle.Crush)) return;
            IKnockbackReceiver shoved = attackTarget as IKnockbackReceiver;
            if (shoved != null && knockbackSpeed > 0f)
                shoved.ApplyKnockback(outward, knockbackSpeed, knockbackSeconds);
            IHurtFeedback hurt = attackTarget as IHurtFeedback;
            if (hurt != null) hurt.ConfirmHurtBy(Entity);
        }

        // ---- Leap ----------------------------------------------------------------------------------

        LeapAttack leap;
        Vector3 leapHeading, leapBodyRest;
        float leapDistance, leapAge;
        bool leaping;

        internal bool BeginLeap(LeapAttack attack)
        {
            if (attackTarget == null || !CanHoldForSpecial()) return false;
            Vector3 offset = Flat(attackTarget.Entity.Transform.WorldPosition - Position);
            float distance = offset.Length - attack.StopShort;
            if (distance < 1f) return false;   // close enough already
            leapHeading = offset.Normalized;
            Vector3 landing;
            if (!StandableAt(Position + leapHeading * distance, out landing)) return false;
            leap = attack;
            leapDistance = distance;
            HoldForSpecial();
            circleCentre = GroundUnder(landing);
            return true;
        }

        internal void StartLeap()
        {
            if (leap == null) return;
            leaping = true;
            leapAge = 0f;
            if (body != null) leapBodyRest = body.Transform.Position;
            StartDirectedMovement(leapHeading, leapDistance / Math.Max(0.1f, leap.AirSeconds), leap.AirSeconds);
        }

        internal bool TickLeap(float dt)
        {
            if (!leaping || leap == null) return false;
            leapAge += dt;
            CurrentAction = "Leap";
            Vector3 from, to;
            bool moving = AdvanceDirectedMovement(dt, out from, out to);
            float t = MechMath.Clamp01(leapAge / Math.Max(0.1f, leap.AirSeconds));
            if (body != null)
                body.Transform.Position = leapBodyRest + Vector3.Up * (4f * leap.Height * t * (1f - t) / Math.Max(.001f, Math.Abs(Transform.Scale.Y)));
            if (moving && leapAge < leap.AirSeconds + 0.3f) return true;
            // Landed.
            LeapAttack landed = leap;
            EndLeap();
            if (landed.LandingRadius > 0f || landed.Effect != null)
                SlamAt(GroundUnder(Position), landed.LandingRadius, 0f, 0f, landed.Effect);
            return false;
        }

        internal void EndLeap()
        {
            if (!leaping && leap == null) return;
            if (leaping && body != null && body.IsAlive) body.Transform.Position = leapBodyRest;
            leaping = false;
            leap = null;
            if (Entity.IsAlive && HasComponent<RigidBody>() && !RigidBody.IsKinematic) SetPlanarSpeed(Vector3.Zero);
            ReleaseSpecialMovement();
        }

        // ---- Teleport ------------------------------------------------------------------------------

        internal void Teleport(TeleportAttack attack)
        {
            if (attackTarget == null || attackTarget.Entity == null) return;
            Vector3 target = attackTarget.Entity.Transform.WorldPosition;
            Vector3 toEnemy = Flat(Position - target);
            if (toEnemy.Length < 0.01f) toEnemy = Facing * -1f;
            toEnemy = toEnemy.Normalized;
            Vector3 targetFacing = Flat(attackTarget.Entity.Transform.Forward * -1f);   // mechs and golems face -Forward
            if (targetFacing.Length < 0.01f) targetFacing = toEnemy * -1f;
            targetFacing = targetFacing.Normalized;
            Vector3 side = Volley.Right(targetFacing) * (random.NextDouble() < 0.5 ? -1f : 1f);
            Vector3 wanted;
            switch (attack.Place)
            {
                case TeleportPlace.BehindTarget: wanted = target - targetFacing * attack.Distance; break;
                case TeleportPlace.InFrontOfTarget: wanted = target + targetFacing * attack.Distance; break;
                case TeleportPlace.BesideTarget: wanted = target + side * attack.Distance; break;
                default: wanted = Position + toEnemy * attack.Distance; break;
            }
            // The spot asked for, else a few round it, until one can be stood on.
            Vector3 centre = attack.Place == TeleportPlace.AwayFromTarget ? Position : target;
            Vector3 origin = Position;
            bool found = false;
            for (int i = 0; i < 8 && !found; i++)
            {
                Vector3 offset = wanted - centre;
                double turn = (i == 0 ? 0 : ((i + 1) / 2) * (i % 2 == 0 ? -1 : 1)) * Math.PI / 6.0;
                var rotated = new Vector3((float)(offset.X * Math.Cos(turn) - offset.Z * Math.Sin(turn)), 0f,
                                          (float)(offset.X * Math.Sin(turn) + offset.Z * Math.Cos(turn)));
                found = StandableAt(centre + rotated, out origin);
            }
            if (!found) return;
            if (attack.LeaveEffect != null) attack.LeaveEffect.Instantiate(Position, Transform.WorldRotation);
            if (HasComponent<RigidBody>()) RigidBody.Velocity = Vector3.Zero;
            Transform.WorldPosition = origin;
            Vector3 look = Flat(target - origin);
            if (look.Length > 0.01f) Transform.WorldRotation = Quaternion.LookRotation(look.Normalized * -1f, Vector3.Up);   // it faces -Forward (Facing)
            strikeFacing = Facing;
            if (attack.ArriveEffect != null) attack.ArriveEffect.Instantiate(origin, Transform.WorldRotation);
        }

        // ---- Summon --------------------------------------------------------------------------------

        readonly Dictionary<SummonAttack, List<Entity>> summons = new Dictionary<SummonAttack, List<Entity>>();

        /// <summary>How many enemies this Summon move of this enemy has alive now.</summary>
        public int SummonsAlive(SummonAttack attack)
        {
            List<Entity> list;
            if (attack == null || !summons.TryGetValue(attack, out list)) return 0;
            list.RemoveAll(e => e == null || !e.IsAlive || !e.IsActive || (e.GetComponent<Enemy>() != null && e.GetComponent<Enemy>().IsDead));
            return list.Count;
        }

        internal void Summon(SummonAttack attack)
        {
            if (attack.Enemy == null) return;
            List<Entity> list;
            if (!summons.TryGetValue(attack, out list)) summons[attack] = list = new List<Entity>();
            int room = Math.Max(0, attack.MaxAlive - SummonsAlive(attack));
            int count = Math.Min(attack.Count, room);
            double start = random.NextDouble() * Math.PI * 2.0;
            for (int i = 0; i < count; i++)
            {
                double angle = start + i * Math.PI * 2.0 / Math.Max(1, count);
                Vector3 at = Position + new Vector3((float)Math.Cos(angle), 0f, (float)Math.Sin(angle)) * attack.Radius;
                Vector3 ground;
                if (!StandableAt(at, out ground)) continue;
                ground = GroundUnder(at);
                Entity spawned = attack.Enemy.Instantiate(ground + Vector3.Up * 0.4f, Transform.WorldRotation);
                if (spawned == null) continue;
                list.Add(spawned);
                if (attack.Effect != null) attack.Effect.Instantiate(ground, Quaternion.Identity);
                Enemy summoned = spawned.GetComponent<Enemy>();
                if (summoned != null) summoned.Wake();
            }
        }

        // ---- Shield --------------------------------------------------------------------------------

        float shieldUntil = -1f, shieldAngle;
        bool shieldFrontOnly;
        Entity shieldEffect;
        Vector3? hitFrom;   // where the hit being taken came from, when known

        /// <summary>A Shield move is up.</summary>
        public bool Shielded { get { return Time.ElapsedTime < shieldUntil; } }

        internal void RaiseShield(ShieldAbility attack)
        {
            shieldUntil = Time.ElapsedTime + attack.Seconds;
            shieldFrontOnly = attack.FrontOnly;
            shieldAngle = attack.FrontAngle;
            if (shieldEffect != null && shieldEffect.IsAlive) Destroy(shieldEffect);
            shieldEffect = null;
            if (attack.Effect != null)
            {
                shieldEffect = attack.Effect.Instantiate(Position, Transform.WorldRotation);
                if (shieldEffect != null) shieldEffect.Transform.SetParent(Entity, true);
            }
        }

        // Does the shield stop this hit?
        bool ShieldBlocks()
        {
            if (!Shielded) return false;
            if (!shieldFrontOnly || !hitFrom.HasValue) return true;
            Vector3 from = Flat(hitFrom.Value - Position);
            if (from.Length < 0.01f) return true;
            double angle = Math.Acos(Math.Max(-1.0, Math.Min(1.0, Vector3.Dot(from.Normalized, Facing)))) * 180.0 / Math.PI;
            return angle <= shieldAngle;
        }

        void UpdateShield()
        {
            if (shieldEffect != null && (!Shielded || IsDead))
            {
                if (shieldEffect.IsAlive) Destroy(shieldEffect);
                shieldEffect = null;
            }
        }
    }
}
