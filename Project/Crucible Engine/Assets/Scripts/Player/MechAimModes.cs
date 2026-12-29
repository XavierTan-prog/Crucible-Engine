/*************************************************************************
* \file:         MechAimModes.cs
* \brief         MechPlayer, part: the aim-mode input and the hard-lock camera.
*                Selection itself is MechTargetLock (Unity's
*                MechTargetLockController); this file feeds it its Inspector
*                tuning, reads the mode key and turns the camera while hard
*                locked (Unity's CameraControlThirdPerson lock orbit).
*
* \details
*    Player/CycleAimMode (Z or the right stick press by default) cycles Free
*    Aim -> Soft Lock -> Hard Lock, Unity's single lock button. A script that
*    claims one of its keys (MechInputClaims) takes it over while it holds
*    it; the Zoo floor pads claim G.
*
*    Hard lock: the camera turns toward the target with hardLockOrbitResponse
*    damping. The mouse / right stick no longer orbit freely; they add a
*    bounded look offset (hardLookYawLimit / hardLookPitchLimit degrees) on
*    top of the tracking. That moves the hidden centre-screen targeting
*    cursor across the screen without fighting the tracking, so the player
*    can rest it on another enemy: MechTargetLock switches after its dwell
*    time, exactly as in soft lock. On a switch the offset is re-based onto
*    the new target (the view does not jump), and once the input is idle for
*    hardLookReturnDelay it eases back to zero over hardLookReturnTime, so
*    the camera settles on the new target.
*
*    The lock may look down much steeper than the player can (an enemy at the
*    feet). When it ends the pitch limit eases back over lockEndPitchTime; at
*    once, the engine would snap the view up in a single frame.
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    public sealed partial class MechPlayer
    {
        // --- aim modes (Unity's MechTargetLockController on FullPlayer_mech_specialist) ------------ //
        public int startAimMode = 1;               // 0 Free Aim, 1 Soft Lock (Unity's start), 2 Hard Lock
        public float lockRange = 60f;              // metres
        public float autoAimRadius = 0.3f;         // soft lock circle, fraction of the smaller screen side (0.3 = 324 px at 1080p)
        public float closeAimRadius = 0.4f;        // the same circle for enemies within closeAimRange, which show far off-centre
        public float closeAimRange = 8f;           // metres from the mech
        public float targetSwitchRadius = 0.025f;  // this near the screen centre counts as under it, same units
        public float targetSwitchDwell = 0.12f;    // seconds another enemy must stay the better one to take over
        public float softLockKeepScale = 1.15f;    // soft lock keeps its target out to this x the lock circle
        public float softSwitchMargin = 0.05f;     // soft lock: how much nearer the centre another enemy must be, same units
        public float softDistanceWeight = 0.1f;    // soft lock: how much real distance counts. 0 = screen centre only
        public float lockHiddenTime = 1.5f;        // seconds a target stays locked behind a wall
        public float hardLockMinPickRange = 3.5f;  // hard lock never picks by itself an enemy nearer than this (metres): the view would swing straight down

        // --- camera hard lock (Unity's CameraControlThirdPerson.UpdateCameraOrbit) ------------------- //
        public float hardLockPitch = 20f;          // base pitch while locked (looks down)
        public float hardLockHeight = 1.5f;        // pivot raise while locked (Unity metres)
        public float hardLockOrbitResponse = 0.12f;
        public float hardLookYawLimit = 40f;       // degrees the player can look away from the target to pick another
        public float hardLookPitchLimit = 15f;
        public float hardLookReturnDelay = 0.35f;  // seconds without look input before the offset eases back
        public float hardLookReturnTime = 0.3f;    // time constant of that return, seconds
        public float lockEndPitchTime = 0.25f;     // time constant for a view steeper than the normal limit to rise after the lock, seconds

        CameraOrbit orbit;
        Entity pivot;
        float orbitSensitivity = -1f, orbitStick, orbitMaxPitch, pivotBaseY, lockHeight;
        bool pitchLimitEasing;                     // the lock is over, orbit.MaxPitch still on its way back to orbitMaxPitch
        float lookYaw, lookPitch, lookIdle;
        float lookHold;                            // seconds the view has been held for a waiting switch since the last look input
        const float MaxSwitchHold = 0.5f;          // at most this long per mouse movement
        float lastDesiredYaw, lastDesiredPitch;
        bool haveDesired;
        MechCombatTargets.Target cameraTarget;

        /// <summary>Degrees the hard-lock view currently looks away from its target (QA / debug).</summary>
        public Vector2 HardLookOffset { get { return new Vector2(lookYaw, lookPitch); } }

        void ApplyAimSettings()
        {
            Targeting.LockRange = Math.Max(0.1f, lockRange);
            Targeting.AutoAimRadius = MechMath.Clamp(autoAimRadius, 0.01f, 0.5f);
            Targeting.CloseAimRadius = MechMath.Clamp(closeAimRadius, 0.01f, 0.5f);
            Targeting.CloseRange = Math.Max(0f, closeAimRange);
            Targeting.TargetSwitchRadius = MechMath.Clamp(targetSwitchRadius, 0f, 0.25f);
            Targeting.SwitchDwellSeconds = Math.Max(0f, targetSwitchDwell);
            Targeting.KeepRadiusScale = Math.Max(1f, softLockKeepScale);
            Targeting.SwitchMargin = Math.Max(0f, softSwitchMargin);
            Targeting.DistanceWeight = Math.Max(0f, softDistanceWeight);
            Targeting.HiddenKeepSeconds = Math.Max(0f, lockHiddenTime);
            Targeting.HardPickMinRange = Math.Max(0f, hardLockMinPickRange);
            // Hard lock may switch only while the player holds the view away from the target: some look
            // offset, and input recent enough that it is not easing back yet. The camera rests its target
            // up to about 75 px off the centre, so otherwise an enemy walking under the centre dot would
            // take the lock with no input at all. (Last frame's offset: UpdateLockCamera runs later.)
            Targeting.HardLookAway = lookIdle < hardLookReturnDelay && Math.Abs(lookYaw) + Math.Abs(lookPitch) > 1f;
        }

        void UpdateAimModeInput(bool gameplay)
        {
            if (!gameplay) return;
            // Player/CycleAimMode (Z, right stick press), unless a floor pad holds one of its keys.
            if (cycleAimModeAction.WasPressedThisFrame() && !MechInputClaims.IsClaimed(cycleAimModeAction))
                Targeting.CycleMode(gameplayCamera);
        }

        void ResetHardLook()
        {
            lookYaw = lookPitch = 0f;
            lookIdle = lookHold = 0f;
            haveDesired = false;
            cameraTarget = null;
        }

        static float WrapDegrees(float angle) { return ((angle % 360f) + 540f) % 360f - 180f; }

        // After a lock: lowers the pitch limit from where the view is now to the normal one. The mouse keeps
        // turning the view meanwhile; looking up brings the limit down with it.
        void EasePitchLimit(float deltaTime)
        {
            if (!pitchLimitEasing) return;
            float above = Math.Min(orbit.Pitch, orbit.MaxPitch) - orbitMaxPitch;
            above *= (float)Math.Exp(-deltaTime / Math.Max(0.01f, lockEndPitchTime));
            pitchLimitEasing = above > 0.05f;
            orbit.MaxPitch = pitchLimitEasing ? orbitMaxPitch + above : orbitMaxPitch;
            if (orbit.Pitch > orbit.MaxPitch) orbit.Pitch = orbit.MaxPitch;   // here, not by the engine's clamp: that would swallow a slow look up
        }

        // Every frame without a lock, and while dead (UpdateLockCamera does not run then): the mouse and stick
        // turn the view again.
        void ReleaseLockOrbit(float deltaTime)
        {
            if (orbit == null) return;
            if (orbitSensitivity >= 0f) { orbit.Sensitivity = orbitSensitivity; orbit.StickSpeed = orbitStick; orbitSensitivity = -1f; pitchLimitEasing = true; }
            EasePitchLimit(deltaTime);
        }

        void UpdateLockCamera(float deltaTime)
        {
            if (orbit == null)
            {
                pivot = Entity.FindChild("Camera Pivot");
                if (pivot == null || !pivot.HasComponent<CameraOrbit>()) return;
                orbit = pivot.CameraOrbit;
                pivotBaseY = pivot.Transform.Position.Y;
            }
            float response = 1f - (float)Math.Exp(-deltaTime / Math.Max(0.01f, hardLockOrbitResponse));
            bool locked = Targeting.IsHardLocked && !Health.IsDead;
            if (locked)
            {
                // The mouse no longer orbits freely (restored when the lock ends); it looks around the target.
                if (orbitSensitivity < 0f)
                {
                    orbitSensitivity = orbit.Sensitivity; orbitStick = orbit.StickSpeed;
                    if (!pitchLimitEasing) orbitMaxPitch = orbit.MaxPitch;   // else it is still the last lock's, and orbitMaxPitch is right
                    pitchLimitEasing = false;
                }
                orbit.Sensitivity = 0f; orbit.StickSpeed = 0f; orbit.MaxPitch = 80f;

                Vector3 d = Targeting.CurrentTarget.AimPosition - CameraFollowPoint;   // from where the camera follows, so the enemy stays centred while it trails
                float planar = MechMath.Flat(d).Length;
                float targetYaw = planar > 0.001f ? (float)(Math.Atan2(-d.X, -d.Z) * 180.0 / Math.PI) : orbit.Yaw;   // view forward = (-sin, 0, -cos)
                // Raise the view for nearby low targets so the sightline clears the mech.
                float h = hardLockHeight * unityScale;
                float clearance = (float)(Math.Atan2(h - d.Y, Math.Max(0.1f, planar - (body != null ? body.Radius : 1f) - 0.35f)) * 180.0 / Math.PI);
                float basePitch = MechMath.Clamp(Math.Max(hardLockPitch, clearance), 5f, 80f);

                // A new target (switch or recovery): keep the current view and let the offset ease out.
                if (cameraTarget != Targeting.CurrentTarget)
                {
                    if (cameraTarget != null && haveDesired)
                    {
                        lookYaw = WrapDegrees(lastDesiredYaw - targetYaw);
                        lookPitch = lastDesiredPitch - basePitch;
                        lookIdle = Math.Max(lookIdle, hardLookReturnDelay);
                    }
                    else lookYaw = lookPitch = 0f;
                    cameraTarget = Targeting.CurrentTarget;
                }

                // Look offset (the engine's orbit signs: mouse right / stick right = -yaw, mouse down = +pitch).
                Vector2 mouse = GameplayInputActive ? lookAction.ReadVector2() : Vector2.Zero;        // Player/Look: pixels
                Vector2 stick = GameplayInputActive ? lookStickAction.ReadVector2() : Vector2.Zero;   // Player/LookStick: -1 .. 1
                float yawInput = -mouse.X * orbitSensitivity - stick.X * orbitStick * deltaTime;
                float pitchInput = mouse.Y * orbitSensitivity - stick.Y * orbitStick * deltaTime;
                if (Math.Abs(yawInput) + Math.Abs(pitchInput) > 0.01f)
                {
                    float yawLimit = Math.Max(0f, hardLookYawLimit), pitchLimit = Math.Max(0f, hardLookPitchLimit);
                    // Re-based offsets may sit past the limits; input never pushes them further out.
                    lookYaw = MechMath.Clamp(lookYaw + yawInput, Math.Min(-yawLimit, lookYaw), Math.Max(yawLimit, lookYaw));
                    lookPitch = MechMath.Clamp(lookPitch + pitchInput, Math.Min(-pitchLimit, lookPitch), Math.Max(pitchLimit, lookPitch));
                    lookIdle = lookHold = 0f;
                }
                else
                {
                    // Hold the view while a switch waits out its dwell: easing back now would undo a quick
                    // flick, and HardLookAway would end before the new enemy can take over. Only up to
                    // MaxSwitchHold per mouse movement, or enemies taking turns under the centre could hold
                    // the view away from the target for good.
                    if (Targeting.IsSwitchPending && lookHold < MaxSwitchHold) lookHold += deltaTime;
                    else lookIdle += deltaTime;
                    if (lookIdle >= hardLookReturnDelay)
                    {
                        float keep = (float)Math.Exp(-deltaTime / Math.Max(0.01f, hardLookReturnTime));
                        lookYaw *= keep; lookPitch *= keep;
                    }
                }

                float desiredYaw = targetYaw + lookYaw;
                float desiredPitch = MechMath.Clamp(basePitch + lookPitch, 5f, 80f);
                orbit.Yaw = orbit.Yaw + WrapDegrees(desiredYaw - orbit.Yaw) * response;
                orbit.Pitch = orbit.Pitch + (desiredPitch - orbit.Pitch) * response;
                lastDesiredYaw = desiredYaw; lastDesiredPitch = desiredPitch; haveDesired = true;
                lockHeight = MechMath.Lerp(lockHeight, h, response);
            }
            else
            {
                ReleaseLockOrbit(deltaTime);
                ResetHardLook();
                lockHeight = MechMath.Lerp(lockHeight, 0f, response);
            }
            if (pivotLoose) return;   // off the mech: PlaceCameraPivot places it, lockHeight included
            Vector3 p = pivot.Transform.Position;
            pivot.Transform.Position = new Vector3(p.X, pivotBaseY + lockHeight, p.Z);
        }
    }
}
