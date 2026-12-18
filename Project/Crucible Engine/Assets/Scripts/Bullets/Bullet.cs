/*************************************************************************
* \file:         Bullet.cs
* \brief         One data asset that says everything about what a weapon
*                shoots (BulletPro's Emitter Profile, in one Inspector):
*                how the bullet looks and flies, how many leave at once and
*                in what layout, what it does when fired / on a hit / when
*                it ends, and - behind checkboxes - curves over its life,
*                homing, and a firing pattern over time.
*
* \details
*    A weapon part points at a Bullet (PartData.Bullet). Firing it:
*      - without Pattern: one volley of the main bullet (Count bullets laid
*        out by Layout, aimed at the target or straight ahead);
*      - with Pattern: its steps, in order - Fire (a volley of this bullet),
*        Fire Child, Wait, Turn (at once, or over some seconds), Aim, Repeat,
*        Play Sound.
*
*    Children are more bullets kept in the same asset, each with its own
*    settings and a Name. Events (Fire Child) and pattern steps pick them by
*    name: a shell that bursts into shards, a bullet that sheds sparks every
*    0.2 s, a pattern that alternates two bullets.
*
*    The part still decides the damage (Damage x the bullet's Damage
*    Multiplier) and its range (unless the bullet has its own). Flight rules
*    are in BulletRuntime.cs, shared by the game (MechProjectile) and the
*    Data Asset window's preview (BulletPreview.cs).
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    /// <summary>How a volley's bullets are laid out.</summary>
    public enum VolleyLayout
    {
        Spread,   // fanned across Spread degrees, centred on the aim
        Ring,     // all the way round
        Line,     // side by side, Spacing apart, all flying the same way
        Random    // random directions inside a Spread-degree cone
    }

    /// <summary>Where a volley points.</summary>
    public enum BulletAim
    {
        AtTarget,   // at the shooter's target (or straight ahead without one)
        Forward     // where the shooter (or the parent bullet) faces
    }

    /// <summary>When an event happens.</summary>
    public enum BulletTrigger
    {
        OnFire,     // as the bullet leaves
        OnHit,      // when it hits a target (or a wall)
        OnExpire,   // when it ends without hitting (lifetime / range over, caught)
        Every       // every Seconds while it flies
    }

    /// <summary>What an event does.</summary>
    public enum BulletAction
    {
        PlaySound,
        SpawnEffect,
        Splash,       // the weapon's splash (its Splash Damage within its Splash Radius) here
        FireChild     // fires a volley of a child bullet from here
    }

    /// <summary>One step of a firing pattern.</summary>
    public enum PatternStepKind
    {
        Fire,          // a volley of this bullet
        FireChild,     // a volley of a child bullet
        Wait,          // waits Seconds
        Turn,          // turns the aim by Degrees (over Seconds if set)
        AimAtTarget,   // aims at the target again (and resets turns)
        AimForward,    // aims where the shooter faces
        AimRandom,     // aims at random within +/- Degrees of forward
        Repeat,        // the steps up to its End Repeat run Times times (0 = until Max Seconds)
        EndRepeat,
        PlaySound
    }

    [Serializable, Inline]
    public class BulletEvent
    {
        public BulletTrigger When;
        [ShowIf("When", BulletTrigger.Every)] [Min(0.02f)] [Tooltip("Seconds between")] public float Seconds = 0.5f;
        public BulletAction Do;
        [ShowIf("Do", BulletAction.PlaySound)] public AudioClip Sound;
        [ShowIf("Do", BulletAction.SpawnEffect)] public Prefab Effect;
        [ShowIf("Do", BulletAction.FireChild)] [PickFrom("Children")] public string Child = "";
    }

    [Serializable, Inline]
    public class PatternStep
    {
        public PatternStepKind Do;
        [ShowIf("Do", PatternStepKind.FireChild)] [PickFrom("Children")] public string Child = "";
        [ShowIf("Do", PatternStepKind.Wait)] [Min(0f)] [Tooltip("Seconds")] public float Seconds = 0.1f;
        [ShowIf("Do", PatternStepKind.Turn, PatternStepKind.AimRandom)] [Tooltip("Degrees about up; negative = the other way")] public float Degrees = 15f;
        [ShowIf("Do", PatternStepKind.Turn)] [Min(0f)] [Tooltip("Over this many seconds (0 = at once); the pattern goes on meanwhile")] public float OverSeconds;
        [ShowIf("Do", PatternStepKind.Repeat)] [Min(0)] [Tooltip("Times (0 = until Max Seconds)")] public int Times = 3;
        [ShowIf("Do", PatternStepKind.Repeat)] [Tooltip("Once per round the attack used instead (a salvo: as many as were loaded)")] public bool TimesFromAmmo;
        [ShowIf("Do", PatternStepKind.PlaySound)] public AudioClip Sound;
    }

    /// <summary>One bullet's settings: the main bullet of a Bullet asset, or one of its children.</summary>
    [Serializable, SectionTabs]
    public class BulletSpec
    {
        [Header("Look")]
        [Tooltip("What it looks like in the game (empty = the weapon's own projectile)")] public Prefab Visual;
        [Tooltip("What it looks like in the preview (empty = a ball of Size and Tint)")] public Model PreviewModel;
        [Min(0.01f)] [Tooltip("Hit radius, metres")] public float Size = 0.2f;
        public Color Tint = new Color(1f, 0.55f, 0.15f, 1f);
        [Tooltip("Degrees per second the visual spins")] public float Spin;

        [Header("Flight")]
        [Min(0f)] [Tooltip("Metres per second")] public float Speed = 25f;
        [Min(0.05f)] [Tooltip("Seconds before it ends by itself")] public float Lifetime = 3f;
        [Min(0f)] [Tooltip("Metres before it ends (0 = the weapon's range)")] public float Range;
        [Tooltip("Metres per second squared pulling it down (0 = flies straight)")] public float Gravity;
        [Tooltip("Lobs it in an arc that lands right on the aim point (a mortar): Speed is its speed across the ground, Gravity pulls it (25 if 0); it bursts where it lands")] public bool LobToTarget;

        [Header("Volley")]
        [Stepper(1, 5)] [Min(1)] [Tooltip("Bullets per volley")] public int Count = 1;
        public VolleyLayout Layout = VolleyLayout.Spread;
        [ShowIf("Layout", VolleyLayout.Spread, VolleyLayout.Random)] [Min(0f)] [Tooltip("Degrees from the first bullet to the last")] public float Spread = 30f;
        [ShowIf("Layout", VolleyLayout.Ring)] [Min(0f)] [Tooltip("Bullets start this far out")] public float RingRadius;
        [ShowIf("Layout", VolleyLayout.Line)] [Min(0f)] [Tooltip("Metres between bullets")] public float Spacing = 0.6f;
        public BulletAim Aim = BulletAim.AtTarget;
        [Tooltip("Tilts every bullet up by this many degrees as it leaves (rockets launched skyward, then homing)")] public float UpAngle;
        [Tooltip("Each next bullet of the volley is this many m/s faster")] public float SpeedStep;
        [Min(0f)] [Tooltip("Random degrees added to each bullet (+/-)")] public float AngleJitter;
        [Min(0f)] [Tooltip("Random m/s added to each bullet (+/-)")] public float SpeedJitter;

        [Header("Damage")]
        [Min(0f)] [Tooltip("x the weapon's Damage")] public float DamageMultiplier = 1f;
        [Tooltip("Flies through targets instead of stopping at the first")] public bool Piercing;
        [ShowIf("Piercing")] [Min(0f)] [Tooltip("Hits the same target again after this many seconds (0 = once)")] public float RehitSeconds;

        [Section("Movement")]
        [Tooltip("Speed, turning and size that change over the bullet's life")] public bool UseMovement;
        [Tooltip("x Speed over its life (Reverse = out, stop, back)")] public Curve SpeedOverLife = Curve.Constant(1f);
        [Tooltip("Degrees per second it turns (x the curve below)")] public float TurnSpeed;
        public Curve TurnOverLife = Curve.Constant(1f);
        [Tooltip("x Size over its life")] public Curve SizeOverLife = Curve.Constant(1f);
        [Tooltip("When its speed goes below zero it flies back to whoever fired it and ends there (a boomerang)")] public bool ReturnToShooter;

        [Section("Homing")]
        [Tooltip("Turns toward the target")] public bool UseHoming;
        [Min(0f)] [Tooltip("At spawn: 0 = as fired, 1 = facing the target (0 to 1)")] public float FaceTargetAtSpawn;
        [Min(0f)] [Tooltip("Degrees per second it turns toward the target")] public float HomingSpeed = 120f;
        [Min(0f)] [Tooltip("Seconds before it starts homing")] public float HomingDelay;
        [Tooltip("x Homing Speed over its life")] public Curve HomingOverLife = Curve.Constant(1f);

        [Section("Events")]
        [Tooltip("Sounds, effects, splashes and child bullets on fire / hit / end / every few seconds")] public bool UseEvents;
        public BulletEvent[] Events;

        [Section("Pattern")]
        [Tooltip("How the weapon fires it over time (main bullet only); off = one volley")] public bool UsePattern;
        public PatternStep[] Steps;
        [Min(0.1f)] [Tooltip("A pattern still running after this many seconds stops")] public float MaxSeconds = 6f;
    }

    /// <summary>A child bullet: a name (how events and pattern steps pick it) and its settings.</summary>
    [Serializable]
    public class ChildBullet
    {
        [Tooltip("How events (Fire Child) and pattern steps pick this bullet")] public string Name = "";
        [Flatten] public BulletSpec Bullet = new BulletSpec();
    }

    public sealed class Bullet : ScriptableObject
    {
        /// <summary>What a weapon without a Bullet fires: one plain bullet (BulletSpec's defaults).</summary>
        public static readonly Bullet Default = new Bullet();

        [Flatten] public BulletSpec Main = new BulletSpec();

        [Header("Children")]
        [Tooltip("More bullets in this asset, fired by events (Fire Child) and pattern steps")] public ChildBullet[] Children;

        /// <summary>The settings of the child called `name` (case-insensitive), or null.</summary>
        public BulletSpec Child(string name)
        {
            if (string.IsNullOrEmpty(name) || Children == null) return null;
            foreach (ChildBullet child in Children)
                if (child != null && child.Bullet != null && string.Equals(child.Name, name, StringComparison.OrdinalIgnoreCase)) return child.Bullet;
            return null;
        }

        /// <summary>
        /// How many bullets one attack fires (its pattern run through, or one volley), counting only
        /// the main firing (not children fired by events). rounds: the ammo the attack uses, for a
        /// Repeat with Times From Ammo. For the swap card ("25 x 6").
        /// </summary>
        public int BulletsPerAttack(int rounds)
        {
            if (Main == null) return 0;
            var run = new FiringRun(this, Main, 1, rounds);
            var spawns = new System.Collections.Generic.List<BulletSpawn>();
            const float dt = 1f / 30f;
            for (int i = 0; i < 2000 && !run.Finished; i++) run.Update(dt, Vector3.Zero, new Vector3(0f, 0f, 1f), null, spawns);
            return spawns.Count;
        }

        // The Data Asset window's live preview (BulletPreview.cs).
        [NonSerialized] BulletPreview preview;
        public void DrawPreview(float deltaTime) { (preview ?? (preview = new BulletPreview(this))).Tick(deltaTime); }
    }
}
