/*************************************************************************
* \file:         MechPlayer.WeaponRunes.cs
* \date          27 December 2026
* \version       1.0
* \brief         MechPlayer, part: a rune belongs to one single weapon.
*
* \details
*    The runes are kept on the weapon itself (MechWeapon.Runes), so two
*    swords can differ, and a weapon that is dropped and picked up again
*    still has its own.
*
*    RunesOn adds the rune in the golem's slot (PlayerProgress.SlotRune) to
*    them, but only while the weapon is worn: a dropped one has just its own
*    again. Weapons without damage (the Shield) do not get it.
*
*    What the runes do is in MechPlayer.Progress.cs. A dropped weapon gets
*    its runes in RuneDrops.cs; the test key changes those of the weapon in
*    the left arm.
*
* \history
*    -v1.0 First version.
*    -v1.1 The rune in the golem's slot, for every worn weapon.
*    -v1.2 The test key also goes to Overcharge.
*
**************************************************************************/
namespace Crucible.Scripts
{
    public sealed partial class MechPlayer
    {
        // The slot's rune, once for each weapon socket: every weapon has its own cooldown, and a swap does not make it ready sooner.
        readonly FittedRune[] slotRunes = new FittedRune[SocketCount];
        // The weapon's own runes with the slot's rune behind them, and the own ones that was made from. Made again only when
        // one of the two changed: this is asked every frame.
        readonly FittedRune[][] wornRunes = new FittedRune[SocketCount][];
        readonly FittedRune[][] wornFrom = new FittedRune[SocketCount][];

        FittedRune[] RunesOn(MechWeapon weapon)
        {
            WeaponEffect rune = PlayerProgress.SlotRune;
            int s = (int)weapon.Socket;
            // A weapon that was taken off keeps its last Socket, so what is in the socket now decides. One without damage sets off no rune.
            if (rune == null || socketWeapons[s] != weapon || !(weapon.Def.Damage > 0f)) return weapon.Runes;
            if (slotRunes[s] == null || !ReferenceEquals(slotRunes[s].Rune, rune))
            {
                slotRunes[s] = new FittedRune(rune);
                wornFrom[s] = null;
            }
            if (wornFrom[s] != weapon.Runes)
            {
                wornFrom[s] = weapon.Runes;
                wornRunes[s] = WithSlotRune(weapon.Runes, slotRunes[s]);
            }
            return wornRunes[s];
        }

        // The weapon's own come first, so its own look shows (FittedRune.Shown). A rune it already has counts once.
        static FittedRune[] WithSlotRune(FittedRune[] own, FittedRune slot)
        {
            foreach (FittedRune fitted in own) if (ReferenceEquals(fitted.Rune, slot.Rune)) return own;
            var all = new FittedRune[own.Length + 1];
            own.CopyTo(all, 0);
            all[own.Length] = slot;
            return all;
        }

        // The test key: the weapon in the left arm goes from no rune to Fire, Lightning, both, Overcharge, and back to none.
        // What it has now decides what comes next, so each weapon goes round on its own.
        void NextTestRunes()
        {
            MechWeapon weapon = socketWeapons[(int)MechSocket.ArmL];
            if (weapon == null) { Log.Info("MechPlayer: no weapon in the left arm for a test rune."); return; }
            WeaponEffect fire = FittedRune.Find<FireRune>(), lightning = FittedRune.Find<LightningRune>(), overcharge = FittedRune.Find<OverchargeRune>();
            if (fire == null || lightning == null) { Log.Warning("MechPlayer: the test key needs a Fire and a Lightning rune in Assets/Data/Runes."); return; }

            FittedRune[] now = weapon.Runes;
            if (now.Length == 0) weapon.Runes = new[] { new FittedRune(fire) };
            else if (now.Length > 1) weapon.Runes = overcharge != null ? new[] { new FittedRune(overcharge) } : FittedRune.None;
            else if (now[0].Rune is OverchargeRune) weapon.Runes = FittedRune.None;
            else if (now[0].Rune is FireRune) weapon.Runes = new[] { new FittedRune(lightning) };
            else weapon.Runes = new[] { new FittedRune(fire), new FittedRune(lightning) };
            Log.Info("MechPlayer: test runes, " + weapon.Name + " in the left arm: " + FittedRune.Names(weapon.Runes) + ".");
        }
    }
}
