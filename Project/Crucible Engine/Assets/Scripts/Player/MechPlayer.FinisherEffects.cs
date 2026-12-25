/*************************************************************************
* \file:         MechPlayer.FinisherEffects.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          25 December 2026
* \version       1.0
* \brief         MechPlayer, part: what a finisher's hit looks like when it lands
*                in the air, as both hits of "Crush and skewer" do.
*
* \details
*    For a hit of a combo move with In Air ticked (Dual Melee fold-out):
*
*      the ground    stays whole. The mace swings round at chest height, so the
*                    crack of an ordinary slam would open under nothing
*                    (PlayGroundImpact asks for this).
*      the burst     the weapon part's Finisher Vfx: chips and amber sparks for
*                    the mace, blue splinters for the sword. It faces the way the
*                    mech does. Only if the hit found an enemy.
*      the lance     Lance metres of light, straight ahead from the blade's tip.
*                    It is the stab's energy, so it shows on a miss as well.
*
*    To swap in other effects, change Finisher Vfx on Part Mace or Part Sword.
*    Where they start is the weapon's own marker: "Impact" on the mace's head,
*    "BladeTip" on the sword.
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    public sealed partial class MechPlayer
    {
        const string BladeTipMarker = "BladeTip";
        const float LanceSeconds = 0.42f;

        // UpdatePendingMelee, while a hit is dealt (hitSwing is its row).
        void PlayFinisherEffects(MechWeapon weapon)
        {
            if (hitSwing == null || !hitSwing.InAir) return;
            MechPart part = mountedParts[(int)weapon.Socket];
            if (part == null) return;
            Entity marker = part.Entity.FindChild(groundImpactMarker) ?? part.Entity.FindChild(BladeTipMarker);
            Vector3 point = marker != null ? marker.Transform.WorldPosition : part.Entity.Transform.WorldPosition;
            Vector3 ahead = MechMath.Flat(Transform.Forward).Normalized;

            if (hitVictims > 0) Effect.Play(part.finisherVfx, point, Quaternion.LookRotation(ahead), RigScale);

            if (!(hitSwing.Lance > 0f)) return;
            // From a little behind the tip, so that it comes out of the blade and does not start in front of it.
            Vector3 from = point - ahead * (0.4f * RigScale), to = point + ahead * (hitSwing.Lance * RigScale);
            // Two strips, a wide blue one with a thin white one inside it, both ending in a point.
            Beam.Shoot(from, to, new Color(0.15f, 0.65f, 1f), 0.75f * RigScale, LanceSeconds, 3f, 0f);
            Beam.Shoot(from, to, new Color(0.75f, 0.95f, 1f), 0.25f * RigScale, LanceSeconds * 0.8f, 5f, 0f);
        }
    }
}
