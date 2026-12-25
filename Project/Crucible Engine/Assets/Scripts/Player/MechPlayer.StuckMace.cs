/*************************************************************************
* \file:         MechPlayer.StuckMace.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          25 December 2026
* \version       1.0
* \brief         MechPlayer, part: after a finisher's slam the mace stays in the
*                floor where it hit while the mech walks on, then flies home.
*
* \details
*    For a hit of a combo move with Sticks ticked (Dual Melee fold-out), on a
*    weapon whose part has a Stuck Copy (MechPart: the mace).
*
*    A script can turn a bone but not move it, so the head cannot be held in
*    place on the arm itself. As with the throwing axe (MechAxeBoomerang.cs) the
*    model on the arm is hidden instead, and a copy takes its place:
*
*      the hit       the copy appears where the head is (the part's "Impact"
*                    marker sits on it) and the arm's own model is hidden.
*      stuck         it does not move, wherever the mech goes, for Stuck Seconds.
*                    Just before the end it shakes: the arm starts to pull.
*      pulled        it flies to where the arm holds its head NOW, slowly at
*                    first. It takes Return Seconds from any distance, so the
*                    arm's clip can have its jolt at a fixed moment.
*      caught        the copy goes and the arm's model is shown again.
*
*    The pull starts early when the mech dashes or gets further away than Stuck
*    Reach. Death, a respawn or a swapped weapon ends it at once. The weapon is
*    not ready before it is back; the other arm does not wait for it.
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    public sealed partial class MechPlayer
    {
        const float StuckShakeSeconds = 0.16f;   // the last part of the wait, when the arm starts to pull
        const float StuckShakeDegrees = 5f;
        const float StuckFlightRise = 0.9f;      // metres the way home bends upward, so it does not cut through the floor

        MechWeapon stuckWeapon;                  // whose head is out; null = none
        MechPart stuckPart;
        Entity stuckCopy;
        Vector3 stuckAt; Quaternion stuckTurn;   // where it hit
        float stuckPullAt;                       // body clock: when it comes loose. The clock stands still in a hit stop, as the clips do
        bool stuckFlying;

        // UpdatePendingMelee, while a hit is dealt (hitSwing is its row).
        void StickWeapon(MechWeapon weapon)
        {
            if (hitSwing == null || !hitSwing.Sticks || !IsGrounded) return;      // in the air there is no floor to stick in
            MechPart part = mountedParts[(int)weapon.Socket];
            if (part == null || part.stuckCopy == null) return;                   // this weapon has no copy: it stays on the arm
            Entity marker = part.Entity.FindChild(groundImpactMarker);
            if (marker == null) return;
            EndStuckWeapon();                                                     // one at a time

            stuckAt = marker.Transform.WorldPosition;
            stuckTurn = marker.Transform.WorldRotation;
            // The legs' clip leans the torso, so the head can end up under the floor. The copy must be seen.
            stuckAt.Y = Math.Max(stuckAt.Y, FeetPosition().Y + Math.Max(0f, dualMelee.StuckHeight) * RigScale);
            stuckCopy = part.stuckCopy.Instantiate(stuckAt, stuckTurn);
            if (stuckCopy == null) return;
            stuckCopy.Transform.Scale = stuckCopy.Transform.Scale * RigScale;     // the tutorial's mech is half size
            ShowStuckModel(part, false);

            stuckWeapon = weapon;
            stuckPart = part;
            stuckPullAt = bodyClock + Math.Max(0f, dualMelee.StuckSeconds);
            stuckFlying = false;
            KeepWaitingFor(weapon, Math.Max(0f, dualMelee.StuckSeconds) + ReturnSeconds);
        }

        // Only not drawn, unlike the thrown axe (ShowAxeOnArm): a renderer that is switched off is not animated either. The
        // arm's clip has to play on, because the copy flies to where its head is, and the mace has to be home when it shows again.
        static void ShowStuckModel(MechPart part, bool show)
        {
            if (part == null || !part.Entity.IsAlive) return;
            Entity model = part.Entity.FindChild("Model");
            if (model != null && model.HasComponent<MeshRenderer>()) model.GetComponent<MeshRenderer>().Visible = show;
        }

        float ReturnSeconds { get { return Math.Max(0.05f, dualMelee.ReturnSeconds); } }

        // The weapon cannot be used for this long. Never shorter than it already waits.
        static void KeepWaitingFor(MechWeapon weapon, float seconds)
        {
            float now = Time.ElapsedTime;
            if (weapon.CooldownRemaining(now) < seconds) weapon.SetReadyIn(now, seconds);
        }

        // The mace comes loose now: its time is up, the mech is too far away, or a dash.
        void PullStuckWeapon()
        {
            if (stuckWeapon == null || stuckFlying) return;
            stuckFlying = true;
            stuckPullAt = bodyClock;
            Effect.Play(stuckPart.finisherVfx, stuckAt, Quaternion.Identity, RigScale * 0.6f);   // it tears some of the floor out
        }

        // CancelMeleeForDash, after StopMelee, which has made both arms ready.
        void PullStuckWeaponForDash()
        {
            if (stuckWeapon == null) return;
            PullStuckWeapon();
            KeepWaitingFor(stuckWeapon, Math.Max(0f, stuckPullAt + ReturnSeconds - bodyClock));
        }

        // UpdateBodyAnimation, every frame.
        void UpdateStuckWeapon()
        {
            if (stuckWeapon == null) return;
            Entity marker = stuckPart.Entity.IsAlive ? stuckPart.Entity.FindChild(groundImpactMarker) : null;
            if (marker == null || !IsStillEquipped(stuckWeapon) || !stuckCopy.IsAlive) { EndStuckWeapon(); return; }

            if (!stuckFlying)
            {
                float left = stuckPullAt - bodyClock;
                bool far = MechMath.Flat(Transform.WorldPosition - stuckAt).Length > Math.Max(1f, dualMelee.StuckReach) * RigScale;
                if (left <= 0f || far) PullStuckWeapon();
                else if (left < StuckShakeSeconds)
                {
                    float grows = 1f - left / StuckShakeSeconds;
                    float angle = (float)Math.Sin(left * 75f) * StuckShakeDegrees * grows;
                    stuckCopy.Transform.WorldRotation = Quaternion.AngleAxis(angle, Transform.Right) * stuckTurn;
                }
                if (!stuckFlying) return;
            }

            float t = (bodyClock - stuckPullAt) / ReturnSeconds;
            if (t >= 1f)
            {
                EndStuckWeapon();
                StartShake(hitShake * 0.5f, hitShakeDuration);   // it lands on the arm
                return;
            }
            // First the tug (the first few percent of the way), then faster and faster until the arm stops it.
            float fast = MechMath.Clamp01((t - 0.18f) / 0.82f);
            float way = 0.06f * MechMath.Clamp01(t / 0.3f) + 0.94f * (float)Math.Pow(fast, 2.2);
            // The arm's own head, hidden but still moving with the clip: where the copy has to end.
            Vector3 home = marker.Transform.WorldPosition;
            Vector3 position = stuckAt + (home - stuckAt) * way;
            position.Y += (float)Math.Sin(Math.PI * way) * (1f - 0.4f * way) * StuckFlightRise * RigScale;
            stuckCopy.Transform.WorldPosition = position;
            stuckCopy.Transform.WorldRotation = Quaternion.Slerp(stuckTurn, marker.Transform.WorldRotation, way);
        }

        // Caught, or over for another reason (death, a respawn, a swapped weapon): the arm has its own model again.
        void EndStuckWeapon()
        {
            if (stuckWeapon == null) return;
            if (stuckCopy != null && stuckCopy.IsAlive) Entity.Destroy(stuckCopy);
            ShowStuckModel(stuckPart, true);
            stuckWeapon = null;
            stuckPart = null;
            stuckCopy = null;
            stuckFlying = false;
        }
    }
}
