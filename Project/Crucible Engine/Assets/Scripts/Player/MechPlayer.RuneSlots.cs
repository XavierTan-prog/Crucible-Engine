/*************************************************************************
* \file:         MechPlayer.RuneSlots.cs
* \date          27 December 2026
* \version       1.0
* \brief         MechPlayer, part: runes sit in slots of the torso and work
*                on the weapons those slots are linked to.
*
* \details
*    The torso's slots and links are data (RuneLayout.cs). Here is which
*    rune is in which slot, and worked out from that, which runes each
*    socket has. A swapped-in weapon gets its socket's runes at once and the
*    one that was taken off has none any more.
*
*    A slot with three weapons gives each its own cooldown, or the first
*    weapon to hit would use it up for the others. The cooldown belongs to
*    the socket, so swapping weapons does not make it ready sooner.
*
*    A shot still in the air during a swap counts for its socket, since a
*    weapon has no runes of its own.
*
*    What the runes do is in MechPlayer.Progress.cs. Nothing in the game
*    puts a rune in a slot yet, only the test key does.
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed partial class MechPlayer
    {
        RuneLayout runeLayout;                                  // the worn torso's, or null
        WeaponEffect[] slotRunes = new WeaponEffect[0];         // for each of its slots: the rune in it, or null
        readonly FittedRune[][] socketRunes = new FittedRune[SocketCount][];   // worked out from the two above
        int testRunes;                                          // which step the test key is at

        FittedRune[] RunesOn(MechWeapon weapon)
        {
            UpdateRuneLayout();
            return socketRunes[(int)weapon.Socket] ?? FittedRune.None;
        }

        // Another torso, or its asset was saved while playing: other slots, which start empty.
        void UpdateRuneLayout()
        {
            RuneLayout layout = RuneLayout.Of(equipped[(int)MechSocket.Torso]);
            if (ReferenceEquals(layout, runeLayout)) return;
            runeLayout = layout;
            slotRunes = new WeaponEffect[layout != null ? layout.Slots.Length : 0];
            testRunes = 0;
            LinkRunes();
        }

        // After every change of slotRunes. Every socket gets the runes of all slots linked to it, in the order of the slots. New arrays each time,
        // since a hit may still hold the old one (FittedRune.cs), but a rune that stays keeps its cooldown.
        void LinkRunes()
        {
            for (int s = 0; s < SocketCount; s++)
            {
                FittedRune[] before = socketRunes[s] ?? FittedRune.None;
                var runes = new List<FittedRune>();
                for (int i = 0; i < slotRunes.Length; i++)
                {
                    if (slotRunes[i] == null || !runeLayout.Slots[i].Reaches((MechSocket)s)) continue;
                    var fitted = new FittedRune(slotRunes[i]);
                    foreach (FittedRune old in before)
                        if (ReferenceEquals(old.Rune, fitted.Rune)) fitted.ReadyAt = old.ReadyAt;
                    runes.Add(fitted);
                }
                socketRunes[s] = runes.ToArray();
            }
        }

        // The test key. Three slots or more: none, Fire in the first (left), Lightning in the second (right) as
        // well, only Lightning in the third (middle). Fewer slots: none, Fire, Lightning in the first.
        void NextTestRunes()
        {
            UpdateRuneLayout();
            if (slotRunes.Length == 0) { Log.Info("MechPlayer: this torso has no rune slots (Assets/Data/Rune Layouts)."); return; }
            WeaponEffect fire = FittedRune.Find<FireRune>(), lightning = FittedRune.Find<LightningRune>();
            if (fire == null || lightning == null) { Log.Warning("MechPlayer: the test key needs a Fire and a Lightning rune in Assets/Data/Runes."); return; }

            bool three = slotRunes.Length >= 3;
            testRunes = (testRunes + 1) % (three ? 4 : 3);
            for (int i = 0; i < slotRunes.Length; i++) slotRunes[i] = null;
            if (testRunes == 1 || (three && testRunes == 2)) slotRunes[0] = fire;
            if (three && testRunes == 2) slotRunes[1] = lightning;
            if (three && testRunes == 3) slotRunes[2] = lightning;
            if (!three && testRunes == 2) slotRunes[0] = lightning;
            LinkRunes();

            string text = "";
            for (int i = 0; i < slotRunes.Length; i++)
                text += (i > 0 ? ", " : "") + runeLayout.Slots[i].Name + " = " + (slotRunes[i] != null ? slotRunes[i].Name : "empty");
            Log.Info("MechPlayer: test runes, " + text + ".");
            foreach (MechSocket socket in MechLoadout.WeaponSockets)
                Log.Info("MechPlayer:   " + socket + ": " + FittedRune.Names(socketRunes[(int)socket]) + ".");
        }
    }
}
