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
*    What the runes do is in MechPlayer.Progress.cs. A dropped weapon gets
*    its runes in RuneDrops.cs; the test key changes those of the weapon in
*    the left arm.
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
namespace Crucible.Scripts
{
    public sealed partial class MechPlayer
    {
        FittedRune[] RunesOn(MechWeapon weapon) { return weapon.Runes; }

        // The test key: the weapon in the left arm goes from no rune to Fire, Lightning, both, and back to none.
        // What it has now decides what comes next, so each weapon goes round on its own.
        void NextTestRunes()
        {
            MechWeapon weapon = socketWeapons[(int)MechSocket.ArmL];
            if (weapon == null) { Log.Info("MechPlayer: no weapon in the left arm for a test rune."); return; }
            WeaponEffect fire = FittedRune.Find<FireRune>(), lightning = FittedRune.Find<LightningRune>();
            if (fire == null || lightning == null) { Log.Warning("MechPlayer: the test key needs a Fire and a Lightning rune in Assets/Data/Runes."); return; }

            FittedRune[] now = weapon.Runes;
            if (now.Length == 0) weapon.Runes = new[] { new FittedRune(fire) };
            else if (now.Length > 1) weapon.Runes = FittedRune.None;
            else if (now[0].Rune is FireRune) weapon.Runes = new[] { new FittedRune(lightning) };
            else weapon.Runes = new[] { new FittedRune(fire), new FittedRune(lightning) };
            Log.Info("MechPlayer: test runes, " + weapon.Name + " in the left arm: " + FittedRune.Names(weapon.Runes) + ".");
        }
    }
}
