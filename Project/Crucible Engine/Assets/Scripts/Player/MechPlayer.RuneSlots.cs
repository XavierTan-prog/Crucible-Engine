/*************************************************************************
* \file:         MechPlayer.RuneSlots.cs
* \date          27 December 2026
* \version       1.1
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
*    A battery (BatteryRune.cs) is on no weapon. It makes the runes in the
*    slots its slot is linked to stronger, which is worked out here as well.
*
*    What the runes do is in MechPlayer.Progress.cs. Nothing in the game
*    puts a rune in a slot yet, only the test key does.
*
* \history
*    -v1.0 First version.
*    -v1.1 Batteries. The test key goes through more steps and logs the links.
*
**************************************************************************/
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Crucible.Scripts
{
    public sealed partial class MechPlayer
    {
        RuneLayout runeLayout;                                  // the worn torso's, or null
        WeaponEffect[] slotRunes = new WeaponEffect[0];         // for each of its slots: the rune in it, or null
        readonly FittedRune[][] socketRunes = new FittedRune[SocketCount][];   // worked out from the two above
        int testRunes;                                          // which step the test key is at (TestSteps)
        bool batteryMissing;                                    // the test key has already warned that there is no Battery asset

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
        // since a hit may still hold the old one (FittedRune.cs), but a rune that stays keeps its cooldown. A battery works through PowerOf only.
        void LinkRunes()
        {
            for (int s = 0; s < SocketCount; s++)
            {
                FittedRune[] before = socketRunes[s] ?? FittedRune.None;
                var runes = new List<FittedRune>();
                for (int i = 0; i < slotRunes.Length; i++)
                {
                    if (slotRunes[i] == null || slotRunes[i] is BatteryRune || !runeLayout.Slots[i].Reaches((MechSocket)s)) continue;
                    var fitted = new FittedRune(slotRunes[i], PowerOf(i));
                    foreach (FittedRune old in before)
                        if (ReferenceEquals(old.Rune, fitted.Rune)) fitted.ReadyAt = old.ReadyAt;
                    runes.Add(fitted);
                }
                socketRunes[s] = runes.ToArray();
            }
        }

        // What the strike of the rune in this slot is multiplied by. Batteries add up instead of multiplying each other: two of +50% make x2.
        float PowerOf(int slot)
        {
            float percent = 0f;
            for (int i = 0; i < slotRunes.Length; i++)
            {
                var battery = slotRunes[i] as BatteryRune;
                if (battery != null && i != slot && runeLayout.Slots[i].Powers(slot)) percent += battery.PowerPercent;
            }
            return 1f + percent / 100f;
        }

        // ---- The test key ------------------------------------------------------------------

        // What each press puts in, for a torso with one, two, and three or more slots. One letter per slot:
        // F Fire, L Lightning, B Battery, a dot nothing. Slots past the third stay empty.
        static readonly string[][] TestSteps =
        {
            new[] { ".", "F", "L" },
            new[] { "..", "F.", "L.", "FB", "LB", ".B" },
            new[] { "...", "F..", "FL.", "..L", "F.B", "FLB", "..B", "B.." }
        };

        void NextTestRunes()
        {
            UpdateRuneLayout();
            if (slotRunes.Length == 0) { Log.Info("MechPlayer: this torso has no rune slots (Assets/Data/Rune Layouts)."); return; }
            WeaponEffect fire = FittedRune.Find<FireRune>(), lightning = FittedRune.Find<LightningRune>(), battery = FittedRune.Find<BatteryRune>();
            if (fire == null || lightning == null) { Log.Warning("MechPlayer: the test key needs a Fire and a Lightning rune in Assets/Data/Runes."); return; }
            if (battery == null && !batteryMissing)
            {
                batteryMissing = true;   // once is enough, the other steps still work
                Log.Warning("MechPlayer: no Battery rune in Assets/Data/Runes, so the test key leaves its slot empty.");
            }

            string[] steps = TestSteps[Math.Min(slotRunes.Length, TestSteps.Length) - 1];
            testRunes = (testRunes + 1) % steps.Length;
            string step = steps[testRunes];
            for (int i = 0; i < slotRunes.Length; i++)
            {
                char letter = i < step.Length ? step[i] : '.';
                slotRunes[i] = letter == 'F' ? fire : letter == 'L' ? lightning : letter == 'B' ? battery : null;
            }
            LinkRunes();

            Log.Info("MechPlayer: test runes, step " + (testRunes + 1) + " of " + steps.Length + ".");
            for (int i = 0; i < slotRunes.Length; i++) Log.Info("MechPlayer:   slot " + SlotText(i) + ".");
            foreach (MechSocket socket in MechLoadout.WeaponSockets)
                Log.Info("MechPlayer:   " + socket + ": " + FittedRune.Names(socketRunes[(int)socket]) + ".");
        }

        // "Left = Fire, reaches ShoulderL + ArmL" or "Middle = Battery, +50%, powers Left + Right", for the log.
        string SlotText(int slot)
        {
            RuneSlot place = runeLayout.Slots[slot];
            WeaponEffect rune = slotRunes[slot];
            if (rune == null) return place.Name + " = empty";

            string linked = "";
            var battery = rune as BatteryRune;
            if (battery != null)
            {
                for (int i = 0; i < slotRunes.Length; i++)
                    if (i != slot && place.Powers(i)) linked += (linked.Length > 0 ? " + " : "") + runeLayout.Slots[i].Name;
                return place.Name + " = " + rune.Name + ", +" + battery.PowerPercent.ToString("0.##", CultureInfo.InvariantCulture) + "%, powers " + (linked.Length > 0 ? linked : "no slot");
            }
            foreach (MechSocket socket in MechLoadout.WeaponSockets)
                if (place.Reaches(socket)) linked += (linked.Length > 0 ? " + " : "") + socket;
            return place.Name + " = " + rune.Name + ", reaches " + (linked.Length > 0 ? linked : "no weapon");
        }
    }
}
