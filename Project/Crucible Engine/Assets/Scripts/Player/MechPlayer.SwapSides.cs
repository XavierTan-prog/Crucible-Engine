/*************************************************************************
* \file:         MechPlayer.SwapSides.cs
* \date          29 December 2026
* \version       1.0
* \brief         MechPlayer, part: the two arms, or the two shoulders, change
*                places. The golem screen (RuneScreen.cs) asks for it.
*
* \details
*    A weapon takes its ammo, its reload and its cooldown along, because all
*    of that is in the MechWeapon. The runes stay with the side, so each
*    weapon gets those of its new place at once.
*
*    Not done with Equip: that one drops the old part on the ground.
*
*    Nothing may be under way that belongs to a side: a swing, a mace combo,
*    Spin or an axe in the air would go on with the wrong arm, and the rest
*    of a salvo would leave from the old side. SwapSides
*    returns false until that is over and the caller asks again. A shot that
*    is in the air already counts for the side its weapon is on when it lands.
*
* \history
*    -v1.0 First version.
*
**************************************************************************/

namespace Crucible.Scripts
{
    public sealed partial class MechPlayer
    {
        /// <summary>Both places are on this torso, and at least one has a part. The Spinner has one shoulder.</summary>
        public bool CanSwapSides(MechSocket left, MechSocket right)
        {
            return mounts[(int)left] != null && mounts[(int)right] != null && (mountedParts[(int)left] != null || mountedParts[(int)right] != null);
        }

        /// <summary>The parts in these two places change places. False if they cannot, or not at this moment.</summary>
        public bool SwapSides(MechSocket left, MechSocket right)
        {
            if (!CanSwapSides(left, right) || Health.IsDead) return false;
            if (!TorsoFreeForRunSwing() || MeleeUnderWay || maceHeld || axeFlights.Count > 0 || rockSweeps.Count > 0) return false;
            if (volleys != null && volleys.Count > 0) return false;

            int l = (int)left, r = (int)right;
            // First: a look is remembered by its place. Taken off later, it would come off the part that has just got the other look.
            runeLooks[l].TakeOff();
            runeLooks[r].TakeOff();
            ReleaseWeaponAim();   // turned barrels go back to their clips, they aim again from the new side

            Exchange(mountedParts, l, r);
            Exchange(equipped, l, r);
            Exchange(socketWeapons, l, r);
            Exchange(shieldUntil, l, r);
            if (mountedParts[l] != null) mountedParts[l].AttachTo(mounts[l], left);
            if (mountedParts[r] != null) mountedParts[r].AttachTo(mounts[r], right);
            (mountedParts[l] ?? mountedParts[r]).PlayEquipSound();   // one is enough
            RefreshLoadout(false);   // tells each weapon its new place, and the HUD to look again
            Log.Info("MechPlayer: swapped " + SocketText(left) + " and " + SocketText(right) + ".");
            return true;
        }

        static void Exchange<T>(T[] places, int a, int b)
        {
            T kept = places[a];
            places[a] = places[b];
            places[b] = kept;
        }
    }
}
