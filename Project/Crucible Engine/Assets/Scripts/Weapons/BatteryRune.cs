/*************************************************************************
* \file:         BatteryRune.cs
* \date          27 December 2026
* \version       1.0
* \brief         Battery: does nothing to weapons, but makes the runes in the
*                slots its own slot is linked to stronger.
*
* \details
*    The links are in the torso's layout (LinkedSlots in RuneLayout.cs) and
*    go one way: the slot with the list gives. MechPlayer.RuneSlots.cs adds
*    up the batteries for each slot and passes the sum on as the Power of
*    the runes there (FittedRune.cs).
*
*    Only the damage grows. How long a burn lasts, the number of jumps, the
*    range, the look and the cooldown stay the same.
*
*    A battery does not power up another battery.
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class BatteryRune : WeaponEffect
    {
        [Header("Power")]
        [Min(0f)] [Tooltip("How much more damage the linked runes do, in %. Several batteries add up: two of 50 make it double")] public float PowerPercent = 50f;

        public BatteryRune()
        {
            Name = "Battery";
            Description = "Powers up the runes its slot is linked to";
        }

        public override string Explain(float power, IList<MechWeapon> weapons)
        {
            return "Makes the runes it points to " + Number(PowerPercent) + "% stronger. Does nothing by itself.";
        }

        // Never called: LinkRunes puts a battery on no weapon. Only here because every rune must have it.
        public override void OnHit(MechPlayer user, MechWeapon weapon, IList<RuneHit> hits, float strike) {}
    }
}
