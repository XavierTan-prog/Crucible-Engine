/*************************************************************************
* \file:         LightningRune.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          24 December 2026
* \version       1.0
* \brief         Lightning: a hit jumps on to a few more golems, one after
*                the other, and hurts them at once.
*
* \details
*    From the golem that was hit to the nearest other one in reach, from
*    that one to the next, and so on. Never back to a golem this bolt has
*    already hit, never through a wall. The same search as the Tesla Coil's
*    (ChainLightningMechanic).
*
*    A golem standing alone takes nothing extra: this rune is for crowds.
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class LightningRune : WeaponEffect
    {
        [Header("Chain")]
        [Min(0)] [Tooltip("How many more golems it reaches at most")] public int Jumps = 3;
        [Min(0f)] [Tooltip("How far one jump goes, metres from middle to middle")] public float JumpRange = 8f;
        [Min(0f)] [Tooltip("The damage of each jump, % of a strike")] public float DamagePercent = 25f;

        [Header("Look")]
        [Tooltip("The bolt's colour")] public Color BoltColor = new Color(0.95f, 1f, 0.42f);
        [Min(0f)] [Tooltip("The bolt's width, metres")] public float BoltWidth = 0.45f;
        [Min(0.01f)] [Tooltip("How long the bolt is seen, seconds")] public float BoltSeconds = 0.3f;

        public LightningRune()
        {
            Name = "Lightning";
            Description = "Hits jump to more golems nearby";
        }

        public override string Explain(float power, IList<MechWeapon> weapons)
        {
            return "Hits jump to " + Jumps + (Jumps == 1 ? " more golem" : " more golems") + " nearby, for " + Number(DamagePercent * power) + "% of the hit each.";
        }

        public override void OnHit(MechPlayer user, MechWeapon weapon, IList<RuneHit> hits, float strike)
        {
            Entity victim = hits[0].Victim;   // of a swing through several golems, the bolt starts at the first
            Vector3 point = hits[0].Point;
            float damage = strike * DamagePercent / 100f;
            if (damage <= 0f) return;

            IWeaponUser finder = user;   // FindWeaponTarget: the nearest one in range with nothing solid in between
            var reached = new List<MechCombatTargets.Target>(Jumps + 1);
            MechCombatTargets.Target first = TargetOf(victim);
            if (first != null) reached.Add(first);   // null if the hit killed it, and then it can't be found again either

            Vector3 from = point;
            for (int i = 0; i < Jumps; i++)
            {
                MechCombatTargets.Target next = finder.FindWeaponTarget(from, JumpRange, null, reached);
                if (next == null) return;
                reached.Add(next);
                Vector3 to = next.AimPosition;   // before the damage: a killed golem is gone from the list
                Beam.Shoot(from, to, BoltColor, BoltWidth, BoltSeconds);
                if (next.OnDamage != null) next.OnDamage(damage, from);
                from = to;
            }
        }
    }
}
