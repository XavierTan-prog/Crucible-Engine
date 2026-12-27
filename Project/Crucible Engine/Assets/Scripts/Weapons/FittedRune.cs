/*************************************************************************
* \file:         FittedRune.cs
* \date          27 December 2026
* \version       1.0
* \brief         One rune in use on one weapon, with its own cooldown.
*
* \details
*    The rune itself (WeaponEffect) is a shared asset without state, so what
*    changes while playing is here. A weapon has an array of these.
*
*    An array is never changed once it is in use, only replaced as a whole:
*    a hit keeps the array the weapon had at that moment and reads it a
*    frame later (MechPlayer.Progress.cs).
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
namespace Crucible.Scripts
{
    public sealed class FittedRune
    {
        /// <summary>No runes. Used in place of null.</summary>
        public static readonly FittedRune[] None = new FittedRune[0];

        public readonly WeaponEffect Rune;
        public float ReadyAt;   // Time.ElapsedTime from which its OnHit may happen again

        public FittedRune(WeaponEffect rune) { Rune = rune; }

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

        /// <summary>"Fire + Lightning", for the log.</summary>
        public static string Names(FittedRune[] runes)
        {
            string names = "";
            foreach (FittedRune fitted in runes) names += (names.Length > 0 ? " + " : "") + fitted.Rune.Name;
            return names.Length > 0 ? names : "no rune";
        }
    }
}
