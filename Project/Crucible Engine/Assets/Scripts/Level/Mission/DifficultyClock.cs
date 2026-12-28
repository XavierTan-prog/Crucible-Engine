/*************************************************************************
* \file:         DifficultyClock.cs
* \brief         Enemies get stronger and more numerous the longer a mission
*                runs (Risk of Rain 2's difficulty clock, squeezed into a
*                10-12 minute mission). Plain math, no engine calls.
*
* \details
*    LevelManager fills DifficultySettings from its Inspector fields and
*    asks Evaluate(settings, minutes, players) once a frame. The result's
*    scales are applied by:
*      Enemy          HealthScale / DamageScale, once, when it spawns
*                     (enemies already out keep the level they came at)
*      SpawnDirector  HordeScale: every wave's resource per refill and its
*                     most-alive cap
*      Enemy drops    DropScale: every drop row's chance, read as it dies
*      Dropped parts  Level: which rarities drop (Parts/WeaponRarity.cs)
*      DifficultyBar  Level, Tier and TierProgress: the bar on the HUD
*
*    The coefficient (RoR2's "difficulty coefficient"):
*      players     = 1 + ExtraPlayerScaling x (player count - 1)
*      per minute  = PerMinute x Difficulty x player count ^ 0.2
*      coefficient = players + per minute x minutes
*    Enemy level  = 1 + (coefficient - players) / CoefficientPerLevel,
*                   rounded down (whole levels, as RoR2's monsters)
*    Health       = HealthMultiplier x (1 + HealthPerLevel x (level - 1))
*    Damage       = DamageMultiplier x (1 + DamagePerLevel x (level - 1))
*    Drops        = DropMultiplier x (1 + DropPerLevel x (level - 1))
*    Horde        = HordeMultiplier x (1 + HordePerCoefficient x coefficient)
*                   / (1 + HordePerCoefficient) x (player count + 1) / 2
*                   (RoR2's spawn credits; 1 at the start for one player)
*    Tier         = (coefficient - players) / CoefficientPerTier, rounded
*                   down: Easy, Medium, Hard, Very Hard, Insane, Impossible,
*                   then Unstoppable from there on
*
*    RoR2's own numbers, for comparison: 0.0506 per minute per difficulty
*    point (Drizzle 1, Rainstorm 2, Monsoon 3) over stages of 5-10
*    minutes and runs of 30+; +30% health and +20% damage per level. Ours
*    defaults to about twice the clock (0.1), so a normal mission is at
*    coefficient 3 by minute 10 - where RoR2 is around minute 20 - and to
*    half the per-level gain (15% / 10%), because the mech does not stack
*    items the way an RoR2 survivor does.
*
*    Normal (2), one player, defaults - a new tier every 2 minutes:
*      minute   coefficient  level  health  damage  horde   drops   tier
*        0         1.0         1     1.00    1.00    1.00    1.00   Easy
*        2         1.4         2     1.15    1.10    1.11    1.05   Medium
*        5         2.0         4     1.45    1.30    1.29    1.15   Hard
*        8         2.6         5     1.60    1.40    1.46    1.20   Insane
*       10         3.0         7     1.90    1.60    1.57    1.30   Impossible
*       12         3.4         8     2.05    1.70    1.69    1.35   Unstoppable
*    Easy (1) takes twice as long to get there; hard (3) gets to
*    Impossible by about minute 6.7.
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    /// <summary>The numbers the clock runs on (LevelManager's Inspector fields).</summary>
    public struct DifficultySettings
    {
        public bool ScaleWithTime;          // false: the clock stays at the start (the multipliers still apply)
        public float Difficulty;            // 1 easy, 2 normal, 3 hard
        public float PerMinute;             // coefficient gained per minute per difficulty point
        public float StartMinutes;          // the clock starts this far in (a later mission in a run starts harder)
        public float MaxMinutes;            // the clock stops climbing here; 0 = never
        public float ExtraPlayerScaling;    // each player after the first adds this to the coefficient
        public float CoefficientPerLevel;   // the enemy level goes up 1 each time the coefficient rises this much
        public float HealthPerLevel;        // + this fraction of maximum health per level above 1
        public float DamagePerLevel;        // + this fraction of damage per level above 1
        public float DropPerLevel;          // + this fraction of every drop chance per level above 1
        public float HordePerCoefficient;   // how fast the horde grows with the coefficient
        public float CoefficientPerTier;    // the tier name changes each time the coefficient rises this much
        // Flat multipliers on top of the clock (1 = as authored).
        public float HealthMultiplier, DamageMultiplier, HordeMultiplier, DropMultiplier;

        /// <summary>The defaults LevelManager starts with.</summary>
        public static DifficultySettings Default
        {
            get
            {
                return new DifficultySettings
                {
                    ScaleWithTime = true, Difficulty = 2f, PerMinute = 0.1f, StartMinutes = 0f, MaxMinutes = 0f,
                    ExtraPlayerScaling = 0.3f, CoefficientPerLevel = 0.33f, HealthPerLevel = 0.15f, DamagePerLevel = 0.1f, DropPerLevel = 0.05f,
                    HordePerCoefficient = 0.4f, CoefficientPerTier = 0.4f,
                    HealthMultiplier = 1f, DamageMultiplier = 1f, HordeMultiplier = 1f, DropMultiplier = 1f,
                };
            }
        }
    }

    /// <summary>Where the clock is: the coefficient and what it does to enemies.</summary>
    public struct DifficultyState
    {
        public float Minutes;               // the clock's minutes (start minutes included, capped at the max)
        public float Coefficient;
        public int Level;                   // enemy level, 1 at the start
        public int Tier;                    // 0 = Easy
        public string TierName;
        public float TierProgress;          // tiers climbed, with the fraction (1.5 = halfway through Medium): the difficulty bar
        public float HealthScale, DamageScale, HordeScale, DropScale;

        /// <summary>Everything at 1: no level manager, or a test scene.</summary>
        public static DifficultyState Neutral
        {
            get { return new DifficultyState { Coefficient = 1f, Level = 1, TierName = DifficultyClock.TierNames[0], HealthScale = 1f, DamageScale = 1f, HordeScale = 1f, DropScale = 1f }; }
        }
    }

    public static class DifficultyClock
    {
        public static readonly string[] TierNames = { "Easy", "Medium", "Hard", "Very Hard", "Insane", "Impossible", "Unstoppable" };

        /// <summary>The clock after `playedMinutes` of play with this many players.</summary>
        public static DifficultyState Evaluate(DifficultySettings s, float playedMinutes, int playerCount)
        {
            int players = Math.Max(1, playerCount);
            float minutes = Finite(Math.Max(0f, s.StartMinutes) + Math.Max(0f, playedMinutes));
            if (s.MaxMinutes > 0f) minutes = Math.Min(minutes, s.MaxMinutes);
            if (!s.ScaleWithTime) minutes = 0f;

            float start = 1f + Math.Max(0f, s.ExtraPlayerScaling) * (players - 1);
            float perMinute = Math.Max(0f, s.PerMinute) * Math.Max(0f, s.Difficulty) * (float)Math.Pow(players, 0.2);
            float coefficient = start + perMinute * minutes;
            float climbed = coefficient - start;

            int level = 1 + (s.CoefficientPerLevel > 0f ? (int)Math.Floor(climbed / s.CoefficientPerLevel + 1e-4f) : 0);
            int tier = s.CoefficientPerTier > 0f ? (int)Math.Floor(climbed / s.CoefficientPerTier + 1e-4f) : 0;
            tier = Math.Max(0, Math.Min(TierNames.Length - 1, tier));
            float horde = Math.Max(0f, s.HordePerCoefficient);

            return new DifficultyState
            {
                Minutes = minutes,
                Coefficient = coefficient,
                Level = level,
                Tier = tier,
                TierName = TierNames[tier],
                TierProgress = s.CoefficientPerTier > 0f ? Math.Min(TierNames.Length, climbed / s.CoefficientPerTier) : 0f,
                HealthScale = Math.Max(0.01f, Math.Max(0f, s.HealthMultiplier) * (1f + Math.Max(0f, s.HealthPerLevel) * (level - 1))),
                DamageScale = Math.Max(0f, s.DamageMultiplier) * (1f + Math.Max(0f, s.DamagePerLevel) * (level - 1)),
                HordeScale = Math.Max(0f, s.HordeMultiplier) * (1f + horde * coefficient) / (1f + horde) * (players + 1) / 2f,
                DropScale = Math.Max(0f, s.DropMultiplier) * (1f + Math.Max(0f, s.DropPerLevel) * (level - 1)),
            };
        }

        static float Finite(float v) { return float.IsNaN(v) || float.IsInfinity(v) ? 0f : v; }
    }
}
