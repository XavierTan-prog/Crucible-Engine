/*************************************************************************
* \file:         FireRune.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          24 December 2026
* \version       1.0
* \brief         Fire: a hit bursts into flames. Everyone around the target
*                takes a small splash and burns for a while.
*
* \details
*    Every hit sets the golem it lands on alight. At most once per cooldown
*    (for each weapon) the hit also bursts: every other golem within Radius
*    takes the splash and starts to burn as well. Between bursts a fast
*    weapon therefore still burns what it hits, without an explosion for
*    each bullet.
*
*    The golem that was hit takes no splash: it already took the hit.
*
*    A splash cannot cause another one, because it is dealt with OnDamage
*    and not through ConfirmHit (WeaponEffect.cs).
*
*    Radius is measured from middle to middle. A golem is 3.2 m wide, so
*    under about 4 m it would hardly reach a neighbour.
*
*    The burst and the flames on a burning golem are effect prefabs (Fire
*    Rune Burst and Burning, in Prefabs/VFX). For the burst any effect works;
*    one with a child called "Fire" is sized to fit. EnemyEffects.cs says
*    what the flames need.
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class FireRune : WeaponEffect
    {
        [Header("Splash")]
        [Min(0f)] [Tooltip("How far around the golem that was hit it reaches, metres from middle to middle")] public float Radius = 5f;
        [Min(0f)] [Tooltip("The splash on each golem around it, % of a strike")] public float SplashPercent = 10f;

        [Header("Burn")]
        [Min(0f)] [Tooltip("The whole burn on each golem, % of a strike")] public float BurnPercent = 40f;
        [Min(0.1f)] [Tooltip("How long the burn lasts")] public float BurnSeconds = 3f;
        [Min(0.1f)] [Tooltip("Time between two bits of burn damage")] public float TickSeconds = 0.5f;
        [Tooltip("Burning golems are multiplied by this colour; above 1 is brighter than normal")] public Color Glow = new Color(1.9f, 0.75f, 0.3f);

        [Header("Look")]
        [Tooltip("The burst's effect. Empty = none")] public Prefab Burst;
        [Tooltip("Flames on each burning golem, fitted to its size. Empty = none")] public Prefab Flames;
        [Min(0f)] [Tooltip("The burst's fire reaches this share of Radius (0 = the size the effect was made)")] public float BurstFit = 0.6f;
        [Min(0f)] [Tooltip("Ground this close under the hit takes the burst, so its ring lies on it, metres")] public float GroundSnap = 3f;

        public FireRune()
        {
            Name = "Fire";
            Description = "Hits burst into flames and burn everyone around";
        }

        public override void OnEveryHit(MechPlayer user, MechWeapon weapon, Entity victim, float strike)
        {
            Ignite(TargetOf(victim), strike);   // null if the hit killed it: nothing left to burn
        }

        public override void OnHit(MechPlayer user, MechWeapon weapon, Entity victim, Vector3 point, float strike)
        {
            CombatVfx.BlastLanded(Burst, null, point, Radius, BurstFit, false, GroundSnap, user.Entity);

            // A copy of the list: a kill takes the golem out of the real one while we walk it.
            foreach (var target in new List<MechCombatTargets.Target>(MechCombatTargets.All))
            {
                if (target.Entity == null || !target.Entity.IsAlive || !target.Entity.IsActive) continue;
                if (MechCombatTargets.Same(target.Entity, victim)) continue;
                if ((target.AimPosition - point).Length > Radius) continue;
                float splash = strike * SplashPercent / 100f;
                if (splash > 0f && target.OnDamage != null) target.OnDamage(splash, point);
                Ignite(target, strike);
            }
        }

        void Ignite(MechCombatTargets.Target target, float strike)
        {
            EnemyEffects.Burn(target, strike * BurnPercent / 100f, BurnSeconds, TickSeconds, Glow, Flames);
        }
    }
}
