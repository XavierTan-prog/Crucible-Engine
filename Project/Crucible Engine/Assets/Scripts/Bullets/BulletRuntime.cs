/*************************************************************************
* \file:         BulletRuntime.cs
* \brief         The rules of a Bullet asset (Bullet.cs), as plain C# with no
*                entities, so the game (MechProjectile, BulletVolleys) and the
*                Data Asset window's preview (BulletPreview) fly bullets the
*                same way:
*                  Volley       - where one volley's bullets start and aim
*                  BulletFlight - one bullet in flight (curves, homing,
*                                 gravity, return to the shooter)
*                  FiringRun    - a bullet's firing pattern, step by step
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    /// <summary>A bullet about to start: which settings, where, which way, how fast.</summary>
    public struct BulletSpawn
    {
        public Bullet Asset;
        public BulletSpec Spec;
        public Vector3 Position;
        public Vector3 Direction;
        public float Speed;
    }

    public static class Volley
    {
        static float Jitter(Random random, float halfWidth) { return halfWidth == 0f ? 0f : (float)(random.NextDouble() * 2.0 - 1.0) * halfWidth; }

        static Vector3 Tilt(Vector3 direction, float degrees)
        {
            if (degrees == 0f) return direction;
            double r = degrees * Math.PI / 180.0;
            return (direction * (float)Math.Cos(r) + Vector3.Up * (float)Math.Sin(r)).Normalized;
        }

        public static Vector3 Right(Vector3 forward)
        {
            Vector3 right = Vector3.Cross(Vector3.Up, forward);
            return right.Length > 1e-4f ? right.Normalized : new Vector3(1f, 0f, 0f);
        }

        /// <summary>Adds one volley of `spec` (a bullet of `asset`), fired from origin along aim, to `into`.</summary>
        public static void Emit(Bullet asset, BulletSpec spec, Vector3 origin, Vector3 aim, Random random, List<BulletSpawn> into)
        {
            if (spec == null) return;
            Vector3 forward = aim.Length > 1e-4f ? aim.Normalized : new Vector3(0f, 0f, 1f);
            Vector3 right = Right(forward);
            int count = Math.Max(1, spec.Count);
            for (int i = 0; i < count; i++)
            {
                float yaw = 0f, pitch = 0f;
                Vector3 at = origin;
                switch (spec.Layout)
                {
                    case VolleyLayout.Spread:
                        yaw = count > 1 ? -spec.Spread * 0.5f + spec.Spread * i / (count - 1) : 0f;
                        break;
                    case VolleyLayout.Ring:
                        yaw = 360f * i / count;
                        break;
                    case VolleyLayout.Line:
                        at = origin + right * ((i - (count - 1) * 0.5f) * spec.Spacing);
                        break;
                    case VolleyLayout.Random:
                        yaw = Jitter(random, spec.Spread * 0.5f);
                        pitch = Jitter(random, spec.Spread * 0.5f);
                        break;
                }
                yaw += Jitter(random, spec.AngleJitter);
                pitch += spec.UpAngle;
                Vector3 dir = Tilt(Quaternion.AngleAxis(yaw, Vector3.Up) * forward, pitch);
                if (spec.Layout == VolleyLayout.Ring && spec.RingRadius > 0f) at += dir * spec.RingRadius;
                float speed = spec.Speed + i * spec.SpeedStep + Jitter(random, spec.SpeedJitter);
                into.Add(new BulletSpawn { Asset = asset, Spec = spec, Position = at, Direction = dir, Speed = speed });
            }
        }

        /// <summary>Which way a volley of `spec` points: at the target, or along forward.</summary>
        public static Vector3 AimOf(BulletSpec spec, Vector3 origin, Vector3 forward, Vector3? target)
        {
            if (spec != null && spec.Aim == BulletAim.AtTarget && target.HasValue && (target.Value - origin).Length > 1e-3f)
                return (target.Value - origin).Normalized;
            return forward;
        }
    }

    /// <summary>One bullet in flight. Step moves it; false once it has ended.</summary>
    public sealed class BulletFlight
    {
        public readonly Bullet Asset;
        public readonly BulletSpec Spec;
        public readonly Vector3 Start;
        public Vector3 Position;          // where it is now
        public Vector3 Direction;         // which way it faces (unit); it moves backward while its speed is below zero
        public readonly float BaseSpeed;
        public float CurrentSpeed;        // this frame's (negative = flying back)
        public float CurrentSize;
        public float Age;                 // seconds in flight
        public float Travelled;           // metres flown
        public float MaxRange;            // metres flown before it ends; 0 = none (the last step stops exactly there)
        public bool Caught;               // ended back at its shooter (ReturnToShooter)
        public bool Landed;               // a lob that reached its landing point (LobToTarget)
        float fall;                       // m/s downward from gravity
        Vector3 lobVelocity;              // LobToTarget: the arc's velocity
        float lobTime;                    // ... and when it lands (0 = not a lob)
        const float DefaultLobGravity = 25f;

        public BulletFlight(Bullet asset, BulletSpec spec, Vector3 position, Vector3 direction, float speed, float weaponRange, Vector3? target)
        {
            Asset = asset;
            Spec = spec;
            Position = Start = position;
            Direction = direction.Length > 1e-4f ? direction.Normalized : new Vector3(0f, 0f, 1f);
            BaseSpeed = Math.Max(0f, speed);
            CurrentSpeed = BaseSpeed;
            CurrentSize = spec.Size;
            MaxRange = spec.Range > 0f ? spec.Range : Math.Max(0f, weaponRange);
            // A lob: the velocity that lands on the aim point (no farther than the range across the
            // ground) - Speed across the ground, at least 0.55 s in the air, as the classic mortar.
            if (spec.LobToTarget)
            {
                Vector3 aim = target ?? position + Direction * Math.Max(1f, MaxRange > 0f ? MaxRange : 10f);
                Vector3 offset = aim - position;
                var flat = new Vector3(offset.X, 0f, offset.Z);
                if (MaxRange > 0f && flat.Length > MaxRange) flat = flat.Normalized * MaxRange;
                float gravity = spec.Gravity > 0f ? spec.Gravity : DefaultLobGravity;
                lobTime = Math.Max(0.55f, flat.Length / Math.Max(0.1f, BaseSpeed));
                lobVelocity = (flat + Vector3.Up * offset.Y) * (1f / lobTime) + Vector3.Up * (0.5f * gravity * lobTime);
                Direction = lobVelocity.Normalized;
                return;
            }
            // Homing: turn part of the way toward the target as it spawns.
            if (spec.UseHoming && spec.FaceTargetAtSpawn > 0f && target.HasValue)
            {
                Vector3 to = target.Value - position;
                if (to.Length > 1e-3f) Direction = Slerp(Direction, to.Normalized, Math.Min(1f, spec.FaceTargetAtSpawn));
            }
        }

        /// <summary>Moves dt seconds. target: what it homes on; home: its shooter (for ReturnToShooter).</summary>
        public bool Step(float dt, Vector3? target, Vector3? home)
        {
            BulletSpec s = Spec;
            Age += dt;
            if (lobTime > 0f)
            {
                // The arc: straight maths, landing exactly at lobTime.
                float t = Math.Min(dt, lobTime - (Age - dt));
                float gravity = s.Gravity > 0f ? s.Gravity : DefaultLobGravity;
                Vector3 move = lobVelocity * t - Vector3.Up * (0.5f * gravity * t * t);
                lobVelocity = lobVelocity - Vector3.Up * (gravity * t);
                Position = Position + move;
                Travelled += move.Length;
                if (lobVelocity.Length > 1e-4f) Direction = lobVelocity.Normalized;
                CurrentSpeed = lobVelocity.Length;
                if (Age >= lobTime) { Landed = true; return false; }
                return true;
            }
            if (Age >= s.Lifetime) return false;
            bool moving = s.UseMovement;
            float speedFactor = moving && s.SpeedOverLife != null ? s.SpeedOverLife.Evaluate(Age, s.Lifetime) : 1f;
            CurrentSpeed = BaseSpeed * speedFactor;
            CurrentSize = s.Size * (moving && s.SizeOverLife != null ? Math.Max(0f, s.SizeOverLife.Evaluate(Age, s.Lifetime)) : 1f);

            // Turning over its life.
            if (moving && s.TurnSpeed != 0f)
            {
                float turn = s.TurnSpeed * (s.TurnOverLife != null ? s.TurnOverLife.Evaluate(Age, s.Lifetime) : 1f);
                Direction = (Quaternion.AngleAxis(turn * dt, Vector3.Up) * Direction).Normalized;
            }

            bool returning = moving && s.ReturnToShooter && CurrentSpeed < 0f && home.HasValue;
            if (returning)
            {
                // Back to the shooter: face away from it, so flying backward closes on it.
                Vector3 back = home.Value - Position;
                if (back.Length < Math.Max(1.2f, CurrentSize)) { Caught = true; return false; }
                Direction = (back * -1f).Normalized;
            }
            else if (s.UseHoming && target.HasValue && Age >= s.HomingDelay)
            {
                float rate = s.HomingSpeed * (s.HomingOverLife != null ? s.HomingOverLife.Evaluate(Age, s.Lifetime) : 1f);
                Vector3 to = target.Value - Position;
                if (to.Length > 1e-3f && rate > 0f)
                {
                    // A bullet flying backward homes with its back: it turns its facing away from the target.
                    Vector3 want = CurrentSpeed < 0f ? to.Normalized * -1f : to.Normalized;
                    Direction = RotateTowards(Direction, want, rate * dt);
                }
            }

            Vector3 step = Direction * (CurrentSpeed * dt);
            if (s.Gravity != 0f)
            {
                fall += s.Gravity * dt;
                step = step - Vector3.Up * (fall * dt);
            }
            bool ranged = !(moving && s.ReturnToShooter) && MaxRange > 0f;
            float length = step.Length;
            if (ranged && Travelled + length >= MaxRange)
            {
                // The last step stops exactly at the range, like the classic projectile.
                float left = Math.Max(0f, MaxRange - Travelled);
                if (length > 1e-6f) step = step * (left / length);
                Position = Position + step;
                Travelled = MaxRange;
                return false;
            }
            Position = Position + step;
            Travelled += length;
            return true;
        }

        static float Angle(Vector3 a, Vector3 b)
        {
            double dot = Math.Max(-1.0, Math.Min(1.0, Vector3.Dot(a, b)));
            return (float)Math.Acos(dot);
        }

        /// <summary>Turns `from` toward `to` (both unit) by at most `degrees`.</summary>
        public static Vector3 RotateTowards(Vector3 from, Vector3 to, float degrees)
        {
            float angle = Angle(from, to);
            if (angle < 1e-5f) return to;
            float limit = degrees * (float)Math.PI / 180f;
            return angle <= limit ? to : Slerp(from, to, limit / angle);
        }

        /// <summary>Between two unit vectors, t of the way (0..1) along the arc.</summary>
        public static Vector3 Slerp(Vector3 from, Vector3 to, float t)
        {
            float angle = Angle(from, to);
            if (angle < 1e-5f) return to;
            if (Math.PI - angle < 1e-3)   // opposite: go round the up axis
                return (Quaternion.AngleAxis(t * 180f, Vector3.Up) * from).Normalized;
            float sin = (float)Math.Sin(angle);
            float a = (float)Math.Sin((1f - t) * angle) / sin, b = (float)Math.Sin(t * angle) / sin;
            return (from * a + to * b).Normalized;
        }
    }

    /// <summary>
    /// Firing a bullet: its Pattern's steps run over time (or, without a pattern, one volley).
    /// Update fires the volleys due this frame into `spawns`; Finished once done.
    /// </summary>
    public sealed class FiringRun
    {
        public readonly Bullet Asset;
        public readonly BulletSpec Spec;
        readonly Random random;
        readonly List<int> loopStart = new List<int>();
        readonly List<int> loopLeft = new List<int>();
        readonly List<float[]> turning = new List<float[]>();   // { degrees per second, seconds left }
        int step;
        float wait, elapsed, yaw;
        Vector3? fixedAim;
        bool started;

        public bool Finished { get; private set; }

        readonly int rounds;   // the ammo the attack used (a Repeat with Times From Ammo)

        public FiringRun(Bullet asset, BulletSpec spec, int seed, int rounds = 1)
        {
            Asset = asset;
            Spec = spec;
            random = new Random(seed);
            this.rounds = Math.Max(1, rounds);
        }

        /// <summary>Runs dt seconds from `origin` (the muzzle) facing `forward`; `target` is the aim point (or null).</summary>
        public void Update(float dt, Vector3 origin, Vector3 forward, Vector3? target, List<BulletSpawn> spawns, List<AudioClip> sounds = null)
        {
            if (Finished || Spec == null) { Finished = true; return; }
            if (!Spec.UsePattern || Spec.Steps == null || Spec.Steps.Length == 0)
            {
                Volley.Emit(Asset, Spec, origin, Volley.AimOf(Spec, origin, forward, target), random, spawns);
                Finished = true;
                return;
            }
            if (!started)
            {
                started = true;
                fixedAim = Spec.Aim == BulletAim.AtTarget ? AimAt(origin, target) : null;
            }
            elapsed += dt;
            for (int i = turning.Count - 1; i >= 0; i--)
            {
                float t = Math.Min(dt, turning[i][1]);
                yaw += turning[i][0] * t;
                turning[i][1] -= dt;
                if (turning[i][1] <= 0f) turning.RemoveAt(i);
            }
            if (elapsed > Spec.MaxSeconds) { Finished = true; return; }
            wait -= dt;
            int guard = 0;
            PatternStep[] steps = Spec.Steps;
            while (wait <= 0f && step < steps.Length && guard++ < 512)
            {
                PatternStep s = steps[step++];
                if (s == null) continue;
                Vector3 aim = Quaternion.AngleAxis(yaw, Vector3.Up) * (fixedAim ?? forward);
                switch (s.Do)
                {
                    case PatternStepKind.Fire:
                        Volley.Emit(Asset, Spec, origin, aim, random, spawns);
                        break;
                    case PatternStepKind.FireChild:
                        Volley.Emit(Asset, Asset != null ? Asset.Child(s.Child) : null, origin, aim, random, spawns);
                        break;
                    case PatternStepKind.Wait:
                        wait += Math.Max(0f, s.Seconds);
                        break;
                    case PatternStepKind.Turn:
                        if (s.OverSeconds > 0f) turning.Add(new[] { s.Degrees / s.OverSeconds, s.OverSeconds });
                        else yaw += s.Degrees;
                        break;
                    case PatternStepKind.AimAtTarget:
                        yaw = 0f;
                        turning.Clear();
                        fixedAim = AimAt(origin, target);
                        break;
                    case PatternStepKind.AimForward:
                        yaw = 0f;
                        turning.Clear();
                        fixedAim = null;
                        break;
                    case PatternStepKind.AimRandom:
                        fixedAim = null;
                        yaw = (float)(random.NextDouble() * 2.0 - 1.0) * s.Degrees;
                        break;
                    case PatternStepKind.Repeat:
                        loopStart.Add(step);
                        loopLeft.Add(s.TimesFromAmmo ? rounds : s.Times <= 0 ? -1 : s.Times);
                        break;
                    case PatternStepKind.EndRepeat:
                        if (loopStart.Count == 0) break;
                        int top = loopStart.Count - 1;
                        if (loopLeft[top] < 0 || --loopLeft[top] > 0) step = loopStart[top];
                        else { loopStart.RemoveAt(top); loopLeft.RemoveAt(top); }
                        break;
                    case PatternStepKind.PlaySound:
                        if (s.Sound != null && sounds != null) sounds.Add(s.Sound);
                        break;
                }
                // A repeat with no wait inside: at most 64 steps a frame (Max Seconds ends it).
                if (s.Do == PatternStepKind.EndRepeat && wait <= 0f && step < steps.Length && guard > 64) break;
            }
            if (step >= steps.Length && wait <= 0f && turning.Count == 0) Finished = true;
        }

        static Vector3? AimAt(Vector3 origin, Vector3? target)
        {
            if (!target.HasValue) return null;
            Vector3 to = target.Value - origin;
            return to.Length > 1e-3f ? to.Normalized : (Vector3?)null;
        }
    }
}
