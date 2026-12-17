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
*    The weapon is a PartData, the same asset the player picks up: the enemy
*    knows the general kind of weapon it carries and takes damage, range and
*    projectile from it. How often it attacks is its own (AttackCooldown):
*    its wind-up and follow-through set the pace, not the weapon's FireRate. The multipliers scale those for this
*    enemy (1 = the weapon's own numbers; the player's side is scaled in
*    GameBalance instead).
*
*    Waves read SpawnCost from here (SpawnCostOf), so EnemyTable is gone:
*    an enemy's cost lives with the enemy.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class EnemyData : ScriptableObject
    {
        public Prefab Prefab;                       // the enemy this describes (waves find the cost through it)
        public int SpawnCost = 1;                   // what it takes from a wave's resource (0 = never spawned)

        // ---- Health and senses
        public float MaxHealth = 100f;
        public float DetectRadius = 40f;            // notices the player this close
        public float LoseRadius = 60f;              // ... and gives up beyond this (keep it above DetectRadius)

        // ---- Movement (its FlowFieldAgent's; the flow field itself is shared)
        public float WalkSpeed = 6f;                // m/s
        public float Acceleration = 15f;            // m/s^2
        public float TurnSpeed = 240f;              // degrees per second

        // ---- Where it fights from
        public float ArriveRadius = 12f;            // further than this: chase on the flow field; closer: arrive
        public float AttackRange = 2.2f;            // the distance it attacks from
        public float MinimumRange = 0f;             // backs off when closer than this
        public float PreferredRange = 0f;           // ranged: preferred firing distance; 0 = 55% between the rings
        public float MinimumAttackDistance = 0f;    // ranged: never fires closer than this

        // ---- Its weapon (a PartData, shared with the player)
        public PartData Weapon;                     // none = unarmed (UnarmedDamage)
        public float DamageMultiplier = 1f;         // x the weapon's Damage
        public float ProjectileSpeedMultiplier = 1f;// x the weapon's ProjectileSpeed
        public Prefab Projectile;                   // the shot it fires (ranged weapons)
        public float UnarmedDamage = 12.5f;         // no weapon: melee damage
        public float AttackCooldown = 1.05f;        // seconds from one attack's start to the next: the enemy's own
                                                    // pace (its wind-up, FireDuration, has to fit), not the weapon's FireRate

        // ---- The attack's shape and timing
        public float FireDuration = 0.7f;           // length of one attack (wind-up + follow-through)
        public float ReleaseFrame = 0.6f;           // 0..1: when in the attack the hit lands / the shot leaves
        public float FacingAngle = 70f;             // degrees either side of straight ahead it can attack
        public float VerticalReach = 2.5f;          // melee: metres above or below it can hit
        public float WeaponReach = 3.85f;           // melee: depth of the hit box; ranged: how far a shot does damage
        public float MeleeWidth = 5f;               // the melee hit box
        public float MeleeHeight = 3.5f;
        public float AimSpreadDegrees = 0f;         // ranged: random cone round the aim point
        public float WeaponContactSeconds = 0f;     // melee: seconds into the weapon's Fire clip where it connects
        public bool GroundTargetSplash = false;     // splash weapons: aim at the ground at the target's feet

        // ---- Drops
        public float DropChancePercent = 25f;       // drops its weapon's pickup (or Drop, if set)
        public Prefab Drop;                         // instead of the weapon's pickup; none = the weapon's
        public Prefab RareDrop;                     // rolled first; when it drops, the usual part does not
        public float RareDropChancePercent = 0f;

        /// <summary>The part it drops: Drop if set, else its weapon's pickup.</summary>
        public Prefab DropPrefab { get { return Drop ?? (Weapon != null ? Weapon.Pickup : null); } }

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
