/*************************************************************************
* \file:         RuneLayout.cs
* \date          27 December 2026
* \version       1.2
* \brief         The rune slots of one torso and what each is linked to, as a
*                data asset (Assets/Data/Rune Layouts).
*
* \details
*    A rune sits in a slot of the torso, not on a weapon. Every weapon in a
*    socket the slot is linked to gets the rune's full effect, a weapon
*    without a link gets nothing. So a link has no strength: it is there or
*    it is not.
*
*    Slots can also be linked to other slots, for runes that power up other
*    runes (BatteryRune.cs). Such a link goes one way: the slot with the
*    list gives. A slot without sockets is meant for a power-up rune, any
*    other rune does nothing there.
*
*    To add one: make the asset and choose its torso. Nothing else has to
*    know about it. A torso without a layout has no rune slots.
*
* \history
*    -v1.0 First version.
*    -v1.1 The links between slots are used. A slot without any link is
*          reported.
*    -v1.2 Place, for the slot screen.
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    /// <summary>One place for a rune.</summary>
    [Serializable]
    public sealed class RuneSlot
    {
        [Tooltip("Shown to the player, e.g. Left")] public string Name = "";
        [Tooltip("The weapons in these places get the rune's effect. Only arms and shoulders hold weapons. Empty = a slot for a power-up rune")] public MechSocket[] Sockets;
        [Tooltip("Slots whose rune this slot's rune can power up, counted from 0 in Slots")] public int[] LinkedSlots;
        [Tooltip("Where the slot screen shows it (RuneScreen.cs): -1 to 1, y down, 0 and 0 = the middle. Tiles do not overlap from 1 apart in x or 1.6 in y")] public Vector2 Place;

        public bool Reaches(MechSocket socket) { return Sockets != null && Array.IndexOf(Sockets, socket) >= 0; }

        /// <summary>A power-up rune in this slot works on the rune in that one. A slot listed twice counts once.</summary>
        public bool Powers(int slot) { return LinkedSlots != null && Array.IndexOf(LinkedSlots, slot) >= 0; }
    }

    public sealed class RuneLayout : ScriptableObject
    {
        [Tooltip("The torso with these slots. Each torso has one layout")] public PartData Torso;
        public RuneSlot[] Slots;

        static RuneLayout[] all;
        static int loadedAt;

        /// <summary>The layout of this torso, or null. The same object until the assets are loaded again.</summary>
        public static RuneLayout Of(PartData torso)
        {
            if (torso == null) return null;
            if (all == null || loadedAt != Generation)
            {
                loadedAt = Generation;
                all = LoadAll<RuneLayout>();
                foreach (RuneLayout layout in all) layout.Check();
            }
            // By Id: a part with rolled numbers is a copy of its type.
            foreach (RuneLayout layout in all)
                if (layout.Torso != null && string.Equals(layout.Torso.Id, torso.Id, StringComparison.OrdinalIgnoreCase)) return layout;
            return null;
        }

        // Says what is wrong in the asset. A bad link is not used, so nothing breaks.
        void Check()
        {
            if (Torso == null) Log.Warning("Rune layout " + AssetName + ": no torso chosen, so it is never used.");
            if (Slots == null) Slots = new RuneSlot[0];
            for (int i = 0; i < Slots.Length; i++)
            {
                if (Slots[i] == null) Slots[i] = new RuneSlot();
                RuneSlot slot = Slots[i];
                string where = "Rune layout " + AssetName + ", slot " + i + " (" + slot.Name + "): ";
                if (slot.Sockets != null)
                    foreach (MechSocket socket in slot.Sockets)
                        if (Array.IndexOf(MechLoadout.WeaponSockets, socket) < 0) Log.Warning(where + socket + " holds no weapon, so the link does nothing.");
                if (slot.LinkedSlots != null)
                    foreach (int other in slot.LinkedSlots)
                        if (other < 0 || other >= Slots.Length || other == i) Log.Warning(where + "linked to slot " + other + ", which is not another slot of this torso.");
                if ((slot.Sockets == null || slot.Sockets.Length == 0) && (slot.LinkedSlots == null || slot.LinkedSlots.Length == 0))
                    Log.Warning(where + "no sockets and no linked slots, so no rune does anything in it.");
                for (int other = 0; other < i; other++)
                    if (Slots[other].Place.X == slot.Place.X && Slots[other].Place.Y == slot.Place.Y)
                        Log.Warning(where + "the same Place as slot " + other + ", so the slot screen shows one over the other.");
            }
        }
    }
}
