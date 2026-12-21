/* Start Header ************************************************************************/
/*!
\file       RollingBall.cs
\brief      The ball legs' ball rolls with the ground, whatever the clip does (animation plan
            step 7a, 19 Dec 2026).

            The clips of LEGS_Ball (Idle, Walk, Jog) all turn the ball bone (Ball_Roll) the way
            they were made: forward. So it rolled forward while the mech backed up, and turned
            back towards its rest pose when the clip changed. Here, after the animation, the
            ball keeps its own world rotation from frame to frame and turns by the distance the
            mech moved over the ground / the ball's radius, about the axis across the travel:
            backwards rolls back, a strafe rolls sideways, standing still keeps it where it is,
            and in the air it does not turn. The rest of the clip (Ball_Lean: the lean and the
            bob) plays as it is.

            One per mech, called every frame with the legs' animator (MechPlayer,
            NetMechPlayer):

                legsBall.Update(legsAnimator, velocity, grounded, deltaTime);

            Legs without a "Ball_Roll" bone (the biped) are left alone. The radius is the ball
            bone's height above the legs' own origin (the ground under them), measured every
            frame, so the model's scale is taken into account. Local to this machine, like all
            of the pose hook (Animator.SetBoneRotation).
*/
/* End Header **************************************************************************/
using System;

namespace Crucible.Scripts
{
    public sealed class RollingBall
    {
        /// <summary>The ball's bone in LEGS_Ball.</summary>
        public const string BallBone = "Ball_Roll";

        Animator animator;      // the legs it was set up for (a new legs rig starts it afresh)
        int bone = -1;          // -1 = not looked up yet, or this model has no ball
        bool noBall;            // looked up, and this model has none
        bool started;
        Quaternion rotation;    // the ball's world rotation, kept from frame to frame

        /// <summary>True once these legs are known to have no ball: legs that step (the biped). False for the ball legs, and until the model has been looked at.</summary>
        public bool Steps { get { return noBall; } }

        /// <summary>Every frame: rolls the ball by how far the legs moved over the ground.</summary>
        public void Update(Animator legs, Vector3 velocity, bool grounded, float deltaTime)
        {
            if (legs == null) { Release(); return; }
            if (!ReferenceEquals(legs, animator)) { Release(); animator = legs; }
            if (noBall) return;
            if (bone < 0)
            {
                int found = legs.FindBone(BallBone);
                if (found == -2) return;              // the model is not evaluated yet: next frame
                if (found < 0) { noBall = true; return; }
                bone = found;
            }

            Vector3 position; Quaternion current;
            if (!legs.GetBone(bone, out position, out current)) return;
            if (!started) { rotation = current; started = true; }   // from where the clip has it

            Vector3 flat = new Vector3(velocity.X, 0f, velocity.Z);
            float speed = flat.Length;
            float radius = Math.Max(0.05f, position.Y - legs.Entity.Transform.WorldPosition.Y);
            if (grounded && speed > 1e-4f && deltaTime > 0f)
            {
                // Rolling along d, the ball turns about Up x d by (distance / radius) radians.
                Vector3 axis = Vector3.Cross(Vector3.Up, flat * (1f / speed));
                float degrees = speed * deltaTime / radius * (180f / (float)Math.PI);
                rotation = (Quaternion.AngleAxis(degrees, axis) * rotation).Normalized;
            }
            legs.SetBoneRotation(bone, rotation);
        }

        /// <summary>Gives the ball back to its clip (the legs were swapped, or the mech is gone).</summary>
        public void Release()
        {
            if (animator != null && bone >= 0) animator.ClearBoneRotation(bone);
            animator = null; bone = -1; noBall = false; started = false;
        }
    }
}
