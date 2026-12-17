/* Start Header ************************************************************************/
/*!
\file       GroundImpact.cs
\brief      What a heavy blow does to the ground: a burst (a shock ring, dust, rubble, rocks
            thrust up: a prefab with EffectLife, gone in about a second) and, under it, a mark
            that stays a few seconds (GroundMark: one for a place, however often it is hit).

                GroundImpact.Play(burstPrefab, markPrefab, point, radius);

            `point` is where the blow lands; ground within GroundSnap metres under it (or a
            little over it) takes the effect. With no ground there, nothing is played: a blow in
            the air breaks no ground. `radius` is the blow's reach: the burst is made for
            MadeRadius metres and scaled to it; its particles keep their own sizes and speeds.

            Decoration only. Call it on every machine that should see it; nothing is sent.
*/
/* End Header **************************************************************************/
using System;

namespace Crucible.Scripts
{
    public static class GroundImpact
    {
        /// <summary>The radius the burst prefab was made for, metres.</summary>
        public static float MadeRadius = 3f;
        /// <summary>How far under the blow the ground may be, metres.</summary>
        public static float GroundSnap = 3f;
        /// <summary>How far over the blow's own height the ground may be (a blow aimed into a rise), metres.</summary>
        public static float GroundAbove = 1.5f;

        static int turnCounter;

        /// <summary>Plays the burst and places (or refreshes) the mark. Returns false when there was no ground to break.</summary>
        public static bool Play(Prefab burst, Prefab mark, Vector3 point, float radius, Entity ignore = null)
        {
            if ((burst == null && mark == null) || !(radius > 0.01f)) return false;
            RaycastHit ground;
            Vector3 from = point + Vector3.Up * GroundAbove;
            if (!Physics.Raycast(from, new Vector3(0f, -1f, 0f), out ground, GroundAbove + GroundSnap,
                    LayerMask.GetMask(PhysicsLayer.NonMoving), ignore))
                return false;
            Vector3 at = ground.Point;

            if (burst != null)
            {
                float turn = (turnCounter++ * 222.5f) % 360f;      // each burst turned its own way
                Entity effect = burst.Instantiate(at, Quaternion.AngleAxis(turn, Vector3.Up));
                if (effect != null) effect.Transform.Scale = effect.Transform.Scale * ScaleFor(radius);
            }
            if (mark != null) GroundMark.Place(mark, at, radius);
            return true;
        }

        /// <summary>How much the burst is scaled for a blow of this radius.</summary>
        public static float ScaleFor(float radius)
        {
            return MadeRadius > 0.01f ? Math.Max(0.1f, radius / MadeRadius) : 1f;
        }
    }
}
