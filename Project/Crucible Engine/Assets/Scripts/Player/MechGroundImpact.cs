/* Start Header ************************************************************************/
/*!
\file       MechGroundImpact.cs
\brief      MechPlayer, the ground under a heavy melee blow: when a weapon whose part has an
            Impact Vfx (the mace) lands its hit, the burst and the mark are played where the
            hit's box is (GroundImpact). A weapon without one does nothing here.

            Where and how big come from the hit itself (MeleeHit's box): its middle is
            meleeCenterZ ahead of the mech (plus the reach assist's extension), and the burst is
            as wide as the box (meleeSizeX), both x unityScale; groundImpactSize scales it.
            A part with an "Impact" child (the mace: on its head node) moves the box's middle, and
            this effect with it, out to the marker's distance, straight ahead (MeleeCentreAhead).

            The weapon's Hit Sound (MechPart) plays with it, so a slam is heard when it hits nobody
            too; still once per attack, so one that hits an enemy is not heard twice.
*/
/* End Header **************************************************************************/
using System;

namespace Crucible.Scripts
{
    public sealed partial class MechPlayer
    {
        /// <summary>The ground impact's size as a share of the hit box's half width. 0 = no ground impact.</summary>
        public float groundImpactSize = 1f;
        /// <summary>The child of the weapon's part that marks where its blow lands ("Impact" on the mace). Empty = always the hit box's middle.</summary>
        public string groundImpactMarker = "Impact";
        /// <summary>The marker is ignored when it is further from the mech than this many times the hit box's far edge.</summary>
        public float groundImpactMarkerMaxReach = 1.5f;
        /// <summary>The marker never brings the hit box's middle nearer than this share of its usual distance (meleeCenterZ).</summary>
        public float groundImpactMarkerMinReach = 0.75f;

        void PlayGroundImpact(MechWeapon weapon, Vector3 origin, Vector3 forward, float extension, float centreAhead = -1f)
        {
            if (weapon == null || !(groundImpactSize > 0f)) return;
            if (hitSwing != null && hitSwing.InAir) return;   // a finisher's blow that never comes down (MechPlayer.FinisherEffects.cs)
            MechPart part = mountedParts[(int)weapon.Socket];
            if (part == null || (part.impactVfx == null && part.impactMark == null)) return;
            // The same point as the hit box's middle (MeleeHit): straight ahead of the mech, never off to the side.
            float ahead = centreAhead >= 0f ? centreAhead / Math.Max(0.0001f, unityScale) : meleeCenterZ;
            Vector3 centre = GroundImpactCentre(origin, forward, ahead, extension, unityScale);
            part.PlayHitSound(centre, part.AttackCount);   // nothing if this attack hit someone: MeleeHit, just before, has played it
            CombatVfx.HeavyBlowLanded(part.impactVfx, part.impactMark, centre, GroundImpactRadius(meleeSizeX * SwingWidthScale, unityScale, groundImpactSize), Entity);
        }

        /// <summary>
        /// How far ahead of the mech the middle of this swing's hit box is, in metres. A weapon whose part has an
        /// impact marker (a child named groundImpactMarker: "Impact" on the mace's head node) is centred as far
        /// out as the marker is, so the box and the ground impact follow the clip (the Spinner's mace lands
        /// further out than the Specialist's). Only the marker's DISTANCE is used, laid straight ahead: a hit that
        /// lands a moment before the head has swung round to the front still breaks the ground in front, not at
        /// the side. Kept between groundImpactMarkerMinReach x the usual middle and groundImpactMarkerMaxReach x
        /// the usual far edge (a marker whose socket did not resolve sits at the world's origin: ignored).
        /// No marker: meleeCenterZ x unityScale, as every other melee weapon.
        /// </summary>
        float MeleeCentreAhead(MechWeapon weapon, Vector3 origin)
        {
            float usual = meleeCenterZ * unityScale;
            if (weapon == null || string.IsNullOrEmpty(groundImpactMarker)) return usual;
            MechPart part = mountedParts[(int)weapon.Socket];
            Entity marker = part != null ? part.Entity.FindChild(groundImpactMarker) : null;
            if (marker == null) return usual;
            Vector3 at = marker.Transform.WorldPosition;
            float out_ = new Vector3(at.X - origin.X, 0f, at.Z - origin.Z).Length;
            float reach = (meleeCenterZ + meleeSizeZ * 0.5f) * unityScale;
            if (out_ > reach * groundImpactMarkerMaxReach || Math.Abs(at.Y - origin.Y) > reach) return usual;
            return Math.Max(usual * groundImpactMarkerMinReach, out_);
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
