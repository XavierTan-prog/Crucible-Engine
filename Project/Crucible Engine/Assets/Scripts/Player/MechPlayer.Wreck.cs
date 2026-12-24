/*************************************************************************
* \file:         MechPlayer.Wreck.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          23 December 2026
* \version       1.0
* \brief         MechPlayer, part: how the player's wreck flies when it dies,
*                and the camera that goes with it.
*
* \details
*    MechDeathRagdoll.cs breaks the mech into its parts (legs, torso, each
*    mounted part). This file says how fast each part leaves:
*
*      Direction   away from the hit that killed it. Whoever hurts the mech
*                  says which way with ApplyDamageFrom; plain ApplyDamage (a
*                  debug key) has no direction, and the mech falls backwards.
*      Speed       by all damage of the last DamageSeconds, not only the last
*                  hit: a small hit that finishes the mech off in a crowd still
*                  throws it properly. Between a smallest and a biggest throw.
*      Spread      each part is also pushed away from the mech's middle, and
*                  the top goes further than the legs, so they come apart in
*                  the air. That matters for the look and for the physics: two
*                  parts only bump into each other once they have been apart
*                  (BodyDesc::m_wreck in the engine's PhysicsSystem.h).
*
*    The camera follows the torso. Its pivot moves to a spot above it, and the
*    usual camera code (MechCameraObstacles) keeps the camera itself out of
*    walls and the ground from there.
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    /// <summary>The numbers, as one fold-out on the MechPlayer script.</summary>
    [Serializable]
    public sealed class DeathLook
    {
        [Header("Throw")]
        [Min(0f)] [Tooltip("Metres per second along the ground for a death by Small Damage or less. It never flies slower than this")]
        public float SmallThrow = 5.25f;
        [Min(0f)] [Tooltip("The same for a death by Big Damage or more. It never flies faster than this, apart from its own speed")]
        public float BigThrow = 8f;
        [Min(0f)] [Tooltip("Metres per second upwards for Small Damage")]
        public float SmallLift = 3.5f;
        [Min(0f)] [Tooltip("Metres per second upwards for Big Damage")]
        public float BigLift = 4.5f;
        [Min(0f)] [Tooltip("Damage that gives the small throw. A golem's throwing axe does 50")]
        public float SmallDamage = 50f;
        [Min(0f)] [Tooltip("Damage that gives the big throw. A golem's cannon shell does 120 when it bursts at the feet, its usual hit, and 320 when it strikes the mech itself")]
        public float BigDamage = 200f;
        [Min(0f)] [Tooltip("All damage of this many seconds before the death counts, not only the last hit")]
        public float DamageSeconds = 0.5f;
        [Range(0f, 1f)] [Tooltip("How much of its own walking or dash speed the wreck keeps. Never the part that goes against the hit")]
        public float KeepSpeed = 0.6f;
        [Min(0f)] [Tooltip("Most metres per second along the ground, with its own speed")]
        public float MaxSpeed = 12f;

        [Header("Falling apart")]
        [Min(0f)] [Tooltip("Metres per second each part is pushed away from the mech's middle")]
        public float Spread = 1.5f;
        [Range(0f, 1f)] [Tooltip("How much further the top of the mech is thrown than its middle, and how much less its feet. 0 = all the same")]
        public float TopFurther = 0.25f;
        [Range(0f, 1f)] [Tooltip("0 = the limbs trail behind and flail. 1 = every part flies stiff until it lands")]
        public float Stiffness = 0f;

        [Header("Camera")]
        [Tooltip("On: the camera goes with the wreck's torso. Off: it stays where the mech died")]
        public bool CameraFollows = true;
        [ShowIf("CameraFollows")] [Min(0f)] [Tooltip("The camera turns around a spot this many metres above the torso")]
        public float CameraHeight = 1.2f;
        [ShowIf("CameraFollows")] [Min(0.01f)] [Tooltip("Seconds the camera takes to catch up")]
        public float CameraSeconds = 0.4f;
    }

    public sealed partial class MechPlayer
    {
        public DeathLook deathLook = new DeathLook();

        // --- for QA and debugging ------------------------------------------------------------ //
        /// <summary>The last death's throw: the way it went, and the damage that counted.</summary>
        public Vector3 WreckThrow { get; private set; }
        public float WreckDamage { get; private set; }
        /// <summary>The camera is with the wreck now.</summary>
        public bool CameraFollowsWreck { get { return followsWreck; } }

        const float WreckMiddle = 1.4f;     // metres above the feet: the hips, which the parts are pushed away from
        const float DeepestFall = 25f;      // metres below the place it died: the camera follows no deeper
        const float OwnSpeedShare = 0.6f;   // its own speed is at most this much of the throw's, so the hit always decides the direction

        struct RecentHit { public float At, Amount; }
        readonly List<RecentHit> recentHits = new List<RecentHit>();
        Vector3 hitDirection;               // the last hit's, along the ground; zero = nobody said
        float hitDirectionAt;

        Entity wreckTorso;                  // the wreck's piece the camera follows (the torso's copy, else another)
        bool followsWreck;
        Vector3 wreckFollow;                // the point on the mech's level the camera follows, as CameraFollowPoint

        // ---------------------------------------------------------------------------- //
        // What hit it
        // ---------------------------------------------------------------------------- //

        /// <summary>ApplyDamage that also says which way the hit goes (CombatHealth.ApplyDamageFrom).</summary>
        public override bool ApplyDamageFrom(float amount, Vector3 direction)
        {
            bool alive = !IsDead;
            bool hurt = ApplyDamage(amount);
            // The amount as it was dealt: Health only reports what was left to take, which is little for the last hit.
            // A blast right after the shell that killed the mech still counts for the throw, but no longer turns it.
            if (hurt || (!alive && !ragdollDone && amount > 0f && MechMath.Finite(amount)))
                recentHits.Add(new RecentHit { At = Time.ElapsedTime, Amount = amount });
            if (!hurt) return false;
            float now = Time.ElapsedTime;
            recentHits.RemoveAll(hit => now - hit.At > 5f);   // only so that a long fight does not fill the list
            direction = MechMath.Flat(direction);
            if (!MechMath.Finite(direction.Length) || direction.Length < 0.001f) return true;
            hitDirection = direction.Normalized;
            hitDirectionAt = now;
            return true;
        }

        // ---------------------------------------------------------------------------- //
        // The throw
        // ---------------------------------------------------------------------------- //

        // Once per death, before the parts are placed.
        void PlanWreckThrow()
        {
            if (deathLook == null) deathLook = new DeathLook();
            float now = Time.ElapsedTime, window = Math.Max(0f, deathLook.DamageSeconds);
            float damage = 0f;
            // The death itself is up to a frame old, and a hit stop can hold that frame.
            foreach (RecentHit hit in recentHits) if (now - hit.At <= window + 0.1f) damage += hit.Amount;
            recentHits.Clear();
            Vector3 away = hitDirection.Length > 0f && now - hitDirectionAt <= window + 0.1f
                         ? hitDirection : MechMath.Flat(Transform.Forward).Normalized * -1f;
            hitDirection = Vector3.Zero;

            float size = MechMath.InverseLerp(deathLook.SmallDamage, deathLook.BigDamage, damage);
            float speed = MechMath.Lerp(deathLook.SmallThrow, deathLook.BigThrow, size);
            Vector3 own = MechMath.Flat(Velocity) * deathLook.KeepSpeed;
            float against = Vector3.Dot(own, away);
            if (against < 0f) own = own - away * against;   // running into the hit would cancel the throw
            Vector3 along = MechMath.ClampLength(away * speed + MechMath.ClampLength(own, speed * OwnSpeedShare), deathLook.MaxSpeed);
            WreckThrow = along + Vector3.Up * MechMath.Lerp(deathLook.SmallLift, deathLook.BigLift, size);
            WreckDamage = damage;
        }

        // The speed one part leaves with. at: about its middle, in the world.
        Vector3 WreckVelocity(Vector3 at)
        {
            float scale = RigScale;
            Vector3 outward = at - (Transform.WorldPosition + Vector3.Up * (WreckMiddle * scale));
            float height = MechMath.Clamp(outward.Y / (WreckMiddle * scale), -1f, 1f);   // -1 at the feet, 0 at the hips
            Vector3 thrown = MechMath.Flat(WreckThrow) * (1f + deathLook.TopFurther * height) + Vector3.Up * WreckThrow.Y;
            Vector3 push = outward.Length > 0.01f ? outward.Normalized * deathLook.Spread : Vector3.Zero;
            if (push.Y < 0f) push = MechMath.Flat(push);     // the legs would only be pushed into the ground
            // The tutorial's mech is half size. A throw's distance goes with the square of its speed.
            return (thrown + push) * (float)Math.Sqrt(scale);
        }

        // ---------------------------------------------------------------------------- //
        // The camera
        // ---------------------------------------------------------------------------- //

        // Every frame while dead, in place of UpdateDashCamera. False = there is no wreck to follow.
        bool UpdateWreckCamera(float deltaTime)
        {
            if (deathLook == null || !deathLook.CameraFollows || orbit == null || pivot == null || !pivot.IsAlive) return false;
            Vector3 torso;
            if (wreckTorso == null || !Ragdoll.TryGetPosition(wreckTorso, out torso)
                || torso.Y < Transform.WorldPosition.Y - DeepestFall * RigScale)
                return followsWreck;   // it is gone, or fell off the level: the camera stays where it was last

            if (!pivotLoose)           // with the camera trail off it hangs under the mech
            {
                if (!pivot.Transform.SetParent(null, true)) return false;
                pivotLoose = true;
            }
            viewYaw = orbit.Yaw;       // the player can still look around

            Vector3 up = Vector3.Up * ((pivotBaseY + lockHeight) * RigScale);   // PlaceCameraPivot adds it again
            Vector3 from = CameraFollowPoint + up;
            Vector3 above = torso + Vector3.Up * RoomAbove(torso, deathLook.CameraHeight * RigScale);
            Vector3 to = from + (above - from) * EaseShare(deathLook.CameraSeconds, deltaTime);
            if (avoidObstacles)
            {
                // It lags behind, so a corner can come between it and the wreck. The torso's own spot is always clear,
                // but it can lie so close to a wall that the camera's ball does not fit: then it stops at the wall.
                cameraObstacles.CameraRadius = cameraRadius;
                float clear = cameraObstacles.ClearShare(above, to, gameplayCamera, Entity);
                if (clear > 0.02f) to = above + (to - above) * clear;
                else to = from + (to - from) * cameraObstacles.ClearShare(from, to, gameplayCamera, Entity);
            }
            wreckFollow = to - up;
            followsWreck = true;
            return true;
        }

        // Metres free above the torso, at most wanted: a low roof or a cave.
        float RoomAbove(Vector3 at, float wanted)
        {
            float ball = cameraRadius * 1.2f;
            RaycastHit hit;
            if (!Physics.Raycast(at, Vector3.Up, out hit, wanted + ball, LayerMask.GetMask(PhysicsLayer.NonMoving))) return wanted;
            return Math.Max(0f, hit.Distance - ball);
        }
    }
}
