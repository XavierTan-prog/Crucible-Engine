using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    // The mech as a weapon wielder (IWeaponUser, Weapons/WeaponMechanic.cs). What a weapon does
    // beyond its stats is its mechanics' (Weapons/Mechanics.cs: numbers in Assets/Data/Mechanics);
    // this file carries out the effects that need the mech's body: the hook pull, the shield's
    // damage block, the rock sweep and the punch combo.
    public sealed partial class MechPlayer : IWeaponUser, IKnockbackReceiver, IHurtFeedback   // Combat/CombatContracts.cs
    {
        readonly Random projectileSpread = new Random();
        readonly float[] shieldUntil = new float[SocketCount];
        readonly List<RockSweep> rockSweeps = new List<RockSweep>();
        MechWeapon punchWeapon, hookWeapon;
        PunchComboMechanic punchCombo;
        HookMechanic hookMechanic;
        int punchesLeft;
        float punchAge, punchDamageScale, hookRemaining;
        Vector3 punchDirection, hookPoint;

        sealed class RockSweep
        {
            public MechWeapon Weapon;
            public RockRingMechanic Ring;
            public float Age, Damage;
            public readonly List<MechCombatTargets.Target> Hit = new List<MechCombatTargets.Target>();
        }

        // ---- IWeaponUser -----------------------------------------------------------------

        Vector3 IWeaponUser.AttackOrigin { get { return Transform.WorldPosition + Vector3.Up * .5f; } }
        Vector3 IWeaponUser.AttackFacing { get { return MechMath.Flat(Transform.Forward).Normalized; } }
        bool IWeaponUser.SupportsLastingEffects { get { return true; } }
        BulletVolleys IWeaponUser.Volleys { get { return volleys ?? (volleys = new BulletVolleys(Entity)); } }
        BulletVolleys volleys;   // Bullet firings (PartData.Bullet) still going
        MechCombatTargets.Target IWeaponUser.FindWeaponTarget(Vector3 origin, float range, MechCombatTargets.Target preferred,
                                                              List<MechCombatTargets.Target> excluded)
        {
            return FindWeaponTarget(origin, range, preferred, excluded);
        }
        bool IWeaponUser.HasWeaponLine(Vector3 origin, Vector3 point) { return HasWeaponLine(origin, point); }
        float IWeaponUser.HitWithWeapon(MechCombatTargets.Target target, float damage, Vector3 origin, MechHitKind kind, Vector3 direction)
        {
            return HitWithWeapon(target, damage, origin, kind, direction);
        }
        void IWeaponUser.ResolveWeaponBox(MechWeapon weapon, Vector3 origin, Vector3 forward, float reach, float width,
                                          float damage, float splashRadius, float splashDamage)
        {
            ResolveWeaponBox(weapon, origin, forward, reach, width, damage, splashRadius, splashDamage);
        }
        void IWeaponUser.Heal(float amount) { Health.Heal(amount); }

        bool IsStillEquipped(MechWeapon weapon)
        {
            return weapon != null && socketWeapons[(int)weapon.Socket] == weapon;
        }

        // Unity's RangedAttack.Fire, shared with enemies (WeaponShots); the mechanics shape the volley.
        bool FireWeaponProjectiles(MechWeapon weapon, Prefab projectile, Vector3 muzzle, Vector3 direction,
                                   Vector3 aimPoint, int count)
        {
            return WeaponShots.Fire(this, weapon, projectile, muzzle, direction, aimPoint, count, DamageMultiplier,
                projectileSpread, hitSoundPart: hitSoundPart, hitSoundAttack: hitSoundAttack);   // this attack's hit sound
        }

        // ---- Hook ---------------------------------------------------------------------------

        bool IWeaponUser.StartHookPull(MechWeapon weapon, HookMechanic hook, Vector3 point)
        {
            if (Health.IsDead || IsQuickBoosting || !IsStillEquipped(weapon)) return false;
            hookWeapon = weapon;
            hookMechanic = hook;
            hookPoint = point;
            hookRemaining = hook.PullSeconds;
            planarVelocity = Vector3.Zero;
            NotifyCombatAction();
            return true;
        }

        // SimpleMove exposes planar motion through the existing character controller.
        bool ApplyHookPull(bool boostPressed, float deltaTime)
        {
            if (hookRemaining <= 0f || hookMechanic == null) return false;
            Vector3 offset = MechMath.Flat(hookPoint - Transform.WorldPosition);
            float distance = offset.Length;
            float stop = hookMechanic.StopDistance;
            if (boostPressed || !IsStillEquipped(hookWeapon) || distance <= stop + .03f)
            {
                hookRemaining = 0f;
                return false;
            }
            hookRemaining -= deltaTime;
            KnockbackStep(deltaTime); // The active hook owns this motor step; the external impulse still expires.
            float speed = Math.Min(hookMechanic.MaxPullSpeed, (distance - stop) / deltaTime);
            body.SimpleMove(offset * (speed / distance));
            Velocity = body.Velocity;
            State = IsGrounded ? MechMovementState.Grounded : MechMovementState.Airborne;
            return true;
        }

        // ---- Shield ---------------------------------------------------------------------------

        bool IWeaponUser.StartDamageBlock(MechWeapon weapon, float seconds)
        {
            shieldUntil[(int)weapon.Socket] = Time.ElapsedTime + seconds;
            return true;
        }

        bool BlocksWeaponDamage()
        {
            float now = Time.ElapsedTime;
            foreach (var weapon in Weapons)
                if (weapon != null && now < shieldUntil[(int)weapon.Socket]) return true;
            return false;
        }

        // ---- Special weapons, melee boxes -----------------------------------------------------

        void UseSpecialWeapon(MechWeapon weapon, MechCombatTargets.Target target, float now)
        {
            float damage = weapon.Def.Damage * DamageMultiplier;
            foreach (WeaponMechanic mechanic in WeaponMechanic.Of(weapon.Def))
                mechanic.UseSpecial(this, weapon, target, damage);
        }

        void ResolveAuthoredMelee(MechWeapon weapon, Vector3 origin, Vector3 facing, float damageScale)
        {
            PartData def = weapon.Def;
            ResolveWeaponBox(weapon, origin + Vector3.Up * .5f, facing, def.Range, def.MeleeWidth,
                def.Damage * damageScale, def.SplashRadius, def.SplashDamage * damageScale);
        }

        void ResolveWeaponBox(MechWeapon weapon, Vector3 origin, Vector3 forward, float reach, float width, float damage,
                              float splashRadius, float splashDamage)
        {
            if (forward.Length < .01f) forward = Transform.Forward;
            Vector3 right = Vector3.Cross(forward, Vector3.Up).Normalized;
            if (right.Length < .01f) right = Transform.Right;
            Vector3 up = Vector3.Cross(right, forward).Normalized;
            Vector3 tip = origin + forward * reach;
            runeArea = AttackArea.Ahead(origin, forward, reach, width * .5f);
            var targets = new List<MechCombatTargets.Target>(MechCombatTargets.All);
            foreach (var target in targets)
            {
                if (!IsWeaponTarget(target)) continue;
                Vector3 offset = target.AimPosition - origin;
                float ahead = Vector3.Dot(offset, forward);
                bool inside = ahead >= 0 && ahead <= reach
                    && Math.Abs(Vector3.Dot(offset, right)) <= width * .5f && Math.Abs(Vector3.Dot(offset, up)) <= 1.5f;
                bool splash = splashRadius > 0f && (target.AimPosition - tip).Length <= splashRadius;
                if ((!inside && !splash) || !HasWeaponLine(origin, target.AimPosition)) continue;
                float actual = HitWithWeapon(target, inside ? damage : splashDamage, origin, MechHitKind.Melee, forward);
                if (weapon != null)
                    foreach (WeaponMechanic mechanic in WeaponMechanic.Of(weapon.Def))
                        mechanic.OnDamageDealt(this, weapon, actual);   // lifesteal
            }
            runeArea = null;
        }

        // ---- Punch combo, rock sweep --------------------------------------------------------

        bool IWeaponUser.StartPunchCombo(MechWeapon weapon, PunchComboMechanic combo, Vector3 direction, float damageScale)
        {
            punchWeapon = weapon;
            punchCombo = combo;
            punchesLeft = combo.FollowUpPunches;
            punchAge = 0f;
            punchDamageScale = damageScale;
            punchDirection = direction;
            return true;
        }

        bool IWeaponUser.StartRockSweep(MechWeapon weapon, RockRingMechanic ring, float damage)
        {
            rockSweeps.Add(new RockSweep { Weapon = weapon, Ring = ring, Damage = damage });
            return true;
        }

        void UpdateWeaponEffects(float deltaTime)
        {
            volleys?.Update(deltaTime);
            if (punchWeapon != null)
            {
                if (!IsStillEquipped(punchWeapon) || punchCombo == null) punchWeapon = null;
                else
                {
                    punchAge += deltaTime;
                    float spacing = punchCombo.Spacing(punchWeapon);
                    while (punchesLeft > 0 && punchAge >= spacing)
                    {
                        punchAge -= spacing;
                        punchesLeft--;
                        UseHitSoundOf(punchWeapon);
                        ResolveAuthoredMelee(punchWeapon, Transform.WorldPosition, punchDirection, punchDamageScale);
                        hitSoundPart = null;
                    }
                    if (punchesLeft == 0) punchWeapon = null;
                }
            }

            for (int i = rockSweeps.Count - 1; i >= 0; i--)
            {
                RockSweep sweep = rockSweeps[i];
                if (!IsStillEquipped(sweep.Weapon)) { rockSweeps.RemoveAt(i); continue; }
                UseHitSoundOf(sweep.Weapon);
                sweep.Age = sweep.Ring.Tick(this, sweep.Weapon, sweep.Age, sweep.Damage, sweep.Hit, deltaTime);
                hitSoundPart = null;
                if (sweep.Age >= sweep.Ring.SweepSeconds) rockSweeps.RemoveAt(i);
            }
        }

        void ClearWeaponEffects()
        {
            volleys?.Clear();
            punchWeapon = null;
            hookRemaining = 0f;
            rockSweeps.Clear();
            Array.Clear(shieldUntil, 0, shieldUntil.Length);
        }

        // ---- Targets ------------------------------------------------------------------------

        MechCombatTargets.Target FindWeaponTarget(Vector3 origin, float range, MechCombatTargets.Target preferred,
                                                   List<MechCombatTargets.Target> excluded)
        {
            if (IsWeaponTarget(preferred) && MechCombatTargets.All.Contains(preferred)
                && (preferred.AimPosition - origin).Length <= range && HasWeaponLine(origin, preferred.AimPosition)) return preferred;
            MechCombatTargets.Target nearest = null;
            float best = range;
            foreach (var target in MechCombatTargets.All)
            {
                if (!IsWeaponTarget(target) || (excluded != null && excluded.Contains(target))) continue;
                float distance = (target.AimPosition - origin).Length;
                if (distance > best || !HasWeaponLine(origin, target.AimPosition)) continue;
                nearest = target;
                best = distance;
            }
            return nearest;
        }

        static bool IsWeaponTarget(MechCombatTargets.Target target)
        {
            return target != null && target.Entity != null && target.Entity.IsActive;
        }

        bool HasWeaponLine(Vector3 origin, Vector3 point)
        {
            Vector3 offset = point - origin;
            return offset.Length < .001f || !Physics.Raycast(origin, offset.Normalized, out _, offset.Length,
                LayerMask.GetMask(PhysicsLayer.NonMoving), Entity);
        }

        float HitWithWeapon(MechCombatTargets.Target target, float damage, Vector3 origin, MechHitKind kind,
                            Vector3 meleeDirection = default(Vector3))
        {
            if (damage <= 0f || !IsWeaponTarget(target) || !MechCombatTargets.All.Contains(target)) return 0f;
            CombatHealth health = CombatHealth.Find(target.Entity);
            ZooEnemy zooEnemy = health == null ? target.Entity.GetComponent<ZooEnemy>() : null;
            float before = health != null ? health.CurrentHealth : zooEnemy != null ? zooEnemy.Health : 0f;
            if (kind == MechHitKind.Melee)
            {
                if (!ApplyMeleeDamage(target, damage, origin, meleeDirection)) return 0f;
            }
            else target.OnDamage(damage, origin);
            ConfirmHit(target.Entity, kind);
            float after = health != null ? health.CurrentHealth : zooEnemy != null ? zooEnemy.Health : 0f;
            return Math.Max(0f, before - Math.Max(0f, after));
        }
    }
}
