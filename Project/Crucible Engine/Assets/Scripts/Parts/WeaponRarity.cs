/*************************************************************************
* \file:         WeaponRarity.cs
* \brief         Rarities of dropped weapons and body parts: how much damage
*                or health each gives, its glow, and how likely each is to
*                drop as the mission goes on. A data asset
*                (Assets/Data/Weapon Rarity.asset).
*
* \details
*    A dropped part is its own copy of its PartData (MechPartStatRoll).
*    Its rarity decides the range its Damage, Splash Damage and Health are
*    rolled in, as multiples of the part's own numbers, so one table suits
*    a Minigun (9) and a Cannon (200):
*
*        Crossbow Arm, 70 damage     Normal x0.9 to 1.1  =  63 to 77
*                                    Rare   x1.1 to 1.5  =  77 to 105
*                                    Epic   x1.5 to 2.2  = 105 to 154
*        Golem Head, 50 health       45 to 55, 55 to 75, 75 to 110
*
*    Its other stats keep the ordinary +-10% roll. Damage and health have
*    their own ranges, so one can be tuned without the other.
*
*    Odds follow the enemy level (LevelManager's difficulty clock; level 1
*    without one). A rarity can't drop below its From Level; there it has
*    its Start Weight, and moves evenly to its Late Weight at Late Level.
*    Its chance is its weight's share of the total. With the defaults:
*
*        level (minute, normal)   Normal   Rare   Epic
*          1   (0)                  90%     10%      -
*          4   (5)                  63%     32%     5%
*          7   (10)                 26%     50%    24%
*          8   (12)                 15%     55%    30%
*
*    Any part with damage or health to scale has a rarity. The Shield has
*    neither, so it has none until it is given some Health. Parts the mech
*    starts with, and the weapons enemies use, are the authored ones.
*
*    A loose part glows in its rarity's colour (DropGlow.cs), as strongly
*    as the rarity's Glow number.
*
*    Read it with WeaponRarity.Of(part) or part.Rarity (null = none). A new
*    rarity is one more row, lowest first.
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    /// <summary>One rarity: a row of Weapon Rarity.asset.</summary>
    [Serializable]
    public sealed class RarityTier
    {
        [Tooltip("Shown on the swap card")] public string Name = "Normal";
        [Tooltip("The part's name on the swap card, and its glow on the ground")] public Color Colour = Color.White;
        [Min(0f)] [Tooltip("Lowest roll: x the weapon's own Damage and Splash Damage")] public float DamageFrom = 0.9f;
        [Min(0f)] [Tooltip("Highest roll: x the weapon's own Damage and Splash Damage")] public float DamageTo = 1.1f;
        [Min(0f)] [Tooltip("Lowest roll: x the part's own Health (heads, torsos, legs)")] public float HealthFrom = 0.9f;
        [Min(0f)] [Tooltip("Highest roll: x the part's own Health (heads, torsos, legs)")] public float HealthTo = 1.1f;
        [Min(0f)] [Tooltip("How strongly it glows on the ground: 1 = as the Glow prefab, 0 = no glow")] public float Glow = 1f;
        [Min(1)] [Tooltip("The enemy level it starts to drop at (1 = from the start of the mission)")] public int FromLevel = 1;
        [Min(0f)] [Tooltip("How likely at From Level, against the other rarities' weights")] public float StartWeight = 1f;
        [Min(0f)] [Tooltip("How likely from Late Level on, against the other rarities' weights")] public float LateWeight = 1f;
    }

    public sealed class WeaponRarity : ScriptableObject
    {
        [Min(2)] [Tooltip("The enemy level at which every rarity reaches its Late Weight (8 = minute 12 on normal)")]
        public int LateLevel = 8;
        [Tooltip("The glow over a part lying in the world (DropGlow.cs colours its lights, beams and particles); none = no glow")]
        public Prefab Glow;
        [Tooltip("Lowest first")]
        public RarityTier[] Tiers =
        {
            new RarityTier { Name = "Normal", Colour = Color.White, DamageFrom = 0.9f, DamageTo = 1.1f, HealthFrom = 0.9f, HealthTo = 1.1f, Glow = 0.35f, FromLevel = 1, StartWeight = 90f, LateWeight = 15f },
            new RarityTier { Name = "Rare", Colour = new Color(0.35f, 0.65f, 1f), DamageFrom = 1.1f, DamageTo = 1.5f, HealthFrom = 1.1f, HealthTo = 1.5f, Glow = 1f, FromLevel = 1, StartWeight = 10f, LateWeight = 55f },
            new RarityTier { Name = "Epic", Colour = new Color(0.8f, 0.45f, 1f), DamageFrom = 1.5f, DamageTo = 2.2f, HealthFrom = 1.5f, HealthTo = 2.2f, Glow = 1.6f, FromLevel = 4, StartWeight = 5f, LateWeight = 30f },
        };

        const string Path = "Data/Weapon Rarity.asset";
        static WeaponRarity current;
        static int loadedAt;

        /// <summary>The asset, or the defaults above if it is missing. Reloaded each Play.</summary>
        public static WeaponRarity Current
        {
            get
            {
                if (current == null || loadedAt != Generation)
                {
                    loadedAt = Generation;
                    current = Load<WeaponRarity>(Path) ?? new WeaponRarity();
                }
                return current;
            }
        }

        /// <summary>The enemy level now, which the odds follow: 1 in a scene without a level manager.</summary>
        public static int CurrentLevel
        {
            get { LevelManager level = LevelManager.Active; return level != null ? level.Difficulty.Level : 1; }
        }

        /// <summary>Can this part have a rarity? One with damage or health to scale.</summary>
        public static bool AppliesTo(PartData part) { return part != null && (part.Health > 0f || part.IsWeapon && (part.Damage > 0f || part.SplashDamage > 0f)); }

        /// <summary>The part's rarity: the one it rolled, the lowest for an authored part, null for a part that has none.</summary>
        public static RarityTier Of(PartData part)
        {
            if (!AppliesTo(part)) return null;
            RarityTier[] tiers = Current.Tiers;
            return part.Rarity ?? (tiers != null && tiers.Length > 0 ? tiers[0] : null);
        }

        /// <summary>This rarity's weight at an enemy level (0 = can't drop yet).</summary>
        public float WeightAt(RarityTier tier, int level)
        {
            if (tier == null || level < tier.FromLevel) return 0f;
            float span = LateLevel - tier.FromLevel;
            float t = span > 0f ? MechMath.Clamp01((level - tier.FromLevel) / span) : 1f;
            return Math.Max(0f, tier.StartWeight + (tier.LateWeight - tier.StartWeight) * t);
        }

        /// <summary>The chance (0..1) that a part dropped at this enemy level has this rarity.</summary>
        public float ChanceAt(RarityTier tier, int level)
        {
            float total = 0f;
            if (Tiers != null) foreach (RarityTier t in Tiers) total += WeightAt(t, level);
            return total > 0f ? WeightAt(tier, level) / total : 0f;
        }

        /// <summary>A rarity for a drop at this enemy level; roll01 is from 0 up to (not including) 1. Null: no rows.</summary>
        public RarityTier Pick(int level, double roll01)
        {
            if (Tiers == null || Tiers.Length == 0) return null;
            double roll = roll01;
            RarityTier last = Tiers[0];
            foreach (RarityTier tier in Tiers)
            {
                float chance = ChanceAt(tier, level);
                if (chance <= 0f) continue;
                last = tier;
                if (roll < chance) return tier;
                roll -= chance;
            }
            return last;   // rounding, or every weight 0
        }
    }
}
