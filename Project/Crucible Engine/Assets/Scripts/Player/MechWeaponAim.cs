/*************************************************************************
* \file:         MechWeaponAim.cs
* \date          21 December 2026
* \version       1.0
* \brief         MechPlayer's ranged weapons follow the crosshair: every frame
*                each mounted ranged weapon's barrel turns toward the point its
*                shot would go to.
*
* \details
*    The point is the shot's own (FreeAimPoint, MechPlayer.cs, which ResolveHit
*    fires at too): the locked-on enemy's aim point, else what is under the
*    screen centre, else the end of the screen-centre ray at the weapon's
*    range. So the barrel and the shot agree, and as the muzzle turns with the
*    barrel, shots leave from its tip. Nothing here changes a shot: past its
*    limit a barrel stops there, and the shot still goes to the crosshair.
*
*    Which weapons: a mounted part with a ranged weapon whose model has the art
*    contract's aim bones (<Part>_AimYaw above <Part>_AimPitch: the Small
*    Crossbow's Blaster_*, the Cannon's Cannon_*, the Large Crossbow's
*    Sniper_*). Each part's limits and catch-up are on its MechPart
*    (aimAtCrosshair, aimYawLimit ...); WeaponAim.cs turns the bones through the
*    pose hook (Animator.SetBoneRotation).
*
*    The barrels let go (ease back to rest, then the clips have them again):
*      - while the weapon's own clip swings the barrel (the blaster's Spin and
*        its swing for the Spinner's sword hit 3: MechAnimation.
*        WeaponSwingsBarrel), in about 0.04 s;
*      - every weapon while the Spinner's Spin runs (the torso spins under
*        them; they only look like they fire);
*      - the arm weapons while the Spinner's mace combo spins the disc they
*        hang from;
*      - at once when the part comes off the mech (MechPart.SetMounted) and
*        when the mech dies.
*
*    Run last in OnUpdate, after the camera is placed, so the crosshair is
*    this frame's. Local to this machine, like the pose hook: the network
*    copy (NetMechPlayer) does not aim its weapons yet.
*
**************************************************************************/

namespace Crucible.Scripts
{
    public sealed partial class MechPlayer
    {
        // Every frame, after the camera is placed (OnUpdate): each mounted weapon part's barrel turns to its shot's point.
        void UpdateWeaponAim(float deltaTime)
        {
            bool discSpins = torsoRig != null && (maceCombo.Running || maceHeld);   // the Spinner's mace combo
            for (int s = 0; s < SocketCount; s++)
            {
                MechPart part = mountedParts[s];
                if (part == null || !part.IsMounted || part.AimHasNoBones) continue;
                MechWeapon weapon = part.Weapon;
                bool arm = s == (int)MechSocket.ArmL || s == (int)MechSocket.ArmR;
                bool on = weapon != null && weapon.Def != null && !weapon.IsMelee && !spinning && !(arm && discSpins);
                Vector3 point = Vector3.Zero;
                if (on)
                {
                    bool aimed; RaycastHit hit;
                    on = FreeAimPoint(weapon.Def.Range, out point, out aimed, out hit);
                }
                part.UpdateAim(on, point, deltaTime);
            }
        }

        // The mech died: every barrel goes back to its clips at once.
        void ReleaseWeaponAim()
        {
            for (int s = 0; s < SocketCount; s++)
                if (mountedParts[s] != null) mountedParts[s].ReleaseAim();
        }
    }
}
