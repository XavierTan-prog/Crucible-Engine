/*************************************************************************
* \file:         MechCameraTrail.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          23 December 2026
* \version       1.1
* \brief         How far the third-person camera trails behind the mech: the
*                maths only. Unity's nearest equivalent is Cinemachine's
*                Third Person Follow "Damping", with a different damping for
*                a dash, for walking and for standing still.
*
* \details
*    A plain object owned by MechPlayer (MechPlayer.DashCamera.cs), like
*    MechCameraObstacles. It keeps one thing: Gap, the metres along the
*    ground from the point the camera follows to the mech. Every frame:
*
*      1. the mech's movement is added to the gap (the mech walked away from
*         the follow point). Of walking only WalkShare counts, so the camera
*         goes with the mech and does not drift at every change of direction,
*      2. the gap shrinks by a share of itself (the follow point catches up).
*         "Follow" is that share per second: 0.4 in a dash (it almost stays
*         behind), 2.4 while moving, 3.6 while standing. It drops at once when
*         a dash starts and climbs back slowly, so the camera does not lurch
*         after the mech the moment the dash ends. WalkShare comes in just as
*         slowly after a dash, for the same reason.
*
*    The edge of the screen: a dash is 8.1 m and the left edge is 7.8 m away,
*    so the gap needs a limit. As the mech nears the edge the follow point
*    catches up faster and faster (up to EdgeFollow), which slows the mech's
*    slide across the screen without a jolt. Away from and towards the camera
*    there is no edge, so those have limits in metres, reached the same way.
*
*    The movement is added up, never read back from a stored position: a
*    respawn or a teleport is one big "movement" that the owner can throw away.
*
* \history
*    -v1.0 First version: the dash camera trial.
*    -v1.1 WalkShare: less trailing while walking, against motion sickness.
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    public sealed class MechCameraTrail
    {
        // Shares of the gap closed per second. MechPlayer copies its Inspector fields in.
        public float DashFollow = 0.4f;
        public float MoveFollow = 2.4f;
        public float StandFollow = 3.6f;
        public float RegainSeconds = 0.5f;     // time constant of the climb back to a faster follow

        public float WalkShare = 0.1f;         // how much of the mech's movement outside a dash the camera lags behind: 0 = none, 1 = all

        // The mech's distance from the screen centre, as a fraction of half the screen's width.
        public float EdgeStart = 0.5f;         // the follow point starts to catch up faster here...
        public float EdgeEnd = 0.95f;          // ...and is at EdgeFollow here

        public float DashAheadLimit = 4f;      // metres: a dash away from the camera
        public float WalkAheadLimit = 1.5f;    // metres: walking away from it (longer would read as a zoom-out)
        public float TowardLimit = 1f;         // metres: any movement towards it (the mech would fill the screen)

        const float EdgeFollow = 40f;          // per second: 40 x 1 m = a dash's top speed, so nothing outruns it
        const float LongestStep = 1f / 240f;   // seconds. The limit depends on the gap itself, so one long step would overshoot it

        /// <summary>Metres along the ground from the follow point to the mech, before Strength.</summary>
        public Vector3 Gap { get; private set; }

        /// <summary>How much of the mech's movement the camera lags behind right now: 1 in a dash, then down to WalkShare.</summary>
        public float Share { get; private set; }

        float follow = 3.6f;                   // the share per second in use now

        /// <summary>The follow point is back on the mech (start, respawn, teleport).</summary>
        public void Reset() { Gap = Vector3.Zero; follow = StandFollow; }

        /// <summary>A wall is in the way: keep only this fraction of the gap.</summary>
        public void Shorten(float fraction) { Gap = Gap * MechMath.Clamp01(fraction); }

        /// <summary>The camera has caught up along "right" (a direction on the ground): keep only this fraction of that part.</summary>
        public void ShortenSide(Vector3 right, float fraction) { Gap = Gap - right * (Vector3.Dot(Gap, right) * (1f - MechMath.Clamp01(fraction))); }

        /// <summary>
        /// One frame. moved is the mech's movement in metres. right and ahead are the camera's directions
        /// along the ground. shoulder is how far right of the mech the camera sits, halfWidth how many metres
        /// of the world fit between the screen centre and its side at the mech's distance.
        /// </summary>
        public void Step(Vector3 moved, bool dashing, bool moving, Vector3 right, Vector3 ahead,
                         float shoulder, float halfWidth, float strength, float deltaTime)
        {
            float wanted = Math.Max(0f, dashing ? DashFollow : moving ? MoveFollow : StandFollow);
            if (wanted < follow) follow = wanted;
            else follow += (wanted - follow) * (1f - (float)Math.Exp(-deltaTime / Math.Max(0.01f, RegainSeconds)));

            // The dash's longer limit fades out with the slow follow: ending at once would pull the camera in.
            float dash = MechMath.InverseLerp(MoveFollow, DashFollow, follow);
            float aheadLimit = MechMath.Lerp(WalkAheadLimit, DashAheadLimit, dash);
            // So does the dash's full share of the movement: the camera would go from almost still to the mech's speed in one frame.
            Share = MechMath.Lerp(WalkShare, 1f, dash);
            moved = moved * Share;

            float side = Vector3.Dot(Gap, right), depth = Vector3.Dot(Gap, ahead);
            int steps = Math.Max(1, Math.Min(60, (int)Math.Ceiling(deltaTime / LongestStep)));
            float dt = deltaTime / steps;
            float sideStep = Vector3.Dot(moved, right) / steps, depthStep = Vector3.Dot(moved, ahead) / steps;
            for (int i = 0; i < steps; i++)
            {
                side += sideStep;
                depth += depthStep;
                // The camera sits right of the mech, so standing still the mech is already left of the centre.
                float across = Math.Abs(side * strength - shoulder) / Math.Max(0.1f, halfWidth);
                side *= Keep(MechMath.InverseLerp(EdgeStart, Math.Max(EdgeStart + 0.01f, EdgeEnd), across), dt);
                float limit = Math.Max(0.05f, depth >= 0f ? aheadLimit : TowardLimit);
                depth *= Keep(MechMath.InverseLerp(limit * 0.5f, limit, Math.Abs(depth) * strength), dt);
            }
            Gap = right * side + ahead * depth;
        }

        // The share of the gap left after dt seconds. nearLimit: 0 = the normal follow, 1 = at the limit.
        float Keep(float nearLimit, float dt)
        {
            float rate = MechMath.Lerp(follow, Math.Max(follow, EdgeFollow), MechMath.SmoothStep01(nearLimit));
            return (float)Math.Exp(-rate * dt);
        }
    }
}
