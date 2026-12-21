/*************************************************************************
* \file:         BulletPreview.cs
* \brief         The live preview of a Bullet asset in the Editor's Data
*                Asset window (drawn with Crucible.Preview).
*
* \details
*    Double-click a Bullet asset: the shooter (the player) stands on a grid
*    facing an enemy and fires the bullet on a loop - one volley, or its
*    Pattern. The bullets fly by the game's own rules (BulletRuntime.cs),
*    trailing their path; hits flash on the enemy, Splash events show their
*    radius, Fire Child events spawn the children, a boomerang comes back.
*    Edits show at once, before saving.
*
*    How the stage looks is a data asset too, Data/Bullets/Preview Stage.asset
*    (BulletPreviewStage, optional): the two figures' models (part by part,
*    with an offset, scale and turn), the distance, a strafing enemy, or the
*    enemy firing at the player. Without models they are simple stand-ins.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    /// <summary>One model of a preview figure (a mech is legs + torso + head).</summary>
    [Serializable]
    public class PreviewPart
    {
        public string Note = "";
        public Model Model;
        [Tooltip("Metres from the figure's feet (x right, y up, z forward)")] public Vector3 Offset;
        [Min(0.01f)] public float Scale = 1f;
        [Tooltip("Extra turn in degrees (a model authored facing another way)")] public float Yaw;
    }

    public sealed class BulletPreviewStage : ScriptableObject
    {
        [Header("Figures")]
        [Tooltip("The player's mech, part by part; empty = a stand-in")] public PreviewPart[] Shooter;
        [Tooltip("The enemy; empty = a stand-in")] public PreviewPart[] Target;
        [Header("Stage")]
        [Min(2f)] [Tooltip("Metres apart")] public float TargetDistance = 16f;
        [Tooltip("Where shots leave the shooter, metres up")] public float MuzzleHeight = 1.6f;
        [Tooltip("Where shots aim on the target, metres up")] public float TargetHeight = 1.2f;
        [Min(0.1f)] [Tooltip("How close counts as a hit")] public float TargetRadius = 0.9f;
        [Tooltip("Swap: the enemy fires at the player")] public bool EnemyShoots;
        public bool Trails = true;
        [Min(0f)] [Tooltip("Seconds between one run and the next")] public float LoopPause = 0.8f;

        const string Path = "Data/Bullets/Preview Stage.asset";

        /// <summary>The stage asset, or the defaults if there is none.</summary>
        public static BulletPreviewStage Current
        {
            get
            {
                if (loaded == null || loadedAt != Generation)
                {
                    loadedAt = Generation;
                    loaded = Load<BulletPreviewStage>(Path) ?? new BulletPreviewStage();
                }
                return loaded;
            }
        }
        static BulletPreviewStage loaded;
        static int loadedAt = -1;

        // Its own preview: the stage with a demo spread, to line the models up.
        [NonSerialized] BulletPreview preview;
        public void DrawPreview(float deltaTime) { (preview ?? (preview = new BulletPreview(this))).Tick(deltaTime); }
    }

    /// <summary>One running preview of a Bullet asset.</summary>
    public sealed class BulletPreview
    {
        sealed class Live
        {
            public BulletFlight Flight;
            public int Generation;
            public readonly List<Vector3> Trail = new List<Vector3>();
            public float SinceTrail;
            public float[] EveryTimers;
            public float LastHit = -1e9f;
            public bool HitOnce;
        }

        sealed class Mark { public Vector3 At; public float Age, Life, Radius, Grow; public Color Colour; }

        const int MaxBullets = 1500;
        const int MaxGenerations = 4;
        const int TrailPoints = 28;
        const float TrailEvery = 0.03f;

        readonly Bullet asset;
        readonly BulletPreviewStage stageOverride;   // previewing the stage asset itself
        readonly List<Live> live = new List<Live>();
        readonly List<Mark> marks = new List<Mark>();
        readonly List<BulletSpawn> spawns = new List<BulletSpawn>();
        readonly Random random = new Random(12345);
        FiringRun run;
        float time, runAge, pauseLeft;
        // How the target moves: the preview settings column (Target Motion, Speed, Width, Reset Target Position).
        readonly PreviewMotion motion = new PreviewMotion("Target", PreviewMotionKind.StrafeSideToSide, 3f);
        int runs;

        public BulletPreview(Bullet asset) { this.asset = asset; }

        /// <summary>How the target moves (for tests).</summary>
        public PreviewMotion Motion { get { return motion; } }
        public BulletPreview(BulletPreviewStage stage) { stageOverride = stage; asset = Demo; }

        BulletPreviewStage Stage { get { return stageOverride ?? BulletPreviewStage.Current; } }

        // A demo bullet for the stage's own preview.
        static Bullet demo;
        static Bullet Demo
        {
            get
            {
                if (demo == null)
                    demo = new Bullet { Main = new BulletSpec { Speed = 18f, Size = 0.18f, Lifetime = 2.5f, Count = 5, Spread = 30f, Tint = new Color(1f, .8f, .2f, 1f) } };
                return demo;
            }
        }

        public void Tick(float dt)
        {
            BulletPreviewStage stage = Stage;
            time += dt;

            // The player at the origin facing +z, the enemy down range. Whoever is shot at moves (the
            // settings column); the shooter stays put.
            float distance = Math.Max(2f, stage.TargetDistance);
            Vector3 playerHome = Vector3.Zero, enemyHome = new Vector3(0f, 0f, distance);
            Vector3 shooterAt = stage.EnemyShoots ? enemyHome : playerHome;
            Vector3 targetAt = motion.Update(dt, stage.EnemyShoots ? playerHome : enemyHome, shooterAt, 2f, distance * 2f, 5f);
            Vector3 player = stage.EnemyShoots ? targetAt : playerHome;
            Vector3 enemy = stage.EnemyShoots ? enemyHome : targetAt;
            Vector3 forward = Flat(targetAt - shooterAt);
            Vector3 muzzle = shooterAt + Vector3.Up * stage.MuzzleHeight + forward * 0.8f;
            Vector3 aimPoint = targetAt + Vector3.Up * stage.TargetHeight;

            Fire(dt, muzzle, forward, aimPoint, stage);
            Fly(dt, aimPoint, muzzle, stage);

            // ---- draw
            Vector3 middle = (playerHome + enemyHome) * 0.5f;   // the camera stays put while the target moves
            Preview.Focus(middle + Vector3.Up * 2f, Math.Max(6f, stage.TargetDistance * 0.65f + 3f));
            DrawGrid(middle, stage.TargetDistance);
            DrawFigure(stage.Shooter, player, Flat(enemy - player), new Color(.3f, .55f, 1f, 1f));
            DrawFigure(stage.Target, enemy, Flat(player - enemy), new Color(1f, .3f, .3f, 1f));
            Preview.Sphere(muzzle, 0.08f, new Color(1f, 1f, 1f, 1f));
            foreach (Live b in live) DrawBullet(b, stage.Trails);
            for (int i = marks.Count - 1; i >= 0; i--)
            {
                Mark m = marks[i];
                m.Age += dt;
                if (m.Age > m.Life) { marks.RemoveAt(i); continue; }
                Preview.Sphere(m.At, m.Radius + m.Age * m.Grow, m.Colour);
            }
        }

        // Starts a firing run when the last one is over (and its bullets are gone, or a second has passed).
        void Fire(float dt, Vector3 muzzle, Vector3 forward, Vector3 aimPoint, BulletPreviewStage stage)
        {
            spawns.Clear();
            if (asset == null || asset.Main == null) return;
            if (pauseLeft > 0f) { pauseLeft -= dt; return; }
            if (run == null) { run = new FiringRun(asset, asset.Main, ++runs); runAge = 0f; }
            runAge += dt;
            run.Update(dt, muzzle, forward, aimPoint, spawns);
            foreach (BulletSpawn s in spawns) Start(s, 0, aimPoint);
            if (run.Finished && (live.Count == 0 || runAge > 1.2f)) { run = null; pauseLeft = stage.LoopPause; }
        }

        void Start(BulletSpawn s, int generation, Vector3 aimPoint)
        {
            if (s.Spec == null || live.Count >= MaxBullets) return;
            var b = new Live { Flight = new BulletFlight(s.Asset, s.Spec, s.Position, s.Direction, s.Speed, 0f, aimPoint), Generation = generation };
            b.Trail.Add(s.Position);
            BulletEvent[] events = s.Spec.UseEvents ? s.Spec.Events : null;
            if (events != null) b.EveryTimers = new float[events.Length];
            live.Add(b);
            Trigger(b, BulletTrigger.OnFire, aimPoint);
        }

        void Fly(float dt, Vector3 aimPoint, Vector3 muzzle, BulletPreviewStage stage)
        {
            for (int i = live.Count - 1; i >= 0; i--)
            {
                Live b = live[i];
                BulletFlight f = b.Flight;
                bool alive = f.Step(dt, aimPoint, muzzle);
                b.SinceTrail += dt;
                if (b.SinceTrail >= TrailEvery)
                {
                    b.SinceTrail = 0f;
                    b.Trail.Add(f.Position);
                    if (b.Trail.Count > TrailPoints) b.Trail.RemoveAt(0);
                }
                // Every-N-seconds events.
                if (alive && b.EveryTimers != null)
                    for (int e = 0; e < b.EveryTimers.Length; e++)
                    {
                        BulletEvent ev = f.Spec.Events[e];
                        if (ev == null || ev.When != BulletTrigger.Every) continue;
                        b.EveryTimers[e] += dt;
                        if (b.EveryTimers[e] >= Math.Max(0.02f, ev.Seconds)) { b.EveryTimers[e] = 0f; Do(b, ev, aimPoint); }
                    }
                // Hitting the target.
                bool ended = !alive;
                bool inReach = (f.Position - aimPoint).Length <= stage.TargetRadius + f.CurrentSize;
                if (alive && inReach)
                {
                    bool fresh = !b.HitOnce || (f.Spec.Piercing && f.Spec.RehitSeconds > 0f && time - b.LastHit >= f.Spec.RehitSeconds);
                    if (fresh)
                    {
                        b.HitOnce = true;
                        b.LastHit = time;
                        marks.Add(new Mark { At = f.Position, Life = 0.25f, Radius = 0.25f, Grow = 2.5f, Colour = f.Spec.Tint });
                        Trigger(b, BulletTrigger.OnHit, aimPoint);
                        if (!f.Spec.Piercing) { live.RemoveAt(i); continue; }
                    }
                }
                if (f.Position.Y < -2f) ended = true;
                if (!ended) continue;
                Trigger(b, BulletTrigger.OnExpire, aimPoint);
                live.RemoveAt(i);
            }
        }

        void Trigger(Live b, BulletTrigger when, Vector3 aimPoint)
        {
            BulletSpec spec = b.Flight.Spec;
            if (!spec.UseEvents || spec.Events == null) return;
            foreach (BulletEvent ev in spec.Events)
                if (ev != null && ev.When == when) Do(b, ev, aimPoint);
        }

        void Do(Live b, BulletEvent ev, Vector3 aimPoint)
        {
            BulletFlight f = b.Flight;
            switch (ev.Do)
            {
                case BulletAction.SpawnEffect:
                    marks.Add(new Mark { At = f.Position, Life = 0.3f, Radius = 0.3f, Grow = 1.5f, Colour = new Color(1f, 1f, 1f, 1f) });
                    break;
                case BulletAction.Splash:
                    // The weapon's splash radius isn't known here (the part decides it): a 3 m ring stands in.
                    marks.Add(new Mark { At = f.Position, Life = 0.35f, Radius = 3f, Grow = 0f,
                                         Colour = new Color(f.Spec.Tint.R * .5f, f.Spec.Tint.G * .5f, f.Spec.Tint.B * .5f, 1f) });
                    break;
                case BulletAction.FireChild:
                    if (b.Generation + 1 >= MaxGenerations || f.Asset == null) break;
                    BulletSpec child = f.Asset.Child(ev.Child);
                    if (child == null) break;
                    var children = new List<BulletSpawn>();
                    Volley.Emit(f.Asset, child, f.Position, Volley.AimOf(child, f.Position, f.Direction, aimPoint), random, children);
                    foreach (BulletSpawn s in children) Start(s, b.Generation + 1, aimPoint);
                    break;
            }
        }

        void DrawBullet(Live b, bool trails)
        {
            BulletFlight f = b.Flight;
            BulletSpec spec = f.Spec;
            if (spec.PreviewModel != null)
            {
                Vector3 d = f.Direction;
                float yaw = (float)(Math.Atan2(d.X, d.Z) * 180.0 / Math.PI);
                Preview.Model(spec.PreviewModel, f.Position, yaw, Math.Max(0.01f, f.CurrentSize * 2f));
            }
            else Preview.Sphere(f.Position, Math.Max(0.03f, f.CurrentSize), spec.Tint);
            if (!trails) return;
            Color faded = new Color(spec.Tint.R * .6f, spec.Tint.G * .6f, spec.Tint.B * .6f, 1f);
            for (int i = 1; i < b.Trail.Count; i++) Preview.Line(b.Trail[i - 1], b.Trail[i], faded);
            if (b.Trail.Count > 0) Preview.Line(b.Trail[b.Trail.Count - 1], f.Position, faded);
        }

        internal static void DrawGrid(Vector3 middle, float distance)
        {
            float half = Math.Max(12f, distance * 0.75f + 6f);
            var colour = new Color(.32f, .34f, .38f, 1f);
            float cx = (float)Math.Round(middle.X), cz = (float)Math.Round(middle.Z);
            for (float x = -half; x <= half + 0.01f; x += 2f)
                Preview.Line(new Vector3(cx + x, 0f, cz - half), new Vector3(cx + x, 0f, cz + half), colour);
            for (float z = -half; z <= half + 0.01f; z += 2f)
                Preview.Line(new Vector3(cx - half, 0f, cz + z), new Vector3(cx + half, 0f, cz + z), colour);
        }

        // The figure's models, or a stand-in: a body, a head and a nose showing which way it faces.
        internal static void DrawFigure(PreviewPart[] parts, Vector3 feet, Vector3 facing, Color colour)
        {
            float yaw = (float)(Math.Atan2(facing.X, facing.Z) * 180.0 / Math.PI);
            bool drawn = false;
            if (parts != null)
                foreach (PreviewPart part in parts)
                {
                    if (part == null || part.Model == null) continue;
                    Vector3 right = Volley.Right(facing);
                    Vector3 at = feet + right * part.Offset.X + Vector3.Up * part.Offset.Y + facing * part.Offset.Z;
                    Preview.Model(part.Model, at, yaw + part.Yaw, part.Scale);
                    drawn = true;
                }
            if (drawn) return;
            Preview.Sphere(feet + Vector3.Up * 0.6f, 0.55f, colour);
            Preview.Sphere(feet + Vector3.Up * 1.35f, 0.5f, colour);
            Preview.Sphere(feet + Vector3.Up * 2.0f, 0.32f, new Color(colour.R * .8f + .2f, colour.G * .8f + .2f, colour.B * .8f + .2f, 1f));
            Preview.Sphere(feet + Vector3.Up * 1.5f + facing * 0.55f, 0.16f, new Color(1f, 1f, 1f, 1f));
        }

        static Vector3 Flat(Vector3 v)
        {
            var flat = new Vector3(v.X, 0f, v.Z);
            return flat.Length > 1e-4f ? flat.Normalized : new Vector3(0f, 0f, 1f);
        }
    }
}
