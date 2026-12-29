/*************************************************************************
* \file:         FireRune.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          24 December 2026
* \version       1.1
* \brief         Fire: an attack that hits sends a cloud of fire rolling
*                along, and what it hit burns for a while.
*
* \details
*    Every hit sets the golem it lands on alight. At most once per cooldown
*    (for each weapon) the attack also rolls a cloud, and every golem it hit
*    takes a little extra. Between two clouds a fast weapon therefore still
*    burns what it hits.
*
*    Only what the attack itself hits is hurt and burns. The cloud is looks
*    (FireCloud.cs): it stays inside the attack's area, so that the picture
*    never says more than what happens. Which one, by AttackArea:
*
*        a box ahead            forward from the swing
*        all round              a ring
*        a shot that burst      a column of fire (instead of the usual
*                               explosion, ShowBlast) that falls into a ring
*        a shot at one target   a small one, on through the target
*
*    A golem catches fire when the cloud gets to it; the damage does not
*    wait for that.
*
*    The extra cannot cause another cloud, because it is dealt with OnDamage
*    and not through ConfirmHit (WeaponEffect.cs).
*
* \history
*    -v1.0 First version, with an explosion around the target.
*    -v1.1 The rolling cloud and the column; nobody is
*          burned any more that the attack did not hit.
*
**************************************************************************/
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class FireRune : WeaponEffect
    {
        [Header("Extra damage")]
        [Min(0f)] [Tooltip("With each cloud, on every golem the attack hit, % of a strike")] public float SplashPercent = 10f;

        [Header("Burn")]
        [Min(0f)] [Tooltip("The whole burn on each golem, % of a strike")] public float BurnPercent = 40f;
        [Min(0.1f)] [Tooltip("How long the burn lasts")] public float BurnSeconds = 3f;
        [Min(0.1f)] [Tooltip("Time between two bits of burn damage")] public float TickSeconds = 0.5f;
        [Tooltip("Burning golems are multiplied by this colour, so below 1 is darker: charred, and the flames stand out")] public Color Glow = new Color(0.8f, 0.5f, 0.38f);

        [Header("Look of the attack")]
        [Tooltip("Rolls forward from a swing (Fire Cloud). Empty = none")] public Prefab Cloud;
        [Tooltip("On through one target (Fire Cloud Shot)")] public Prefab ShotCloud;
        [Tooltip("Outwards from a spin or a blast (Fire Cloud Ring)")] public Prefab RingCloud;
        [Tooltip("A splash shot's explosion (Fire Column). Empty = the usual one")] public Prefab Column;
        [Min(0f)] [Tooltip("The ring leaves the column this long after the hit, seconds")] public float RingAfter = 0.2f;
        [Tooltip("Flames on each burning golem, fitted to its size. Empty = none")] public Prefab Flames;

        // A ring round the mech starts outside its body.
        const float RoundTheMech = 1.5f;

        public FireRune()
        {
            Name = "Fire";
            Description = "Hits roll a cloud of fire and burn what they hit";
            CooldownSeconds = 0.8f;
        }

        public override void OnHit(MechPlayer user, MechWeapon weapon, IList<RuneHit> hits, float strike)
        {
            FireCloud cloud = Roll(user, hits[0]);
            float extra = strike * SplashPercent / 100f;
            foreach (RuneHit hit in hits)
            {
                MechCombatTargets.Target target = TargetOf(hit.Victim);   // null if the hit killed it
                if (target == null) continue;
                Ignite(target, strike, cloud != null ? cloud.ArrivesIn(hit.Point) : 0f);
                if (extra > 0f && target.OnDamage != null) target.OnDamage(extra, user.Transform.WorldPosition);
            }
        }

        public override string Explain(float power, IList<MechWeapon> weapons)
        {
            return "Hits burn golems for " + Number(BurnPercent * power) + "% of the hit over " + Number(BurnSeconds) + " seconds.";
        }

        public override void OnEveryHit(MechPlayer user, MechWeapon weapon, Entity victim, float strike)
        {
            Ignite(TargetOf(victim), strike, 0f);   // those OnHit has lit in this frame keep waiting for the cloud
        }

        public override bool ShowBlast(MechPlayer user, Vector3 point, float radius, float groundSnap)
        {
            return CombatVfx.BlastLanded(Column, null, point, radius, 0f, false, groundSnap, user.Entity) != null;
        }

        FireCloud Roll(MechPlayer user, RuneHit first)
        {
            AttackArea area = first.Area;
            Vector3 mech = user.Transform.WorldPosition;
            if (area == null) return FireCloud.Through(ShotCloud, first.Point, first.Point - mech);
            if (area.Radius > 0f) return FireCloud.Around(RingCloud, area.Origin, area.Radius, area.Burst ? 0f : RoundTheMech, area.Burst ? RingAfter : 0f);
            return FireCloud.Ahead(Cloud, area.Origin, area.Forward, area.Far, area.HalfWidth);
        }

        void Ignite(MechCombatTargets.Target target, float strike, float flamesAfter)
        {
            EnemyEffects.Burn(target, strike * BurnPercent / 100f, BurnSeconds, TickSeconds, Glow, Flames, flamesAfter);
        }
    }
}
