/*************************************************************************
* \file:         LevelRules.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          24 December 2026
* \version       1.0
* \brief         Every number behind levels, EXP and the three cards, as one
*                data asset: Assets/Data/Level Rules.asset.
*
* \details
*    Double-click the asset in the Editor to change it. With the asset gone
*    the numbers below count, and as they name no prefabs, EXP then arrives
*    at once and there is no display to pick a card on.
*
*    EXP for the next level = FirstLevelExp + MoreEachLevel x (level - 1),
*    so 20, 40, 60 and so on. An enemy is worth its Spawn Cost (EnemyData):
*    1 for a sword golem, 12 for an elite.
*
*    PauseOnLevelUp does nothing yet. The engine has no way to pause the
*    game from a script; until it has, the fight goes on behind the cards.
*
* \history
*    -v1.0 First version.
*    -v1.1 Loose parts can be scrapped for EXP.
*    -v1.2 Slots for unique passives (Progress/Passive.cs).
*    -v1.3 No rune ranks. Attack speed is a boost.
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    /// <summary>One kind of boost card: a bonus that can be taken a few times.</summary>
    [Serializable]
    public sealed class Boost
    {
        [Tooltip("The card's title. Each boost needs its own: it is counted by name")] public string Name = "";
        [Tooltip("The line under it. {0} is replaced by the amount")] public string Description = "";
        public MechStat Stat;
        [Tooltip("How much each card gives. Max Health without Percent is in part units, like a part's own Health")] public float Amount;
        [Tooltip("On: Amount is a percentage. Attack only works as a percentage")] public bool Percent;
        [Min(0)] [Tooltip("How often it can be taken")] public int Most = 5;

        public Boost() {}   // the engine makes one before it fills in the fields
        public Boost(string name, string description, MechStat stat, float amount, bool percent)
        {
            Name = name; Description = description; Stat = stat; Amount = amount; Percent = percent;
        }
    }

    /// <summary>A part that is worth something else than the usual when it is scrapped.</summary>
    [Serializable]
    public struct ScrapValue
    {
        public PartData Part;
        [Min(0)] public int Exp;
    }

    public sealed class LevelRules : ScriptableObject
    {
        [Header("Levels")]
        [Min(1)] [Tooltip("EXP from level 1 to level 2")] public int FirstLevelExp = 20;
        [Min(0)] [Tooltip("Every level after that costs this much more than the one before")] public int MoreEachLevel = 20;
        [Min(1)] public int HighestLevel = 20;
        [Tooltip("On: every scene with a mech starts at level 1, 0 EXP, no boosts, no passives, no points and an empty golem rune slot, a retry too. Off: all of it stays until the game is closed")] public bool RestartEachMission = true;
        [Tooltip("Does nothing yet: stopping the game while choosing needs an engine change first")] public bool PauseOnLevelUp = false;

        [Header("EXP on the ground")]
        [Tooltip("What a defeated golem leaves behind. Empty = its EXP arrives at once")] public Prefab ShardPrefab;
        [Min(0f)] [Tooltip("A shard this close flies to the mech, metres (before the pickup range boost)")] public float PickupRange = 6f;
        [Min(1)] [Tooltip("With this many on the ground, a new one is added to the nearest instead")] public int MostShards = 60;
        [Min(0.01f)] [Tooltip("Size of a shard worth 1, metres. One worth 8 is twice as large")] public float ShardSize = 0.4f;
        [Min(0f)] [Tooltip("How far it floats over the ground, metres")] public float ShardHeight = 0.9f;
        [Min(1f)] [Tooltip("How fast it sets off towards the mech, m/s. It gets faster on the way, so it always arrives")] public float FlySpeed = 10f;
        [Min(0f)] [Tooltip("How much faster it gets each second, m/s")] public float FlyAcceleration = 60f;

        [Header("Scrapping parts")]
        [Min(0)] [Tooltip("EXP for a loose part, whichever it is. 0 = parts can't be scrapped")] public int ScrapExp = 2;
        [Tooltip("Parts that are worth something else")] public ScrapValue[] ScrapValues;
        [Min(0.05f)] [Tooltip("How long the pickup key is held for it, seconds. Shorter is a tap, which opens the swap")] public float ScrapHoldSeconds = 0.5f;
        [Tooltip("The bar that fills meanwhile (Prefabs/UI/Scrap Bar). Empty = none")] public Prefab ScrapBar;

        [Header("Cards")]
        [Tooltip("The level, the EXP bar and the three cards. Empty = none of them")] public Prefab Hud;
        [Tooltip("What the boost cards can be")] public Boost[] Boosts =
        {
            new Boost("Max health", "{0} health, and heals as much", MechStat.MaxHealth, 20f, false),
            new Boost("Attack", "{0} damage with every weapon", MechStat.Attack, 10f, true),
            new Boost("Attack speed", "{0} attack speed with every weapon", MechStat.AttackSpeed, 10f, true),
            new Boost("Speed", "{0} walking and running speed", MechStat.MoveSpeed, 5f, true),
            new Boost("Pickup range", "{0} range for picking up EXP", MechStat.PickupRange, 25f, true),
        };
        [Range(0, 3)] [Tooltip("How many unique passives can be worn at once. What they are: the assets in Data/Passives. 0 = none are offered")] public int PassiveSlots = 3;
        [Min(0f)] [Tooltip("The Repair card, offered when too little else is left: heals this much of the maximum health, %")] public float RepairPercent = 25f;

        [Header("Testing")]
        [Tooltip("On: the L key gives the EXP for one more level, P wears only the next passive of the list, O puts the next test runes on (Fire, Lightning, both, none), I puts the next rune into the golem's slot (each one, then none), and U drops a rune stone ahead")] public bool TestKeys = false;

        /// <summary>The EXP for scrapping this part. A part with rolled numbers counts as its type.</summary>
        public int ScrapWorth(PartData part)
        {
            if (ScrapValues != null)
                foreach (ScrapValue value in ScrapValues)
                    if (value.Part != null && string.Equals(value.Part.Id, part.Id, StringComparison.OrdinalIgnoreCase)) return Math.Max(0, value.Exp);
            return Math.Max(0, ScrapExp);
        }

        /// <summary>The EXP it takes to get from this level to the next.</summary>
        public int ExpToNext(int level) { return Math.Max(1, FirstLevelExp + MoreEachLevel * (Math.Max(1, level) - 1)); }

        // ---------------------------------------------------------------- the one asset

        const string Path = "Data/Level Rules.asset";
        static LevelRules current;
        static int loadedAt;

        /// <summary>The asset, or the default numbers if it is missing. Loaded again at each Play.</summary>
        public static LevelRules Current
        {
            get
            {
                if (current == null || loadedAt != Generation)
                {
                    loadedAt = Generation;
                    current = Load<LevelRules>(Path) ?? new LevelRules();
                }
                return current;
            }
        }
    }
}
