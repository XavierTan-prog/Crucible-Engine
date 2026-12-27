/*************************************************************************
* \file:         FittedRune.cs
* \date          27 December 2026
* \version       1.1
* \brief         One rune in use on one weapon, with its own cooldown.
*
* \details
*    The rune itself (WeaponEffect) is a shared asset without state, so what
*    changes while playing is here. A weapon has an array of these.
*
*    Power is here for the same reason: the same rune asset can be powered
*    up in one place and not in another. It multiplies the
*    strike the rune takes its share of, so it changes the damage only.
*
*    An array is never changed once it is in use, only replaced as a whole:
*    a hit keeps the array the weapon had at that moment and reads it a
*    frame later (MechPlayer.Progress.cs).
*
* \history
*    -v1.0 First version.
*    -v1.1 Power.
*
**************************************************************************/
using System.Globalization;

namespace Crucible.Scripts
{
    public sealed class FittedRune
    {
        /// <summary>No runes. Used in place of null.</summary>
        public static readonly FittedRune[] None = new FittedRune[0];

        public readonly WeaponEffect Rune;
        public readonly float Power;   // times the strike it gets, 1 = not powered up
        public float ReadyAt;   // Time.ElapsedTime from which its OnHit may happen again

        public FittedRune(WeaponEffect rune, float power = 1f)
        {
            Rune = rune;
            Power = power;
        }

        /// <summary>The rune whose look the weapon gets: the first that has one, or null.</summary>
        public static WeaponEffect Shown(FittedRune[] runes)
        {
            foreach (FittedRune fitted in runes) if (HasLook(fitted.Rune)) return fitted.Rune;
            return null;
        }

        static bool HasLook(WeaponEffect rune)
        {
            return rune.Crystal != null || rune.Cracks != null || rune.WeaponFlames != null || rune.TrailColor.A > 0f || rune.TrailSparkColor.A > 0f;
        }

        /// <summary>The rune asset of this class (the first by file name), or null (the test key).</summary>
        public static WeaponEffect Find<T>() where T : WeaponEffect
        {
            foreach (WeaponEffect rune in WeaponEffect.All) if (rune is T) return rune;
            return null;
        }

        /// <summary>"Fire x1.5 + Lightning", for the log and the slot screen. The number only for a rune that is powered up.</summary>
        public static string Names(FittedRune[] runes)
        {
            string names = "";
            foreach (FittedRune fitted in runes)
                names += (names.Length > 0 ? " + " : "") + fitted.Rune.Name + (fitted.Power != 1f ? " x" + fitted.Power.ToString("0.##", CultureInfo.InvariantCulture) : "");
            return names.Length > 0 ? names : "no rune";
        }
    }
}
