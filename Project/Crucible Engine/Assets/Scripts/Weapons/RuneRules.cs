/*************************************************************************
* \file:         RuneRules.cs
* \date          29 December 2026
* \version       1.3
* \brief         The numbers behind finding runes and how each rune looks on
*                the ground and in texts, as one data asset:
*                Assets/Data/Rune Rules.asset.
*
* \details
*    Double-click the asset in the Editor to change it. With the asset gone
*    the numbers below count; as they name no display and no looks, runes
*    then drop in the look of EXP, no text says where they went and there
*    is no slot screen.
*
*    The chance follows the enemy's Spawn Cost (EnemyData), like its EXP:
*    a golem of cost 1 drops a rune in 2.5% of the cases, an elite of cost
*    12 in 25%. Changing a Spawn Cost changes this as well.
*
*    The looks are here and not in the runes themselves (WeaponEffect.cs):
*    those fields are about the weapon that has the rune.
*
* \history
*    -v1.0 First version.
*    -v1.1 The pieces of the slot screen.
*    -v1.2 A rune waits for the pickup key, with a label.
*    -v1.3 A picture and a short text for each rune, and the pieces of the
*          golem screen.
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    /// <summary>How one rune looks where it is not on a weapon.</summary>
    [Serializable]
    public struct RuneLook
    {
        public WeaponEffect Rune;
        [Tooltip("The shard on the ground. Empty = the same as EXP")] public Material Shard;
        [Tooltip("Its name in texts, its picture and its arrows")] public Color Colour;
        [Tooltip("Its picture, white: Colour is put over it")] public Texture Icon;
        [Tooltip("What it does in a few words, over the rune on the ground and when it is taken: Hits burn golems")] public string Short;
    }

    public sealed class RuneRules : ScriptableObject
    {
        [Header("Drops")]
        [Min(0f)] [Tooltip("The chance that a golem drops a rune, in % for each point of its Spawn Cost")] public float PercentPerCost = 2.5f;
        [Range(0f, 100f)] [Tooltip("The chance never gets higher than this, in %")] public float MostPercent = 25f;

        [Header("On the ground")]
        [Min(0f)] [Tooltip("How near the mech has to be to take a rune with the pickup key, metres on the ground. The pickup range boost is for EXP only")] public float PickupRange = 3f;
        [Min(0.01f)] [Tooltip("Size of a rune, metres. EXP worth 1 is 0.4")] public float ShardSize = 0.9f;
        [Tooltip("The name over a rune, and the key that takes it (Prefabs/VFX/Rune Label). Empty = none")] public Prefab Label;

        [Header("Display")]
        [Min(0.5f)] [Tooltip("How long the text about a found rune stays, seconds")] public float NoticeSeconds = 3.5f;
        [Min(0.5f)] [Tooltip("The same until the golem screen has been opened once since the game was started: the text names its key")] public float FirstNoticeSeconds = 8f;
        [Tooltip("The text about a found rune and the golem screen (Prefabs/UI/Rune HUD). Empty = none")] public Prefab Hud;
        [Tooltip("One slot on the golem screen (Prefabs/UI/Rune Tile). Its size there is this prefab's")] public Prefab Tile;
        [Tooltip("One spare rune on the golem screen (Prefabs/UI/Rune Spare). Its size there is this prefab's")] public Prefab Spare;
        [Tooltip("One arrow on the golem screen (Prefabs/UI/Rune Link)")] public Prefab Link;
        [Tooltip("One small picture of a rune (Prefabs/UI/Rune Icon)")] public Prefab Icon;
        [Tooltip("One entry for each rune")] public RuneLook[] Looks;

        /// <summary>The chance that an enemy with this Spawn Cost drops a rune, in %.</summary>
        public float DropPercent(int cost) { return Math.Min(MostPercent, PercentPerCost * cost); }

        /// <summary>The look of this rune; for one without an entry the shard of EXP and white.</summary>
        public RuneLook LookOf(WeaponEffect rune)
        {
            if (Looks != null)
                foreach (RuneLook look in Looks)
                    if (ReferenceEquals(look.Rune, rune)) return look;
            return new RuneLook { Rune = rune, Colour = Color.White };
        }

        // ---------------------------------------------------------------- the one asset

        const string Path = "Data/Rune Rules.asset";
        static RuneRules current;
        static int loadedAt;

        /// <summary>The asset, or the default numbers if it is missing. Loaded again at each Play.</summary>
        public static RuneRules Current
        {
            get
            {
                if (current == null || loadedAt != Generation)
                {
                    loadedAt = Generation;
                    current = Load<RuneRules>(Path) ?? new RuneRules();
                }
                return current;
            }
        }
    }
}
