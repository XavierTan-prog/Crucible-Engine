/*************************************************************************
* \file:         EnemyData.cs
* \brief         One enemy type's stats: a data asset (Assets/Data/Enemies)
*                edited in the Editor's Data Asset window.
*
* \details
*    The enemy prefab's Enemy script names its EnemyData ("Data"); the
*    script copies these values in when the enemy spawns (Enemy.ApplyData),
*    so the asset is the one place to change them. What stays on the prefab
*    is how this model looks and behaves: health bar height, hit flash,
*    ragdoll, telegraph, the state graph, strafe / retreat habits, elite and
*    spinner abilities.
*
*    What it can do is its list of Moves (EnemyMoves.cs): each says when it
*    may be used (range, weight, cooldown, wind-up) and what it does (its
*    Attack: a Weapon Attack - swing the weapon and/or fire its shot - or
*    any new attack type). Bosses and new enemies are made by adding moves.
*    Which move it uses when is its Behaviour, a state graph (the brain): its
*    Use Move node names one of these moves, Use Any Move picks among them,
*    and conditions such as Move Ready or Health Below switch states.
*
*    The weapon is a PartData, the same asset the player picks up: Weapon
*    Attack moves take damage and range from it. How often it
*    attacks: its weapon's own pace, as for the player (Fire Rate, Magazine,
*    Reload: a minigun empties its magazine, then reloads), and at least
*    each move's Cooldown. The multipliers scale
*    the weapon for this enemy (1 = the weapon's own numbers; the player's
*    side is scaled in GameBalance instead).
*
*    Waves read SpawnCost from here (SpawnCostOf), so EnemyTable is gone:
*    an enemy's cost lives with the enemy.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    [SectionTabs]
    public sealed class EnemyData : ScriptableObject
    {
        [Tooltip("The enemy this describes (waves find its cost through it)")] public Prefab Prefab;
        [Min(0)] [Tooltip("What it takes from a wave's budget (0 = never spawned by waves)")] public int SpawnCost = 1;

        [Section("Body")]
        [Min(1f)] public float MaxHealth = 100f;
        [Min(0f)] [Tooltip("Notices the player this close, metres")] public float DetectRadius = 40f;
        [Min(0f)] [Tooltip("... and gives up beyond this (keep it above Detect Radius)")] public float LoseRadius = 60f;

        [Section("Movement")]
        [Min(0f)] [Tooltip("Metres per second")] public float WalkSpeed = 6f;
        [Min(0f)] [Tooltip("Metres per second squared")] public float Acceleration = 15f;
        [Min(0f)] [Tooltip("Degrees per second")] public float TurnSpeed = 240f;
        [Header("Where it fights from")]
        [Min(0f)] [Tooltip("Further than this: chase on the flow field; closer: arrive")] public float ArriveRadius = 12f;
        [Min(0f)] [Tooltip("The distance it attacks from (a move with no Max Range uses this)")] public float AttackRange = 2.2f;
        [Min(0f)] [Tooltip("Backs off when closer than this")] public float MinimumRange = 0f;
        [Min(0f)] [Tooltip("Ranged: preferred firing distance (0 = 55% between the rings)")] public float PreferredRange = 0f;
        [Min(0f)] [Tooltip("Ranged: never fires closer than this")] public float MinimumAttackDistance = 0f;

        [Section("Weapon")]
        [Tooltip("What it carries and drops (a part, shared with the player); its moves swing or fire it")] public PartData Weapon;
        [Min(0f)] [Tooltip("This enemy: x the weapon's Damage, for every move")] public float DamageMultiplier = 1f;
        [HideIf("Weapon")] [Min(0f)] [Tooltip("Only with no Weapon (test golems): the damage of a Melee move")] public float UnarmedDamage = 12.5f;

        [Section("Moves")]
        [Tooltip("Its brain: the state graph that decides what it does and which of these moves it uses when (Use Move / Use Any Move nodes). Open shows it. Empty = the prefab's own graph")]
        public StateGraph Behaviour;
        [Tooltip("What it can do, in every phase. The Behaviour graph decides which and when: Use Move by name, Pick Move among some by weight, Use Any Move - any it can use right then (range, facing, cooldown)")]
        public EnemyMove[] Moves;

        [Section("Phases")]
        [Tooltip("Bosses: each row starts at its health %: faster, harder hits, a pause and an opening. Which moves it uses in a phase is its Behaviour graph's (In Phase arrows). Empty = one phase")]
        public EnemyPhase[] Phases;

        [Section("Drops")]
        [Inline] [Tooltip("What it may drop when it dies: one item at most. Each row rolls its own chance; if several succeed, one of them is picked at random. An empty item = its weapon's pickup")]
        public DropChance[] Drops = { new DropChance { ChancePercent = 25f } };
        [Inline] [Tooltip("Rolled first, each on its own chance. If any of these succeed, one of them drops and the Drops above don't")]
        public DropChance[] RareDrops;

        [Section("Preview")]
        [Min(0f)] [Tooltip("Preview only: its health %, to see each phase (0 to 100)")] public float PreviewHealthPercent = 100f;
        [Tooltip("Preview only: its health runs down and starts again, through every phase")] public bool PreviewHealthRunsDown;
        [ShowIf("PreviewHealthRunsDown")] [Min(1f)] [Tooltip("Seconds from full health to none")] public float PreviewRunDownSeconds = 40f;
        [Min(0f)] [Tooltip("Preview only: the farthest the player goes from it, metres (0 = a little past its longest move). How it moves: the settings left of the preview")] public float PreviewFarthest;

        // The Data Asset window's live preview (EnemyPreview.cs).
        [NonSerialized] EnemyPreview preview;
        public void DrawPreview(float deltaTime) { (preview ?? (preview = new EnemyPreview(this))).Tick(deltaTime); }

        // ---------------------------------------------------------------- lookup by prefab

        static List<EnemyData> list;
        static int builtAt;

        /// <summary>The EnemyData describing this prefab, or null.</summary>
        public static EnemyData ForPrefab(Prefab prefab)
        {
            if (prefab == null) return null;
            Build();
            foreach (EnemyData data in list) if (data.Prefab == prefab) return data;
            return null;
        }

        /// <summary>The EnemyData whose Prefab has this file name (offline tests have names, not prefabs).</summary>
        public static EnemyData ForPrefabName(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            Build();
            foreach (EnemyData data in list) if (data.Prefab != null && data.Prefab.Name == name) return data;
            return null;
        }

        /// <summary>A wave's cost for this enemy (0 = not spawnable: no EnemyData for it).</summary>
        public static int SpawnCostOf(Prefab prefab, string name)
        {
            EnemyData data = ForPrefab(prefab) ?? ForPrefabName(name);
            return data != null ? Math.Max(0, data.SpawnCost) : 0;
        }

        static void Build()
        {
            int generation = Generation;
            if (list != null && builtAt == generation) return;
            builtAt = generation;
            list = new List<EnemyData>(LoadAll<EnemyData>());
        }
    }

    /// <summary>One row of an enemy's drops: an item and its chance.</summary>
    [Serializable]
    public struct DropChance
    {
        [Tooltip("The pickup it drops; empty = its weapon's pickup")] public Prefab Item;
        [Min(0f)] [Tooltip("% chance it drops, 0 to 100")] public float ChancePercent;

        /// <summary>
        /// Which rows succeed: the rare rows first, each on its own chance; if none of them did, the usual
        /// rows, each on its own chance (or overrideChance, when it is 0 or more). A row with no item
        /// means weaponPickup. Adds to `result`; an enemy drops only one of them (PickOne). True if a
        /// rare row succeeded. chanceScale multiplies every row's own chance
        /// (the level's drop rate multiplier), not overrideChance.
        /// </summary>
        public static bool Roll(DropChance[] drops, DropChance[] rareDrops, Prefab weaponPickup, float overrideChance, Random random, List<Prefab> result,
                                float chanceScale = 1f)
        {
            if (float.IsNaN(chanceScale) || float.IsInfinity(chanceScale) || chanceScale < 0f) chanceScale = 1f;
            int before = result.Count;
            if (rareDrops != null)
                foreach (DropChance row in rareDrops)
                {
                    Prefab item = row.Item ?? weaponPickup;
                    if (item != null && random.NextDouble() * 100.0 < row.ChancePercent * chanceScale) result.Add(item);
                }
            if (result.Count > before) return true;
            if (drops == null) return false;
            foreach (DropChance row in drops)
            {
                Prefab item = row.Item ?? weaponPickup;
                float chance = overrideChance >= 0f ? overrideChance : row.ChancePercent * chanceScale;
                if (item != null && random.NextDouble() * 100.0 < chance) result.Add(item);
            }
            return false;
        }

        /// <summary>The one item that drops: any of those that succeeded, equally likely; null if none did.</summary>
        public static Prefab PickOne(List<Prefab> succeeded, Random random)
        {
            return succeeded.Count > 0 ? succeeded[random.Next(succeeded.Count)] : null;
        }
    }

    /// <summary>
    /// Game-wide tuning that belongs to no single part or enemy (Assets/Data/Game Balance.asset).
    /// The player's side of the balance: enemies use their weapons' real numbers, and the mech
    /// is scaled here to match.
    /// </summary>
    public sealed class GameBalance : ScriptableObject
    {
        public float PlayerHealthMultiplier = 1f;   // x the mech's maximum health (the sum of its parts)

        const string Path = "Data/Game Balance.asset";
        static GameBalance current;
        static int loadedAt;

        /// <summary>The balance asset, or defaults (all 1) if it is missing. Reloaded each Play.</summary>
        public static GameBalance Current
        {
            get
            {
                if (current == null || loadedAt != Generation)
                {
                    loadedAt = Generation;
                    current = Load<GameBalance>(Path) ?? new GameBalance();
                }
                return current;
            }
        }
    }
}
