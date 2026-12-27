/*************************************************************************
* \file:         PlayerProgress.RuneSlot.cs
* \date          27 December 2026
* \version       1.0
* \brief         PlayerProgress, part: the rune in the golem's own slot.
*
* \details
*    One rune that works on every weapon the mech wears, on top of the
*    weapon's own runes (MechPlayer.WeaponRunes.cs adds it to them).
*
*    It is kept here with the level and the passives, so it lives as long as
*    they do: StartOver empties the slot at the start of a mission and at a
*    retry. Dying alone does not, and a respawn in the Zoo keeps it.
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
namespace Crucible.Scripts
{
    public static partial class PlayerProgress
    {
        static WeaponEffect slotRune;

        /// <summary>The rune in the golem's slot, for every worn weapon. Null = empty.</summary>
        public static WeaponEffect SlotRune { get { DropOldPlay(); return slotRune; } }

        /// <summary>Replaces the rune in the slot. Null empties it.</summary>
        public static void PutInSlot(WeaponEffect rune)
        {
            DropOldPlay();
            slotRune = rune;
            Log.Info("PlayerProgress: the golem's rune slot has " + (rune != null ? rune.Name : "no rune") + ".");
        }

        static void ForgetSlotRune() { slotRune = null; }
    }
}
