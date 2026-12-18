/*************************************************************************
* \file:         EnemyMoves.cs
* \brief         What an enemy (or boss) can do: its Moves, set up in its
*                EnemyData asset, and the attack types a move can use.
*
* \details
*    An enemy has a list of moves (EnemyData.Moves). Each move says what it
*    IS: its Attack (picked from a dropdown in the Inspector), its reach
*    (range, how far off straight ahead it can start), its own cooldown, its
*    wind-up and the moment it lands. Which move is used WHEN is decided by
*    its Behaviour graph (Assets/Scripts/AI/EnemyMoveNodes.cs): Use Move
*    names one, Pick Move picks among some by the Weights set on its Use Move
*    nodes, Use Any Move takes any it can use. A move is played as the
*    wind-up with its warning lane, then the attack at the release moment.
*
*    Every enemy carries a weapon (it drops it), so the usual attack is a
*    Weapon Attack: tick Melee (swing it) and/or Ranged (fire its shot).
*    Damage = the weapon's Damage x the enemy's Damage Multiplier x the
*    move's own Damage Multiplier (a heavy version of the same swing).
*
*    ---- Adding a new attack type (a charge, a slam, a summon...)
*
*    Write one class here (or in its own file):
*
*        [Serializable]
*        public sealed class GroundSlam : EnemyAttack
*        {
*            public float Radius = 4f;               // its fields show in the Inspector
*            public float Damage = 30f;
*            public override AttackShape Shape(Enemy enemy) { return AttackShape.Box(Radius, Radius * 2f, 3f, 2.5f); }
*            public override void Release(Enemy enemy) { ... }   // what happens at the release moment
*        }
*
*    It appears in every move's Attack dropdown, for every enemy and boss -
*    nothing else changes. Attack objects live in a shared asset: keep no
*    per-enemy state in them (the enemy keeps that).
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    /// <summary>How the wind-up warns: a lane on the ground (the hit box, or a line to the aim), a circle, or nothing.</summary>
    public enum AttackWarning { Lane, Circle, None }

    /// <summary>What the enemy's attack loop needs to know about an attack: where it reaches, and how to warn.</summary>
    public struct AttackShape
    {
        public AttackWarning Warning; // Lane (default), Circle (CircleRadius, at the target's feet or round itself) or None
        public float CircleRadius;
        public bool CircleAtTarget;   // the circle is at the target's feet (else round the enemy)
        public bool Melee;            // hits a box in front of the enemy (else it shoots)
        public float Reach;           // melee: the box's depth; ranged: how far a shot does damage (0 = no limit)
        public float VerticalReach;   // melee: metres above or below it can hit
        public float Width, Height;   // melee: the box
        public float ContactSeconds;  // melee: seconds into the weapon's swing clip where it connects (0 = swing at the start)
        public float AimSpread;       // ranged: random degrees round the aim point
        public bool GroundSplash;     // ranged: aim at the ground at the target's feet (splash weapons)

        public static AttackShape Box(float reach, float width, float height, float verticalReach, float contactSeconds = 0f)
        {
            return new AttackShape { Melee = true, Reach = reach, Width = width, Height = height, VerticalReach = verticalReach, ContactSeconds = contactSeconds };
        }

        public static AttackShape Shot(float reach, float aimSpread = 0f, bool groundSplash = false)
        {
            return new AttackShape { Melee = false, Reach = reach, AimSpread = aimSpread, GroundSplash = groundSplash };
        }

        /// <summary>No hit of its own (a summon, a shield...): usable at any distance its move allows, with no warning.</summary>
        public static AttackShape Ability() { return new AttackShape { Melee = false, Warning = AttackWarning.None }; }

        /// <summary>This shape, warned with a circle.</summary>
        public AttackShape WithCircle(float radius, bool atTarget)
        {
            AttackShape shape = this;
            shape.Warning = AttackWarning.Circle;
            shape.CircleRadius = radius;
            shape.CircleAtTarget = atTarget;
            return shape;
        }
    }

    /// <summary>
    /// What a move does. Subclass it for a new kind of attack (see the file header): its public fields
    /// show in the Inspector, and it appears in every move's Attack dropdown.
    /// </summary>
    [Serializable]
    public abstract class EnemyAttack
    {
        /// <summary>Where it reaches and how it is warned, for this enemy.</summary>
        public abstract AttackShape Shape(Enemy enemy);

        /// <summary>Can this enemy use it at all (it has the weapon / bullet it needs)?</summary>
        public virtual bool Usable(Enemy enemy) { return true; }

        /// <summary>Seconds until it can be used again apart from the move's Cooldown (a weapon's fire rate or reload); 0 = ready.</summary>
        public virtual float ReadyIn(Enemy enemy) { return 0f; }

        /// <summary>The hit or the shot, at the move's release moment (Enemy.CurrentTarget is the target).</summary>
        public abstract void Release(Enemy enemy);

        /// <summary>
        /// As the move starts, once picked: anything it must check or reserve first (a clear lane, a
        /// place in the horde). False = not now; the move is dropped and another can be tried.
        /// </summary>
        public virtual bool Begin(Enemy enemy) { return enemy.AdmitMove(); }

        /// <summary>
        /// Every frame of the move. After the release, true = it is still going (a dash, a leap): the
        /// move lasts until it says false, even past its Duration.
        /// </summary>
        public virtual bool Tick(Enemy enemy, float deltaTime, bool released) { return false; }

        /// <summary>The move ended, or was cut short (the target lost, the enemy hit or killed): tidy up.</summary>
        public virtual void End(Enemy enemy) {}

        /// <summary>The Data Asset preview, during the wind-up: its warning. Default: the shape's (EnemyPreview.cs).</summary>
        public virtual void PreviewWindup(AttackPreview preview) { preview.Warn(PreviewShape(preview.Weapon)); }

        /// <summary>The Data Asset preview, at the release: what it does. Default: a pulse in front.</summary>
        public virtual void PreviewRelease(AttackPreview preview) { preview.Pulse(); }
        /// <summary>
        /// Where it reaches in the Data Asset preview, where there is no live enemy: weapon is the
        /// EnemyData's Weapon (may be null). Default: a 3 m box in front.
        /// </summary>
        public virtual AttackShape PreviewShape(PartData weapon) { return AttackShape.Box(3f, 3f, 3f, 3f); }

        /// <summary>Could it be used at all, in the preview (it is set up: a box ticked, a prefab given...)?</summary>
        public virtual bool PreviewUsable() { return true; }

        /// <summary>ReadyIn, in the preview.</summary>
        public virtual float PreviewReadyIn(AttackPreview preview) { return 0f; }
    }

    /// <summary>
    /// The enemy's weapon (EnemyData.Weapon), used the way the ticks say: Melee swings it (a hit box in
    /// front), Ranged fires its shot. A sword golem ticks Melee, a crossbow golem Ranged; tick both for a
    /// move that does both at once (a slash that also throws a shot). Neither ticked: the move is never used.
    /// </summary>
    [Serializable]
    public sealed class WeaponAttack : EnemyAttack
    {
        [Tooltip("Swing the weapon: a hit box in front, the weapon's Damage")] public bool Melee;
        [ShowIf("Melee")] [Min(0f)] [Tooltip("Melee: depth of the hit box, metres")] public float Reach = 3.85f;
        [ShowIf("Melee")] [Min(0f)] [Tooltip("Melee: width of the hit box")] public float Width = 5f;
        [ShowIf("Melee")] [Min(0f)] [Tooltip("Melee: height of the hit box")] public float Height = 3.5f;
        [ShowIf("Melee")] [Min(0f)] [Tooltip("Melee: metres above or below it can hit")] public float VerticalReach = 2.5f;
        [ShowIf("Melee")] [Min(0f)] [Tooltip("Melee: seconds into the weapon's Fire clip where it connects (0 = it swings as the move starts)")] public float ContactSeconds;

        [Tooltip("Fire the weapon's shot at the target, the weapon's Damage")] public bool Ranged;
        [ShowIf("Ranged")] [Tooltip("Ranged: what the shot looks like (a projectile prefab, e.g. Prefabs/Player/Projectile Bolt)")] public Prefab Projectile;
        [ShowIf("Ranged")] [Tooltip("Ranged: a different Bullet asset to fire (a pattern, homing, a lob...). Empty = the weapon's own Bullet")] public Bullet Bullet;
        [ShowIf("Ranged")] [Min(0f)] [Tooltip("Ranged: x the shot's speed")] public float ProjectileSpeedMultiplier = 1f;
        [ShowIf("Ranged")] [Min(0f)] [Tooltip("Ranged: random degrees round the aim point")] public float AimSpread;
        [ShowIf("Ranged")] [Tooltip("Ranged: aim at the ground at the target's feet, with a splash warning (splash weapons)")] public bool GroundTargetSplash;

        // Where it reaches: the swing's box when it swings (the shot comes with it), else the shot's range.
        public override AttackShape Shape(Enemy enemy) { return ShapeWith(enemy.EquippedWeapon); }
        public override bool PreviewUsable() { return Melee || Ranged; }
        public override AttackShape PreviewShape(PartData weapon) { return ShapeWith(weapon); }

        AttackShape ShapeWith(PartData weapon)
        {
            if (Melee) return AttackShape.Box(Reach, Width, Height, VerticalReach, ContactSeconds);
            float range = Bullet != null && Bullet.Main != null && Bullet.Main.Range > 0f ? Bullet.Main.Range
                        : weapon != null && weapon.Attack != MechAttackType.Melee ? weapon.Range : 0f;
            return AttackShape.Shot(range, AimSpread, GroundTargetSplash);
        }

        public override bool Usable(Enemy enemy)
        {
            if (Melee) return true;   // no weapon (a test golem): its Unarmed Damage
            return Ranged && (enemy.HasUsableWeapon || Bullet != null);
        }

        public override void PreviewRelease(AttackPreview preview)
        {
            if (Melee) { preview.HitBox(Reach, Width); if (!Ranged) preview.PaceSwing(); }
            if (Ranged) preview.FireWeapon(Bullet ?? (preview.Weapon != null ? preview.Weapon.Bullet : null) ?? Bullet.Default);
        }

        // The weapon sets the pace, as for the player: its Fire Rate between shots or swings, and its reload.
        public override float ReadyIn(Enemy enemy) { return enemy.WeaponReadyIn(this); }
        public override float PreviewReadyIn(AttackPreview preview) { return preview.WeaponReadyIn(Ranged); }

        public override void Release(Enemy enemy)
        {
            if (Melee)
            {
                bool armed = enemy.HasUsableWeapon;
                enemy.StrikeMelee(armed ? enemy.EquippedWeapon.Damage * enemy.weaponDamageMultiplier : enemy.damage, armed);
                if (!Ranged) enemy.PaceSwing();   // the next swing waits for the weapon's Fire Rate
            }
            if (Ranged) enemy.StartFiring(this);  // pulls the trigger: a magazine weapon keeps firing until it is empty
        }

        // A magazine weapon fires until the magazine is empty (then it reloads): the move lasts until then.
        public override bool Tick(Enemy enemy, float deltaTime, bool released) { return released && Ranged && enemy.KeepFiring(this, deltaTime); }
        public override void End(Enemy enemy) { enemy.StopFiring(); }
    }

    /// <summary>One step of a combo (or of a phase's opening): an attack and its timing.</summary>
    [Serializable]
    public class ComboStep
    {
        [Tooltip("For you and the logs")] public string Name = "";
        [Tooltip("What this step does")] public EnemyAttack Attack = new WeaponAttack();
        [Min(0.05f)] [Tooltip("Length of the step, seconds")] public float Duration = 0.6f;
        [Min(0f)] [Tooltip("When in the step it lands: 0 = at the start, 1 = at the end")] public float ReleaseAt = 0.6f;
        [Min(0f)] [Tooltip("x the damage, this step only")] public float DamageMultiplier = 1f;
    }

    /// <summary>
    /// A chain of attacks played back to back (swing, swing, slam), each aimed again at the target as it
    /// starts. The move's When decides when the combo can start (its first step's reach); the move's own
    /// Duration and Release At are not used, each step has its own. The move's Damage Multiplier scales
    /// every step.
    /// </summary>
    [Serializable]
    public sealed class ComboAttack : EnemyAttack
    {
        [Tooltip("Played in order, each straight after the last")] public ComboStep[] Steps;

        ComboStep First { get { return Steps != null && Steps.Length > 0 ? Steps[0] : null; } }

        public override AttackShape Shape(Enemy enemy)
        {
            return First != null && First.Attack != null ? First.Attack.Shape(enemy) : AttackShape.Box(3f, 3f, 3f, 3f);
        }

        public override AttackShape PreviewShape(PartData weapon)
        {
            return First != null && First.Attack != null ? First.Attack.PreviewShape(weapon) : base.PreviewShape(weapon);
        }

        public override bool Usable(Enemy enemy) { return First != null && First.Attack != null && !(First.Attack is ComboAttack) && First.Attack.Usable(enemy); }
        public override bool PreviewUsable() { return First != null && First.Attack != null && !(First.Attack is ComboAttack) && First.Attack.PreviewUsable(); }

        public override void Release(Enemy enemy) {}   // the enemy plays the steps (EnemyWeapon.cs)
    }

    /// <summary>One thing an enemy can do, and when. See the file header.</summary>
    [Serializable]
    public class EnemyMove
    {
        [Tooltip("For you and the logs, e.g. \"Overhead Smash\"")] public string Name = "";
        [Tooltip("What it does: pick a type, then fill in its fields")] public EnemyAttack Attack = new WeaponAttack();

        [Header("Reach and recharge")]
        [Min(0f)] [Tooltip("Seconds from its start until it can be used again")] public float Cooldown = 1.05f;
        [Min(0f)] [Tooltip("Not used when the target is closer than this, metres across the ground")] public float MinRange;
        [Min(0f)] [Tooltip("Not used when the target is further than this (0 = the enemy's Attack Range)")] public float MaxRange;
        [Min(0f)] [Tooltip("Degrees either side of straight ahead it can start from")] public float FacingAngle = 70f;

        [Header("Timing")]
        [Min(0.05f)] [Tooltip("Length of the move: wind-up and follow-through, seconds")] public float Duration = 0.7f;
        [Min(0f)] [Tooltip("When in the move the hit lands / the shot leaves: 0 = at the start, 0.5 = halfway, 1 = at the end (of Duration)")] public float ReleaseAt = 0.6f;

        [Header("Damage")]
        [Min(0f)] [Tooltip("This move only: x the damage (the weapon's Damage x the enemy's Damage Multiplier). 1 = normal; 2 = a heavy hit with the same weapon")]
        public float DamageMultiplier = 1f;
    }

    /// <summary>Picking a move among the ones that can be used now, by weight (the graph's Pick Move) or evenly.</summary>
    public static class EnemyMovePicker
    {
        /// <summary>
        /// One of `usable` (move indices): weights[i] is usable[i]'s (null = all the same). All weights 0:
        /// the first. -1 if none is usable.
        /// </summary>
        public static int Pick(List<int> usable, IList<float> weights, Random random)
        {
            if (usable == null || usable.Count == 0) return -1;
            if (weights == null) return usable[random.Next(usable.Count)];
            float total = 0f;
            for (int i = 0; i < usable.Count; i++) total += Math.Max(0f, weights[i]);
            if (total <= 0f) return usable[0];
            float roll = (float)(random.NextDouble() * total);
            for (int i = 0; i < usable.Count; i++)
            {
                roll -= Math.Max(0f, weights[i]);
                if (roll < 0f) return usable[i];
            }
            return usable[usable.Count - 1];
        }
    }
}
