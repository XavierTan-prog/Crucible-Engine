using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    // Enemy, the stats and the target it chooses.
    //
    // Stats: an EnemyData asset (EnemyData.cs) names everything that makes this enemy type
    // tougher, faster or deadlier than another. ApplyData copies it into the fields the rest
    // of the Enemy reads, before anything else runs, and sets the FlowFieldAgent's walking
    // numbers (the flow field itself is a shared service). The prefab keeps the rest: how this
    // model looks, its habits and its state graph.
    //
    // Target: the enemy decides who it goes for. By default that is the nearest player (its
    // StateGraphAgent's perception provides it). Other systems - a wave sending a share of its
    // enemies after the escort payload, say - only SUGGEST a target (SuggestTarget); the enemy
    // takes the most recent live suggestion and tells its brain. Clearing a suggestion
    // (null) sends it back to the nearest player.
    //
    // As a weapon wielder (IWeaponUser, Weapons/WeaponMechanic.cs) an enemy fires the shared
    // projectile mechanics (pellets, salvos, arcs) and heals from lifesteal; it has no mech body
    // for a hook pull, a shield block, a rock sweep or punch combos, so weapons that need them
    // are refused (CreateWeapon).
    public sealed partial class Enemy : IWeaponUser, IMeleeHitReceiver, IEnemyTeam   // Combat/CombatContracts.cs
    {
        void ApplyData()
        {
            if (data == null)
            {
                Log.Warning("[Enemy] " + Entity.Name + ": no EnemyData (Assets/Data/Enemies) - using the script's defaults");
                return;
            }
            maximumHealth = data.MaxHealth;
            detectRadius = data.DetectRadius;
            loseRadius = data.LoseRadius;
            arriveRadius = data.ArriveRadius;
            attackRange = data.AttackRange;
            minimumRange = data.MinimumRange;
            preferredRange = data.PreferredRange;
            minimumAttackDistance = data.MinimumAttackDistance;

            equippedWeaponId = data.Weapon != null ? data.Weapon.Id : "";
            weaponDamageMultiplier = data.DamageMultiplier;
            projectileSpeedMultiplier = data.ProjectileSpeedMultiplier;
            boltPrefab = data.Projectile;
            damage = data.UnarmedDamage;
            cooldown = data.AttackCooldown;           // its own pace, whatever weapon it carries
            fireDuration = data.FireDuration;
            releaseFrame = data.ReleaseFrame;
            facingAngle = data.FacingAngle;
            verticalReach = data.VerticalReach;
            weaponReach = data.WeaponReach;
            meleeWidth = data.MeleeWidth;
            meleeHeight = data.MeleeHeight;
            aimSpreadDegrees = data.AimSpreadDegrees;
            weaponContactSeconds = data.WeaponContactSeconds;
            groundTargetSplash = data.GroundTargetSplash;
            spawnCost = data.SpawnCost;

            dropPrefab = data.DropPrefab;
            dropChancePercent = data.DropChancePercent;
            rareDropPrefab = data.RareDrop;
            rareDropChancePercent = data.RareDropChancePercent;

            FlowFieldAgent legs = GetComponent<FlowFieldAgent>();
            if (legs != null)
            {
                legs.Speed = data.WalkSpeed;
                legs.Acceleration = data.Acceleration;
                legs.AngularSpeed = data.TurnSpeed;
            }
        }

        // ---- Target ---------------------------------------------------------------------------

        sealed class Suggestion { public object From; public Entity Target; }
        readonly List<Suggestion> suggestions = new List<Suggestion>();
        Entity chosenTarget;              // null = the nearest player, the brain's own default

        /// <summary>
        /// Asks this enemy to go for target instead of the nearest player. Each asker (from) has
        /// one suggestion; a new one from it replaces its last, null withdraws it. The newest live
        /// suggestion wins; a target that is destroyed or switched off is ignored.
        /// </summary>
        public void SuggestTarget(Entity target, object from)
        {
            for (int i = suggestions.Count - 1; i >= 0; i--)
                if (ReferenceEquals(suggestions[i].From, from)) suggestions.RemoveAt(i);
            if (target != null) suggestions.Add(new Suggestion { From = from, Target = target });
            ChooseTarget();
        }

        /// <summary>What it is going for by its own choice: a suggested target, or null for the nearest player.</summary>
        public Entity ChosenTarget { get { return chosenTarget; } }

        // Each frame, before sensing: the newest live suggestion, else none (the nearest player).
        // Only a change is passed to the brain.
        void ChooseTarget()
        {
            Entity next = null;
            for (int i = suggestions.Count - 1; i >= 0 && next == null; i--)
            {
                Entity t = suggestions[i].Target;
                if (t != null && t.IsAlive && t.IsActive) next = t;
            }
            // Only a change goes to the brain: a fresh enemy already goes for the nearest player, and
            // touching its graph before it has run would make the engine build it from inside C#.
            if (SameTarget(next, chosenTarget)) return;
            if (brain == null || !brain.SetTargetOverride(next)) return;   // outside Play or no graph: try again later
            chosenTarget = next;
        }

        static bool SameTarget(Entity a, Entity b)
        {
            if (ReferenceEquals(a, null) || ReferenceEquals(b, null)) return ReferenceEquals(a, b);
            return a == b;
        }

        // ---- IWeaponUser ----------------------------------------------------------------------

        Vector3 IWeaponUser.AttackOrigin { get { return Position + Vector3.Up * 0.5f; } }
        Vector3 IWeaponUser.AttackFacing { get { return Facing; } }
        bool IWeaponUser.SupportsLastingEffects { get { return false; } }
        BulletVolleys IWeaponUser.Volleys { get { return volleys ?? (volleys = new BulletVolleys(Entity)); } }
        BulletVolleys volleys;   // a Bullet firing (PartData.Bullet) still going
        MechCombatTargets.Target IWeaponUser.FindWeaponTarget(Vector3 origin, float range, MechCombatTargets.Target preferred,
                                                              List<MechCombatTargets.Target> excluded) { return null; }
        bool IWeaponUser.HasWeaponLine(Vector3 origin, Vector3 point)
        {
            Vector3 offset = point - origin;
            RaycastHit hit;
            return offset.Length < .001f || !Physics.Raycast(origin, offset.Normalized, out hit, offset.Length, MovementQueryMask, Entity);
        }
        float IWeaponUser.HitWithWeapon(MechCombatTargets.Target target, float amount, Vector3 origin, MechHitKind kind, Vector3 direction) { return 0f; }
        void IWeaponUser.ResolveWeaponBox(MechWeapon weapon, Vector3 origin, Vector3 forward, float reach, float width,
                                          float amount, float splashRadius, float splashDamage) {}
        void IWeaponUser.Heal(float amount) { RestoreHealth(amount); }
        bool IWeaponUser.StartHookPull(MechWeapon weapon, HookMechanic hook, Vector3 point) { return false; }
        bool IWeaponUser.StartDamageBlock(MechWeapon weapon, float seconds) { return false; }
        bool IWeaponUser.StartRockSweep(MechWeapon weapon, RockRingMechanic ring, float amount) { return false; }
        bool IWeaponUser.StartPunchCombo(MechWeapon weapon, PunchComboMechanic combo, Vector3 direction, float damageScale) { return false; }
    }
}
