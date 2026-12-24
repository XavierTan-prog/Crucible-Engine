/*************************************************************************
* \file:         MechPlayer.Obstacles.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          23 December 2026
* \version       1.0
* \brief         MechPlayer, part: what the camera does about obstacles that
*                it does not have to avoid. Every number is in the Obstacle
*                Look fold-out on the MechPlayer script and counts at once
*                while the game plays.
*
* \details
*    Two effects, each with its own switch. Both off = the camera as before.
*
*    1. See-through obstacles (MechObstacleFade): near the camera and in the
*       way, they are drawn with small squares left out.
*    2. Small obstacles (MechCameraObstacles, IgnoreSmall): a trunk or pillar
*       between the mech and the camera no longer pulls the camera in.
*
*    They belong together. With 2 off the camera moves in front of what is in
*    the way, so there is little left to fade. With 1 off a trunk can hide the
*    mech for a moment.
*
*    PlaceCamera calls both: UseObstacleLook before it asks where the camera
*    may be, FadeObstacles once it knows.
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    /// <summary>The switches and numbers, as one fold-out on the MechPlayer script.</summary>
    [Serializable]
    public sealed class ObstacleLook
    {
        [Header("See-through obstacles")]
        [Tooltip("On: trees and other obstacles near the camera that are in the way turn partly see-through")]
        public bool FadeObstacles = true;
        [ShowIf("FadeObstacles")] [Range(0f, 20f)] [Tooltip("Only obstacles within this many metres of the camera fade. The mech is about 9 m away, so less than that leaves a tree right at the mech solid")]
        public float FadeDistance = 9.5f;
        [ShowIf("FadeObstacles")] [Range(0f, 1f)] [Tooltip("How see-through they get. 0 = solid, 1 = gone")]
        public float FadeStrength = 0.6f;
        [ShowIf("FadeObstacles")] [Range(1f, 12f)] [Tooltip("Size of the squares, in pixels of a 1080p screen")]
        public float SquareSize = 3f;
        [ShowIf("FadeObstacles")] [Range(0.1f, 4f)] [Tooltip("How far to the side of the line to the mech, or to the centre dot, an obstacle still counts as in the way, in metres")]
        public float FadeWidth = 1.5f;
        [ShowIf("FadeObstacles")] [Range(0f, 4f)] [Tooltip("The same for leaves and anything else that is drawn but has no collider. 0 = a tree fades only for its trunk")]
        public float FadeLeafWidth = 1f;
        [ShowIf("FadeObstacles")] [Min(0f)] [Tooltip("Seconds to fade, and to come back")]
        public float FadeSeconds = 0.2f;
        [ShowIf("FadeObstacles")] [Min(0f)] [Tooltip("Obstacles wider than this many metres never fade. The ground never does")]
        public float FadeMaxWidth = 6f;

        [Header("Small obstacles")]
        [Tooltip("On: small obstacles between the mech and the camera do not move the camera. It still never stops inside one")]
        public bool IgnoreSmall = true;
        [ShowIf("IgnoreSmall")] [Min(0f)] [Tooltip("How wide an obstacle may be to count as small, in metres. Tree trunks are 1 to 1.6, stone pillars 1.7, crates 2.4")]
        public float SmallWidth = 2f;
        [ShowIf("IgnoreSmall")] [Min(0f)] [Tooltip("Seconds the camera takes to move in front of a small obstacle it would end up inside. 0 = at once")]
        public float SmallEaseIn = 0.2f;
    }

    public sealed partial class MechPlayer
    {
        public ObstacleLook obstacleLook = new ObstacleLook();

        /// <summary>For QA: how many obstacles are drawn see-through right now.</summary>
        public int FadedObstacles { get { return obstacleFade.Count; } }

        const float FadeAimHeight = 1.4f;   // metres above the feet: the middle of the mech, which should stay in view

        readonly MechObstacleFade obstacleFade = new MechObstacleFade();

        // Metres per local metre of the camera rig, which is scaled with the mech (the tutorial's is half size).
        float RigScale { get { return Math.Max(0.01f, Math.Abs(Transform.Scale.Y)); } }

        void UseObstacleLook()
        {
            Targeting.CameraObstacles = cameraObstacles;   // the lock's rays look past what the camera looks past
            cameraObstacles.IgnoreSmall = obstacleLook != null && obstacleLook.IgnoreSmall;
            if (obstacleLook == null) return;
            cameraObstacles.SmallWidth = obstacleLook.SmallWidth;
            cameraObstacles.SmallEaseIn = obstacleLook.SmallEaseIn;
        }

        // local: where the camera sits under rig this frame, without the shake, which would make obstacles at the
        // edge of the distance flicker.
        void FadeObstacles(Entity rig, Vector3 local, float deltaTime)
        {
            if (obstacleLook == null || rig == null) return;
            obstacleFade.Distance = obstacleLook.FadeDistance * RigScale;   // a smaller mech has its camera nearer
            obstacleFade.Strength = obstacleLook.FadeStrength;
            obstacleFade.PathRadius = obstacleLook.FadeWidth;
            obstacleFade.LeafWidth = obstacleLook.FadeLeafWidth;
            obstacleFade.Seconds = obstacleLook.FadeSeconds;
            obstacleFade.MaxWidth = obstacleLook.FadeMaxWidth;
            MeshRenderer.FadeSquareSize = obstacleLook.SquareSize;

            Quaternion turn = rig.Transform.WorldRotation;
            Vector3 eye = rig.Transform.WorldPosition + turn * local * RigScale;
            Vector3 mech = (followsWreck ? wreckFollow : Transform.WorldPosition) + Vector3.Up * (FadeAimHeight * RigScale);   // dead: the wreck
            obstacleFade.Update(eye, mech, turn * new Vector3(0f, 0f, -1f), Entity, deltaTime,
                                obstacleLook.FadeObstacles && obstacleLook.FadeDistance > 0f);
        }
    }
}
