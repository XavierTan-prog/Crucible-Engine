/*************************************************************************
* \file:         PlayerProgress.Runes.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          24 December 2026
* \version       1.0
* \brief         PlayerProgress, part: which weapon type has which rune, and
*                how strong it is.
*
* \details
*    A rune sits on the weapon TYPE (PartData.Id, "mace"), not on the one
*    weapon the mech holds. Every Mace picked up later has it too, so
*    swapping parts never throws a rune away. A looted part with rolled
*    stats keeps its type's Id, so it counts as well.
*
*    One rune for each type, with a rank from 1 to Level Rules' Most Rune
*    Rank. What a rank is worth is in Level Rules too.
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public static partial class PlayerProgress
    {
        sealed class OwnedRune { public WeaponEffect Effect; public int Rank; }

        static readonly Dictionary<string, OwnedRune> runes = new Dictionary<string, OwnedRune>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The rune on this weapon type (PartData.Id), or null.</summary>
        public static WeaponEffect RuneOf(string partId)
        {
            OwnedRune owned = Owned(partId);
            return owned != null ? owned.Effect : null;
        }

        /// <summary>That rune's rank, from 1. 0 with no rune.</summary>
        public static int RankOf(string partId)
        {
            OwnedRune owned = Owned(partId);
            return owned != null ? owned.Rank : 0;
        }

        /// <summary>Puts a rune on a weapon type at this rank, in place of the one it had. null takes it off.</summary>
        public static void SetRune(string partId, WeaponEffect rune, int rank = 1)
        {
            if (string.IsNullOrEmpty(partId)) return;
            DropOldPlay();
            if (rune == null) { runes.Remove(partId); return; }
            rank = Math.Max(1, Math.Min(LevelRules.Current.MostRuneRank, rank));
            runes[partId] = new OwnedRune { Effect = rune, Rank = rank };
            Log.Info("PlayerProgress: " + rune.Name + " rune, rank " + rank + ", on " + partId + ".");
        }

        static OwnedRune Owned(string partId)
        {
            DropOldPlay();
            OwnedRune owned;
            return !string.IsNullOrEmpty(partId) && runes.TryGetValue(partId, out owned) ? owned : null;
        }
    }
}
