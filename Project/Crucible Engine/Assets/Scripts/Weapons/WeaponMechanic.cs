/*************************************************************************
* \file:         WeaponMechanic.cs
* \brief         What a weapon does beyond its shared stats: a shotgun's
*                pellets, a hook's pull, the Tesla coil's chain. Each kind is
*                a C# class (Mechanics.cs) AND a data asset of that class
*                (Assets/Data/Mechanics), so its numbers are edited in the
*                Editor like any part's.
*
* \details
*    Composition: a PartData has up to two mechanic slots (Mechanic,
*    ExtraMechanic). A shotgun part points at "Shotgun.asset"; a shotgun
*    that also heals would fill the second slot with a Lifesteal asset. No
*    weapon class hierarchy, no switch over weapon kinds in the player.
*
*    The mechanic decides and holds the numbers; the wielder (IWeaponUser:
*    MechPlayer, or an Enemy) provides what only it can do - find targets
*    in its own way, deal damage with its hit feedback, move its own body.
*    A mechanic a wielder can't carry out says so (CanBeUsedBy), and that
*    wielder refuses the weapon (an enemy with a Shield, for example).
*
*    Every hook has a "do nothing special" default, so a mechanic overrides
*    only what it changes. Mechanic assets are shared: keep no per-shot
*    state in them (the wielder keeps a running hook pull or rock sweep).
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    /// <summary>What a mechanic may ask of whoever fires the weapon (MechPlayer, Enemy).</summary>
    public interface IWeaponUser
    {
        Entity Entity { get; }
        /// <summary>Where melee and special attacks start from (the chest, about half a metre up).</summary>
        Vector3 AttackOrigin { get; }
        /// <summary>The way the wielder faces, flat.</summary>
        Vector3 AttackFacing { get; }

        /// <summary>The nearest valid target within range of origin with a clear line (preferred first), or null.</summary>
        MechCombatTargets.Target FindWeaponTarget(Vector3 origin, float range, MechCombatTargets.Target preferred,
                                                  List<MechCombatTargets.Target> excluded);
        /// <summary>No level geometry between origin and point.</summary>
        bool HasWeaponLine(Vector3 origin, Vector3 point);
        /// <summary>Damages one target with this wielder's hit feedback. Returns the health it actually took.</summary>
        float HitWithWeapon(MechCombatTargets.Target target, float damage, Vector3 origin, MechHitKind kind, Vector3 direction);
        /// <summary>Damages everything in a box in front (and a splash at its far end). Calls back OnDamageDealt.</summary>
        void ResolveWeaponBox(MechWeapon weapon, Vector3 origin, Vector3 forward, float reach, float width,
                              float damage, float splashRadius, float splashDamage);
        void Heal(float amount);

        // Effects that last beyond the attack. A wielder without the body for one returns false.
        bool StartHookPull(MechWeapon weapon, HookMechanic hook, Vector3 point);
        bool StartDamageBlock(MechWeapon weapon, float seconds);
        bool StartRockSweep(MechWeapon weapon, RockRingMechanic ring, float damage);
        bool StartPunchCombo(MechWeapon weapon, PunchComboMechanic combo, Vector3 direction, float damageScale);
        /// <summary>Which of the effects above this wielder can carry out (Shield, Hook... need a mech body).</summary>
        bool SupportsLastingEffects { get; }
        /// <summary>The Bullet firings this wielder has going (PartData.Bullet); it updates them every frame.</summary>
        BulletVolleys Volleys { get; }
    }

    /// <summary>Base class of weapon mechanics. See the file header.</summary>
    public abstract class WeaponMechanic : ScriptableObject
    {
        /// <summary>Shown in the Inspector, logs and the swap card, e.g. "Shotgun".</summary>
        public string DisplayName = "";

        /// <summary>Can this wielder carry out the mechanic? (Enemies have no hook pull or shield.)</summary>
        public virtual bool CanBeUsedBy(IWeaponUser user) { return true; }

        // ---- Shots (projectile weapons) -----------------------------------------------

        /// <summary>Projectiles per attack (shotgun pellets, a salvo's rockets).</summary>
        public virtual int ShotCount(MechWeapon weapon) { return 1; }
        /// <summary>Rounds one attack uses up.</summary>
        public virtual int AmmoCost(MechWeapon weapon, int shots) { return 1; }
        /// <summary>One projectile's damage when an attack fires several.</summary>
        public virtual float DamagePerShot(float damage, int shots) { return damage; }
        /// <summary>Moves / turns projectile i of count away from the aimed line (frame looks along it).</summary>
        public virtual void ShapeShot(int index, int count, Quaternion frame, Random random, ref Vector3 start, ref Vector3 heading) {}
        /// <summary>A point the projectile arcs onto instead of flying straight (mortar), or null.</summary>
        public virtual Vector3? ArcTarget(PartData part, Vector3 muzzle, Vector3 aimPoint) { return null; }
        /// <summary>A projectile of this weapon touched something (a hook catching).</summary>
        public virtual void OnShotContact(IWeaponUser user, MechWeapon weapon, Entity hit, Vector3 point) {}

        // ---- Special attacks (Attack = Special) and melee ---------------------------------

        /// <summary>The attack only happens with a target in range (the tentacles, the coil).</summary>
        public virtual bool NeedsTarget { get { return false; } }
        /// <summary>A shoulder weapon keeps firing while its key is held (arms always do).</summary>
        public virtual bool FiresWhileHeld { get { return false; } }
        /// <summary>The special attack itself. damage already includes the wielder's multipliers.</summary>
        public virtual void UseSpecial(IWeaponUser user, MechWeapon weapon, MechCombatTargets.Target target, float damage) {}
        /// <summary>A melee swing with an authored box (MeleeWidth) just landed; true if it took over the follow-up.</summary>
        public virtual bool AfterMeleeSwing(IWeaponUser user, MechWeapon weapon, Vector3 direction, float damageScale) { return false; }
        /// <summary>This weapon's hit took \`dealt\` health off a target (lifesteal).</summary>
        public virtual void OnDamageDealt(IWeaponUser user, MechWeapon weapon, float dealt) {}

        // ---- Helpers for the wielders --------------------------------------------------

        /// <summary>The part's mechanics, first slot first; never null entries.</summary>
        public static IEnumerable<WeaponMechanic> Of(PartData part)
        {
            if (part == null) yield break;
            if (part.Mechanic != null) yield return part.Mechanic;
            if (part.ExtraMechanic != null && part.ExtraMechanic != part.Mechanic) yield return part.ExtraMechanic;
        }

        /// <summary>The part's mechanic of type T, or null.</summary>
        public static T Find<T>(PartData part) where T : WeaponMechanic
        {
            foreach (WeaponMechanic mechanic in Of(part)) { var found = mechanic as T; if (found != null) return found; }
            return null;
        }

        public static int ShotsFor(MechWeapon weapon)
        {
            int shots = 1;
            foreach (WeaponMechanic mechanic in Of(weapon.Def)) shots = Math.Max(shots, mechanic.ShotCount(weapon));
            return shots;
        }

        public static int AmmoFor(MechWeapon weapon, int shots)
        {
            int cost = 1;
            foreach (WeaponMechanic mechanic in Of(weapon.Def)) cost = Math.Max(cost, mechanic.AmmoCost(weapon, shots));
            return cost;
        }

        public static bool AnyNeedsTarget(PartData part)
        {
            foreach (WeaponMechanic mechanic in Of(part)) if (mechanic.NeedsTarget) return true;
            return false;
        }

        public static bool AnyFiresWhileHeld(PartData part)
        {
            foreach (WeaponMechanic mechanic in Of(part)) if (mechanic.FiresWhileHeld) return true;
            return false;
        }

        /// <summary>Every mechanic of the part can be carried out by this wielder.</summary>
        public static bool Usable(PartData part, IWeaponUser user)
        {
            foreach (WeaponMechanic mechanic in Of(part)) if (!mechanic.CanBeUsedBy(user)) return false;
            return true;
        }

        public override string ToString() { return string.IsNullOrEmpty(DisplayName) ? AssetName : DisplayName; }
    }

    /// <summary>
    /// Firing a weapon's projectiles: the one routine the player and enemies share (Unity's
    /// RangedAttack.Fire). Mechanics shape the volley; MechProjectile does the flight and hits.
    /// </summary>
    public static class WeaponShots
    {
        /// <summary>
        /// Spawns \`count\` projectiles of the weapon from muzzle along direction. damageScale
        /// multiplies the part's damage (the wielder's buffs, an enemy's multiplier). Returns
        /// false if none could be spawned.
        /// </summary>
        public static bool Fire(IWeaponUser user, MechWeapon weapon, Prefab projectile, Vector3 muzzle, Vector3 direction,
                                Vector3 aimPoint, int count, float damageScale, Random random,
                                float speedMultiplier = 1f, CombatHealth enemyTarget = null, Vector3? groundTarget = null,
                                MechPart hitSoundPart = null, int hitSoundAttack = 0)
        {
            PartData part = weapon.Def;
            if (part != null && part.Bullet != null && user.Volleys != null)
                return FireBullet(user, weapon, part, projectile, muzzle, direction, aimPoint, damageScale, speedMultiplier,
                                   enemyTarget, groundTarget, hitSoundPart, hitSoundAttack);
            Quaternion frame = Quaternion.LookRotation(direction, Vector3.Up);
            float damage = damageScale;
            Vector3? arc = null;
            Action<Entity, Vector3> contact = null;
            foreach (WeaponMechanic mechanic in WeaponMechanic.Of(part))
            {
                damage = mechanic.DamagePerShot(damage, count);
                if (arc == null) arc = mechanic.ArcTarget(part, muzzle, aimPoint);
                WeaponMechanic m = mechanic;
                contact += (hit, point) => m.OnShotContact(user, weapon, hit, point);
            }

            bool spawned = false;
            for (int i = 0; i < count; i++)
            {
                Vector3 start = muzzle, heading = direction;
                foreach (WeaponMechanic mechanic in WeaponMechanic.Of(part))
                    mechanic.ShapeShot(i, count, frame, random, ref start, ref heading);
                Entity shot = ProjectilePool.Spawn(projectile, start, Quaternion.LookRotation(heading, Vector3.Up));   // reused if one is idle
                if (shot == null) continue;
                MechProjectile.Fire(shot, part, user.Entity, heading, damage, speedMultiplier: speedMultiplier,
                    onContact: contact, arcTarget: arc, enemyTarget: enemyTarget, groundTarget: groundTarget,
                    hitSoundPart: hitSoundPart, hitSoundAttack: hitSoundAttack);
                spawned = true;
            }
            return spawned;
        }

        // The part's Bullet, started on the wielder's volleys. A pattern keeps firing for a while, so
        // its muzzle and aim ride along with the wielder: both are kept in the wielder's own frame
        // (right, up, facing) and turned with it. It aims where the classic shot would (the aim point),
        // following the target while it lives: the enemy's victim, or the player's locked-on target
        // (the aim point is then exactly its aim position - no snapping to targets near the crosshair).
        // groundTarget: an enemy's committed ground shot (the Heavy Cannon), as in the classic path.
        static bool FireBullet(IWeaponUser user, MechWeapon weapon, PartData part, Prefab projectile, Vector3 muzzle, Vector3 direction,
                                Vector3 aimPoint, float damageScale, float speedMultiplier, CombatHealth enemyTarget,
                                Vector3? groundTarget, MechPart hitSoundPart, int hitSoundAttack)
        {
            Vector3 origin = user.AttackOrigin;
            Vector3 facing = user.AttackFacing;
            Vector3 muzzleLocal = ToLocal(muzzle - origin, facing);
            Vector3 aimLocal = ToLocal(direction, facing);

            Func<Vector3?> target;
            if (enemyTarget != null)
            {
                Vector3 offset = aimPoint - enemyTarget.Entity.Transform.WorldPosition;
                target = () => enemyTarget.IsDead || enemyTarget.Entity == null || !enemyTarget.Entity.IsActive
                    ? (Vector3?)null : enemyTarget.Entity.Transform.WorldPosition + offset;
            }
            else
            {
                MechCombatTargets.Target locked = user.FindWeaponTarget(aimPoint, 0.05f, null, null);
                target = () => locked != null && locked.Entity != null && locked.Entity.IsAlive && locked.Entity.IsActive
                    ? locked.AimPosition : (Vector3?)aimPoint;
            }
            // The mechanics' hit effects (the Hook's pull) still run when a Bullet touches something.
            Action<Entity, Vector3> contact = null;
            foreach (WeaponMechanic mechanic in WeaponMechanic.Of(part))
            {
                WeaponMechanic m = mechanic;
                contact += (hit, point) => m.OnShotContact(user, weapon, hit, point);
            }
            return user.Volleys.Start(part, projectile, damageScale,
                () => user.AttackOrigin + ToWorld(muzzleLocal, user.AttackFacing),
                () => ToWorld(aimLocal, user.AttackFacing).Normalized,
                target, enemyTarget, speedMultiplier, hitSoundPart, hitSoundAttack, groundTarget, contact);
        }

        static Vector3 ToLocal(Vector3 v, Vector3 facing)
        {
            Vector3 f = MechMath.Flat(facing).Normalized;
            Vector3 right = Vector3.Cross(Vector3.Up, f).Normalized;
            return new Vector3(Vector3.Dot(v, right), v.Y, Vector3.Dot(v, f));
        }

        static Vector3 ToWorld(Vector3 local, Vector3 facing)
        {
            Vector3 f = MechMath.Flat(facing).Normalized;
            Vector3 right = Vector3.Cross(Vector3.Up, f).Normalized;
            return right * local.X + Vector3.Up * local.Y + f * local.Z;
        }
    }
}
