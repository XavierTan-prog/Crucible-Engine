/*************************************************************************
* \file:         Mechanics.cs
* \brief         The weapon mechanics (WeaponMechanic.cs). One class each;
*                each has one data asset in Assets/Data/Mechanics holding
*                its numbers. The defaults below are the values the game
*                used when they were written in MechPlayer.
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    /// <summary>Several pellets in a random cone per pull; the damage is split between them.</summary>
    public sealed class ShotgunMechanic : WeaponMechanic
    {
        public int Pellets = 6;
        public float SpreadDegrees = 8f;      // the cone's half angle

        public override int ShotCount(MechWeapon weapon) { return Math.Max(1, Pellets); }
        public override float DamagePerShot(float damage, int shots) { return shots > 1 ? damage / shots : damage; }
        public override void ShapeShot(int index, int count, Quaternion frame, Random random, ref Vector3 start, ref Vector3 heading)
        {
            double azimuth = random.NextDouble() * 2 * Math.PI;
            float radius = (float)(Math.Sqrt(random.NextDouble()) * Math.Tan(SpreadDegrees * Math.PI / 180));
            var offset = new Vector3((float)Math.Cos(azimuth) * radius, (float)Math.Sin(azimuth) * radius, -1);
            heading = (frame * offset).Normalized;
        }
    }

    /// <summary>Katyusha: the whole magazine at once, in a two-row grid fanned left to right.</summary>
    public sealed class SalvoMechanic : WeaponMechanic
    {
        public float FanDegrees = 8f;         // from the first rocket's heading to the last's
        public float Spacing = 0.3f;          // metres between rockets in the launch grid

        public override int ShotCount(MechWeapon weapon) { return Math.Max(1, weapon.UsesAmmo ? weapon.MagazineRounds : 1); }
        public override int AmmoCost(MechWeapon weapon, int shots) { return shots; }
        public override void ShapeShot(int index, int count, Quaternion frame, Random random, ref Vector3 start, ref Vector3 heading)
        {
            int columns = (count + 1) / 2;
            int rows = count > 1 ? 2 : 1;
            var offset = new Vector3(index % columns - (columns - 1) * .5f, index / columns - (rows - 1) * .5f, 0);
            start += frame * (offset * Spacing);
            float angle = count > 1 ? (index / (float)(count - 1) - .5f) * FanDegrees : 0f;
            heading = Quaternion.AngleAxis(angle, Vector3.Up) * heading;
        }
    }

    /// <summary>Mortar: the shell arcs onto the aim point, no further than the weapon's range.</summary>
    public sealed class ArcMechanic : WeaponMechanic
    {
        public override Vector3? ArcTarget(PartData part, Vector3 muzzle, Vector3 aimPoint)
        {
            Vector3 offset = aimPoint - muzzle;
            return muzzle + MechMath.ClampLength(MechMath.Flat(offset), part.Range) + Vector3.Up * offset.Y;
        }
    }

    /// <summary>Hook: when the shot catches something, the mech is pulled to it.</summary>
    public sealed class HookMechanic : WeaponMechanic
    {
        public float PullSeconds = 2f;        // gives up after this long
        public float MaxPullSpeed = 24f;      // m/s
        public float StopDistance = 2f;       // metres short of the hooked point

        public override bool CanBeUsedBy(IWeaponUser user) { return user.SupportsLastingEffects; }
        public override void OnShotContact(IWeaponUser user, MechWeapon weapon, Entity hit, Vector3 point)
        {
            if (hit != null) user.StartHookPull(weapon, this, point);
        }
    }

    /// <summary>Shield: blocks incoming weapon damage for a moment.</summary>
    public sealed class ShieldMechanic : WeaponMechanic
    {
        public float BlockSeconds = 0.5f;

        public override bool CanBeUsedBy(IWeaponUser user) { return user.SupportsLastingEffects; }
        public override void UseSpecial(IWeaponUser user, MechWeapon weapon, MechCombatTargets.Target target, float damage)
        {
            user.StartDamageBlock(weapon, BlockSeconds);
        }
    }

    /// <summary>Giant rock on a rope: a sweep all the way round, hitting each target once.</summary>
    public sealed class RockRingMechanic : WeaponMechanic
    {
        public float SweepSeconds = 0.8f;
        public float DegreesPerSecond = 450f;
        public float HeightReach = 1.5f;      // metres above or below the chest it still hits

        public override bool CanBeUsedBy(IWeaponUser user) { return user.SupportsLastingEffects; }
        public override void UseSpecial(IWeaponUser user, MechWeapon weapon, MechCombatTargets.Target target, float damage)
        {
            user.StartRockSweep(weapon, this, damage);
        }

        /// <summary>
        /// One frame of a running sweep (the wielder keeps age and who was hit). The rock covers
        /// the ring between Range - SplashRadius and Range. Returns the new age.
        /// </summary>
        public float Tick(IWeaponUser user, MechWeapon weapon, float age, float damage, List<MechCombatTargets.Target> hit, float deltaTime)
        {
            float start = age * DegreesPerSecond;
            age = Math.Min(SweepSeconds, age + deltaTime);
            float end = age * DegreesPerSecond;
            Vector3 origin = user.AttackOrigin;
            float outer = weapon.Def.Range, inner = outer - weapon.Def.SplashRadius;
            var targets = new List<MechCombatTargets.Target>(MechCombatTargets.All);
            foreach (var target in targets)
            {
                if (target == null || target.Entity == null || !target.Entity.IsActive || hit.Contains(target)) continue;
                Vector3 offset = target.AimPosition - origin;
                float radial = MechMath.Flat(offset).Length;
                if (radial < inner || radial > outer || Math.Abs(offset.Y) > HeightReach) continue;
                float angle = (float)(Math.Atan2(offset.X, offset.Z) * 180 / Math.PI + 360) % 360;
                if (angle < start || angle > end || !user.HasWeaponLine(origin, target.AimPosition)) continue;
                hit.Add(target);
                user.HitWithWeapon(target, damage, origin, MechHitKind.Melee, MechMath.Flat(offset).Normalized);
            }
            return age;
        }
    }

    /// <summary>Tentacles: lash the target in range with a narrow box reaching just past it.</summary>
    public sealed class TentacleMechanic : WeaponMechanic
    {
        public float Width = 1.25f;
        public float ReachPastTarget = 0.5f;

        public override bool NeedsTarget { get { return true; } }
        public override void UseSpecial(IWeaponUser user, MechWeapon weapon, MechCombatTargets.Target target, float damage)
        {
            if (target == null) return;
            Vector3 origin = user.AttackOrigin;
            Vector3 aim = target.AimPosition - origin;
            user.ResolveWeaponBox(weapon, origin, aim.Normalized, Math.Min(weapon.Def.Range, aim.Length + ReachPastTarget), Width,
                damage, 0f, 0f);
        }
    }

    /// <summary>Tesla coil: a bolt that jumps from target to target.</summary>
    public sealed class ChainLightningMechanic : WeaponMechanic
    {
        public int MaxTargets = 5;
        public float JumpRange = 4f;          // metres from one target to the next

        public override bool NeedsTarget { get { return true; } }
        public override bool FiresWhileHeld { get { return true; } }
        public override void UseSpecial(IWeaponUser user, MechWeapon weapon, MechCombatTargets.Target target, float damage)
        {
            Vector3 origin = user.AttackOrigin;
            var hit = new List<MechCombatTargets.Target>(MaxTargets);
            for (int i = 0; i < MaxTargets && target != null; i++)
            {
                Vector3 point = target.AimPosition;
                hit.Add(target);
                user.HitWithWeapon(target, damage, origin, MechHitKind.Projectile, Vector3.Zero);
                target = user.FindWeaponTarget(point, JumpRange, null, hit);
                origin = point;
            }
        }
    }

    /// <summary>Scythe: heals the wielder by a share of the damage its hits deal.</summary>
    public sealed class LifestealMechanic : WeaponMechanic
    {
        public float Fraction = 0.1f;

        public override void OnDamageDealt(IWeaponUser user, MechWeapon weapon, float dealt)
        {
            if (dealt > 0f) user.Heal(dealt * Fraction);
        }
    }

    /// <summary>Punchy arm: the swing is followed by quick extra punches.</summary>
    public sealed class PunchComboMechanic : WeaponMechanic
    {
        public int FollowUpPunches = 2;
        public float MaxSpacing = 0.2f;           // seconds between punches at most...
        public float SpacingOfInterval = 0.49f;   // ...and no more than this share of the weapon's attack interval

        public override bool CanBeUsedBy(IWeaponUser user) { return user.SupportsLastingEffects; }
        public float Spacing(MechWeapon weapon) { return Math.Min(MaxSpacing, weapon.ShotInterval * SpacingOfInterval); }
        public override bool AfterMeleeSwing(IWeaponUser user, MechWeapon weapon, Vector3 direction, float damageScale)
        {
            return FollowUpPunches > 0 && user.StartPunchCombo(weapon, this, direction, damageScale);
        }
    }
}
