/*************************************************************************
* \file:         PlayerProgress.Runes.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          24 December 2026
* \version       1.0
* \brief         PlayerProgress, part: which weapon type has which rune.
*
* \details
*    A rune sits on the weapon TYPE (PartData.Id, "mace"), not on the one
*    weapon the mech holds. Every Mace picked up later has it too, so
*    swapping parts never throws a rune away. A looted part with rolled
*    stats keeps its type's Id, so it counts as well.
*
*    One rune for each type. No level card gives one: SetRune is the way in.
*
* \history
*    -v1.0 First version.
*    -v1.1 No ranks.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public static partial class PlayerProgress
    {
        static readonly Dictionary<string, WeaponEffect> runes = new Dictionary<string, WeaponEffect>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The rune on this weapon type (PartData.Id), or null.</summary>
        public static WeaponEffect RuneOf(string partId)
        {
            DropOldPlay();
            WeaponEffect rune;
            return !string.IsNullOrEmpty(partId) && runes.TryGetValue(partId, out rune) ? rune : null;
        }

        /// <summary>Puts a rune on a weapon type, in place of the one it had. null takes it off.</summary>
        public static void SetRune(string partId, WeaponEffect rune)
        {
            if (string.IsNullOrEmpty(partId)) return;
            DropOldPlay();
            if (rune == null) { runes.Remove(partId); return; }
            runes[partId] = rune;
            Log.Info("PlayerProgress: " + rune.Name + " rune on " + partId + ".");
        }
    }
}
