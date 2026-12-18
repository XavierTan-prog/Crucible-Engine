/* Start Header ************************************************************************/
/*!
\file       MechGroundImpact.cs
\brief      MechPlayer, the ground under a heavy melee blow: when a weapon whose part has an
            Impact Vfx (the mace) lands its hit, the burst and the mark are played where the
            hit's box is (GroundImpact). A weapon without one does nothing here.

            Where and how big come from the hit itself (MeleeHit's box): its middle is
            meleeCenterZ ahead of the mech (plus the reach assist's extension), and the burst is
            as wide as the box (meleeSizeX), both x unityScale; groundImpactSize scales it.
*/
/* End Header **************************************************************************/
using System;

namespace Crucible.Scripts
{
    public sealed partial class MechPlayer
    {
        /// <summary>The ground impact's size as a share of the hit box's half width. 0 = no ground impact.</summary>
        public float groundImpactSize = 1f;

        void PlayGroundImpact(MechWeapon weapon, Vector3 origin, Vector3 forward, float extension)
        {
            if (weapon == null || !(groundImpactSize > 0f)) return;
            MechPart part = mountedParts[(int)weapon.Socket];
            if (part == null || (part.impactVfx == null && part.impactMark == null)) return;
            Vector3 centre = GroundImpactCentre(origin, forward, meleeCenterZ, extension, unityScale);
            CombatVfx.HeavyBlowLanded(part.impactVfx, part.impactMark, centre, GroundImpactRadius(meleeSizeX, unityScale, groundImpactSize), Entity);
        }

        /// <summary>
        /// Shakes this machine's player camera, as a weapon's firing shake does (for effects:
        /// EffectLayer's Shake). Nothing when there is no player here.
        /// </summary>
        public static void ShakeCamera(float strength, float seconds)
        {
            if (active != null && strength > 0f && seconds > 0f) active.StartShake(strength, seconds);
        }

        /// <summary>The middle of the hit's box on the mech's own level: centreZ x scale ahead, plus the assist's extension (as MeleeHit has it).</summary>
        public static Vector3 GroundImpactCentre(Vector3 origin, Vector3 forward, float centreZ, float extension, float scale)
        {
            Vector3 flat = new Vector3(forward.X, 0f, forward.Z);
            float length = flat.Length;
            if (length < 1e-4f) return origin;
            return origin + flat * ((centreZ * scale + Math.Max(0f, extension)) / length);
        }

        /// <summary>Half the hit box's width x size.</summary>
        public static float GroundImpactRadius(float sizeX, float scale, float size)
        {
            return Math.Max(0f, sizeX * 0.5f * scale * size);
        }
    }
}
