/*************************************************************************
* \file:         PreviewMotion.cs
* \brief         How the figure being shot at moves in a Data Asset preview:
*                the target in the Bullet preview, the player in the enemy
*                preview. Presets chosen in the preview's settings column
*                (left of the view), with a Reset Position button.
*
* \details
*    Preview only; nothing here is saved in an asset. The settings are the
*    engine's Preview.Choice / Number / Button, kept by label for the Editor
*    session, so a choice stays when you Restart or open another asset:
*      <who> Motion     Stand Still, Strafe Left and Right, Strafe Figure
*                       Eight, Front and Back, Circle Round, Walk Towards,
*                       Back Off, Wander (in and out, swaying)
*      <who> Speed      metres per second
*      <who> Width      metres it moves either way (0 = the preview's own)
*      Reset <who> Position   back to where it started; it waits
*                       ResetDelay seconds, then moves again
*    Picking another motion also resets it.
*
*    To add a motion: a name in Names (the same order as PreviewMotionKind)
*    and its case in Place.
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    public enum PreviewMotionKind { StandStill, StrafeSideToSide, StrafeFigureEight, FrontAndBack, CircleRound, WalkTowards, BackOff, Wander }

    public sealed class PreviewMotion
    {
        static readonly string[] Names =
        {
            "Stand Still", "Strafe Left and Right", "Strafe Figure Eight", "Front and Back",
            "Circle Round", "Walk Towards", "Back Off", "Wander (in and out, swaying)",
        };

        /// <summary>Seconds it stands at its start after a reset before it moves.</summary>
        public const float ResetDelay = 0.8f;

        readonly string who;
        readonly PreviewMotionKind defaultKind;
        readonly float defaultSpeed;
        int kind = -1;
        float clock, wait;

        /// <param name="who">The label: "Target" in the Bullet preview, "Player" in the enemy preview.</param>
        public PreviewMotion(string who, PreviewMotionKind defaultKind, float defaultSpeed)
        {
            this.who = who;
            this.defaultKind = defaultKind;
            this.defaultSpeed = defaultSpeed;
        }

        public PreviewMotionKind Kind { get { return (PreviewMotionKind)Math.Max(0, kind); } }
        /// <summary>Resets so far (Reset Position, or another motion picked).</summary>
        public int Resets { get; private set; }
        /// <summary>Still waiting after a reset.</summary>
        public bool Waiting { get { return wait > 0f; } }

        /// <summary>Back to the start; it waits ResetDelay seconds, then moves again.</summary>
        public void Reset()
        {
            clock = 0f;
            wait = ResetDelay;
            Resets++;
        }

        /// <summary>
        /// Reads the settings and returns where it stands this frame (on the ground).
        /// home: where it starts; shooter: who is firing at it; near / far: how close and how far it may
        /// go from the shooter; autoWidth: the width used while the Width setting is 0.
        /// </summary>
        public Vector3 Update(float dt, Vector3 home, Vector3 shooter, float near, float far, float autoWidth)
        {
            int picked = Preview.Choice(who + " Motion", (int)defaultKind, Names, "How the " + who.ToLowerInvariant() + " moves (preview only)");
            float speed = Preview.Number(who + " Speed", defaultSpeed, 0f, 100f, "Metres per second");
            float width = Preview.Number(who + " Width", 0f, 0f, 200f, "Metres it moves either way (0 = automatic)");
            bool reset = Preview.Button("Reset " + who + " Position", "Back to the start; it waits " + ResetDelay + " s, then moves again");

            if (picked != kind) { kind = picked; Reset(); }
            else if (reset) Reset();

            if (wait > 0f) wait = Math.Max(0f, wait - dt);
            else clock += dt;
            return Place(Kind, clock, home, shooter, near, Math.Max(near + 0.5f, far), Math.Max(0f, speed), width > 0f ? width : Math.Max(0.5f, autoWidth));
        }

        /// <summary>Where a motion puts it `t` seconds after it started moving.</summary>
        public static Vector3 Place(PreviewMotionKind kind, float t, Vector3 home, Vector3 shooter, float near, float far, float speed, float width)
        {
            Vector3 offset = new Vector3(shooter.X - home.X, 0f, shooter.Z - home.Z);
            float distance = offset.Length;
            Vector3 toward = distance > 1e-3f ? offset * (1f / distance) : new Vector3(0f, 0f, -1f);
            Vector3 side = Volley.Right(toward);
            float w = Math.Max(0.1f, width);
            float phase = t * speed / w;   // about `speed` metres a second along the path
            switch (kind)
            {
                case PreviewMotionKind.StrafeSideToSide:
                    return home + side * (w * (float)Math.Sin(phase));
                case PreviewMotionKind.StrafeFigureEight:
                    return home + side * (w * (float)Math.Sin(phase)) + toward * (w * 0.5f * (float)Math.Sin(2.0 * phase));
                case PreviewMotionKind.FrontAndBack:
                {
                    float forward = Math.Min(w, Math.Max(0f, distance - near));   // never closer than near
                    float s = (float)Math.Sin(phase);
                    return home + toward * (s >= 0f ? forward * s : w * s);
                }
                case PreviewMotionKind.CircleRound:
                {
                    if (distance < 1e-3f) return home;
                    double start = Math.Atan2(home.X - shooter.X, home.Z - shooter.Z);
                    double angle = start + t * speed / distance;
                    return new Vector3(shooter.X + (float)Math.Sin(angle) * distance, home.Y, shooter.Z + (float)Math.Cos(angle) * distance);
                }
                case PreviewMotionKind.WalkTowards:
                    return home + toward * Math.Min(t * speed, Math.Max(0f, distance - near));
                case PreviewMotionKind.BackOff:
                    return home - toward * Math.Min(t * speed, Math.Max(0f, far - distance));
                case PreviewMotionKind.Wander:
                {
                    // In to `near` and out to `far` from the shooter, swaying 50 degrees either side.
                    float span = Math.Max(0.5f, far - near);
                    float leg = (t * speed) % (2f * span);
                    float from = near + (leg < span ? leg : 2f * span - leg);
                    double baseAngle = Math.Atan2(-toward.X, -toward.Z);
                    double sway = baseAngle + 50.0 * Math.PI / 180.0 * Math.Sin(t * 0.35);
                    return new Vector3(shooter.X + (float)Math.Sin(sway) * from, home.Y, shooter.Z + (float)Math.Cos(sway) * from);
                }
                default:
                    return home;
            }
        }
    }
}
