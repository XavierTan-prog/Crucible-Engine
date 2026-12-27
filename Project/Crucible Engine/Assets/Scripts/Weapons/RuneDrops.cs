/*************************************************************************
* \file:         RuneDrops.cs
* \date          27 December 2026
* \version       1.0
* \brief         Which runes a dropped weapon comes with, as one data asset:
*                Assets/Data/Rune Drops.asset.
*
* \details
*    Double-click the asset in the Editor to change it. With the asset gone
*    the numbers below count.
*
*    A loose weapon with Settle On Spawn (every drop) rolls once, when it
*    appears (MechPart.cs, OnCreate). FirstRunePercent decides whether it
*    has a rune at all, and NextRunePercent decides each further one, up to
*    MostRunes. It never has the same rune twice. With 33, 20 and 2: 67%
*    have none, 26.4% one and 6.6% two.
*
*    A weapon that does no damage (the Shield) never gets one: a rune's
*    damage is a share of the weapon's, so it would do nothing.
*
*    The rune stones for the golem's own slot use the same weights
*    (RollStone). How often one drops is in Golem Rune Slot.
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    /// <summary>One rune that can drop, and how often compared with the others.</summary>
    [Serializable]
    public struct RuneChance
    {
        public WeaponEffect Rune;
        [Min(0f)] [Tooltip("How often compared with the others: 2 comes twice as often as 1. 0 = never")] public float Weight;
    }

    public sealed class RuneDrops : ScriptableObject
    {
        [Min(0f)] [Tooltip("How many of the dropped weapons have a rune, %")] public float FirstRunePercent = 33f;
        [Min(0f)] [Tooltip("How many of those get one more, %. Asked again after each rune, up to Most Runes")] public float NextRunePercent = 20f;
        [Min(0)] [Tooltip("The most runes one weapon drops with. 0 = none ever")] public int MostRunes = 2;
        [Tooltip("The runes that can drop. Empty = every rune in Data/Runes, each as often as the others")] public RuneChance[] Pool;

        // Seeded like the stat rolls: two generators made at the same moment from the clock would give the same numbers.
        static readonly Random random = new Random(MechPartStatRoll.NewSeed());

        /// <summary>The runes for a newly dropped part. Never null; FittedRune.None for most, and for all that are no weapon or do no damage.</summary>
        public static FittedRune[] Roll(PartData part)
        {
            if (part == null || !part.IsWeapon || !(part.Damage > 0f)) return FittedRune.None;
            RuneDrops rules = Current;
            var fitted = new List<FittedRune>();
            while (fitted.Count < rules.MostRunes && random.NextDouble() * 100.0 < (fitted.Count == 0 ? rules.FirstRunePercent : rules.NextRunePercent))
            {
                WeaponEffect rune = rules.Pick(fitted);
                if (rune == null) break;   // it has all there are
                fitted.Add(new FittedRune(rune));
            }
            if (fitted.Count == 0) return FittedRune.None;
            FittedRune[] runes = fitted.ToArray();
            Log.Info("RuneDrops: a dropped " + part.Name + " has " + FittedRune.Names(runes) + ".");
            return runes;
        }

        /// <summary>The rune of one rune stone, by the same weights: never this one. Null = there is no other.</summary>
        public static WeaponEffect RollStone(WeaponEffect without)
        {
            var taken = new List<FittedRune>();
            if (without != null) taken.Add(new FittedRune(without));
            return Current.Pick(taken);
        }

        // One of the runes that are not taken yet, by weight, or null when none is left.
        WeaponEffect Pick(List<FittedRune> taken)
        {
            List<RuneChance> left = Left(taken);
            double total = 0.0;
            foreach (RuneChance chance in left) total += chance.Weight;
            double at = random.NextDouble() * total;
            foreach (RuneChance chance in left)
            {
                at -= chance.Weight;
                if (at < 0.0) return chance.Rune;
            }
            return left.Count > 0 ? left[left.Count - 1].Rune : null;   // rounding can leave a tiny rest after the last one
        }

        // The entries that can still be picked: with a rune, a weight above 0, and not on the weapon yet.
        List<RuneChance> Left(List<FittedRune> taken)
        {
            var left = new List<RuneChance>();
            if (Pool != null && Pool.Length > 0)
            {
                foreach (RuneChance chance in Pool)
                    if (chance.Rune != null && chance.Weight > 0f && !Has(taken, chance.Rune)) left.Add(chance);
                return left;
            }
            foreach (WeaponEffect rune in WeaponEffect.All)
                if (!Has(taken, rune)) left.Add(new RuneChance { Rune = rune, Weight = 1f });
            return left;
        }

        static bool Has(List<FittedRune> taken, WeaponEffect rune)
        {
            foreach (FittedRune fitted in taken) if (ReferenceEquals(fitted.Rune, rune)) return true;
            return false;
        }

        // ---------------------------------------------------------------- the one asset

        const string Path = "Data/Rune Drops.asset";
        static RuneDrops current;
        static int loadedAt;

        /// <summary>The asset, or the default numbers if it is missing. Loaded again at each Play.</summary>
        static RuneDrops Current
        {
            get
            {
                if (current == null || loadedAt != Generation)
                {
                    loadedAt = Generation;
                    current = Load<RuneDrops>(Path) ?? new RuneDrops();
                }
                return current;
            }
        }
    }
}
