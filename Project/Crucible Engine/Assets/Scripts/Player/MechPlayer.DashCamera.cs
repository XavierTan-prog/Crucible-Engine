/*************************************************************************
* \file:         MechPlayer.DashCamera.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          23 December 2026
* \version       1.5
* \brief         MechPlayer, part: how a dash looks. The camera trails behind
*                and tilts, and the mech's model leans into the dash with a
*                small hop. Every number is in the Dash Look fold-out on the
*                MechPlayer script and counts at once while the game plays.
*
* \details
*    Three effects, each with its own switch. All off = the camera and the mech
*    exactly as they were before. What a dash does to attacks is in
*    MechPlayer.DashAttacks.cs; its numbers are in the same fold-out.
*
*    1. Camera trail. The camera follows a point that lags behind the mech
*       (MechCameraTrail has the maths), and this script places the Camera
*       Pivot every frame. The engine draws the mech between two physics
*       steps, after scripts have run, so a script cannot know in time how far
*       the mech will move this frame. So the pivot hangs where it hides that:
*         - walking: under the mech, a little behind it. It moves with the mech
*           as drawn. Off the mech it would be one frame late, and the mech
*           would jump on the screen at every frame that takes longer;
*         - in a dash and just after it: off the mech, as a Cinemachine camera
*           in Unity. The camera hardly moves then. Under the mech it would
*           jump along when the dash starts and be pushed back a frame later.
*       The change over is where the camera follows half of the mech's movement
*       (MechCameraTrail.Share).
*
*       What came with being a child has to be done here while it is off:
*         - the mech turning to the camera's yaw (PlayerController's Face
*           Camera, which the engine only does for a pivot under the mech):
*           PlaceCameraPivot;
*         - in Hard Lock the camera looks from the follow point to the enemy
*           and the mech from its own place, so both keep facing it.
*
*    2. Camera tilt: the camera itself rolls a little, by how sideways the
*       dash is. The screen centre stays where it was, so aiming does too.
*
*    3. Mech lean: only the "Mech Visual" entity moves (the parent of every
*       model). The collider, the camera and the hit boxes are on the Player.
*
*    The player's own say: the options menu's Camera Motion (0 to 100) scales the
*    trail, the tilt and the dash's speed zoom (UpdateFov in MechPlayer.cs), on
*    top of the numbers here. At 0 the camera is fixed to the mech, as with
*    Camera Trail off. The lean stays: it moves the model, not the view.
*
*    Swings and the trail: a swing goes the way the mech faces, which is the way
*    the camera looks. With the camera metres to the side, that is a line beside
*    the one the centre dot is on, and the swing misses what the dot is on. So
*    the camera catches up sideways while a swing is under way (SwingCatchUp),
*    and the mech never turns by itself.
*
*    Order in OnUpdate: UpdateDashCamera -> UpdateLockCamera (looks from the
*    follow point, raises the pivot) -> PlaceCameraPivot -> UpdateDashLean ->
*    PlaceCamera (walls, shake, tilt).
*
* \history
*    -v1.0 First version: the dash camera trial.
*    -v1.1 Aim Swings: a swing in a dash turned the mech to the centre dot.
*    -v1.2 Without Aim Swings, the sudden turn looked wrong. The camera catches
*          up for a swing instead.
*    -v1.3 Camera Motion in the options, for players who get motion sick.
*    -v1.4 The camera stays almost fixed to the mech while walking (Walk Trail);
*          that drift, not the dash, was what made them sick.
*    -v1.5 The pivot is off the mech only around a dash: while walking, the mech
*          slipped against the camera on every long frame.
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    /// <summary>The switches and numbers, as one fold-out on the MechPlayer script.</summary>
    [Serializable]
    public sealed class DashLook
    {
        [Header("Camera trail")]
        [Tooltip("On: the camera lags behind the mech, most in a dash. Off: it is fixed to the mech, as before")]
        public bool CameraTrail = true;
        [ShowIf("CameraTrail")] [Range(0f, 1.5f)] [Tooltip("How much of the lag is shown. 0 = none, 1 = as designed")]
        public float TrailStrength = 1f;
        [ShowIf("CameraTrail")] [Min(0f)] [Tooltip("How fast the camera catches up during a dash, per second. Lower = it stays further behind")]
        public float FollowInDash = 0.4f;
        [ShowIf("CameraTrail")] [Range(0f, 1f)] [Tooltip("How much of walking and running the camera lags behind. 0 = it stays fixed to the mech, 1 = it lags as in a dash. High values make some players motion sick. In Hard Lock it is always 0")]
        public float WalkTrail = 0.1f;
        [ShowIf("CameraTrail")] [Min(0f)] [Tooltip("How fast the camera catches up after a dash while walking or running, per second")]
        public float FollowMoving = 2.4f;
        [ShowIf("CameraTrail")] [Min(0f)] [Tooltip("The same while standing still")]
        public float FollowStanding = 3.6f;
        [ShowIf("CameraTrail")] [Min(0.01f)] [Tooltip("Seconds the camera takes to pick up speed again after a dash")]
        public float FollowRegain = 0.5f;
        [ShowIf("CameraTrail")] [Range(0f, 0.9f)] [Tooltip("The mech slides freely to here, then the camera catches up faster. 0 = screen centre, 1 = screen edge")]
        public float EdgeStart = 0.5f;
        [ShowIf("CameraTrail")] [Range(0.1f, 1f)] [Tooltip("The mech never gets past here. 1 = screen edge")]
        public float EdgeEnd = 0.95f;
        [ShowIf("CameraTrail")] [Min(0f)] [Tooltip("Most metres of trail in a dash away from the camera")]
        public float DashAheadLimit = 4f;
        [ShowIf("CameraTrail")] [Min(0f)] [Tooltip("Most metres of trail when walking away from the camera")]
        public float WalkAheadLimit = 1.5f;
        [ShowIf("CameraTrail")] [Min(0f)] [Tooltip("Most metres of trail when moving towards the camera")]
        public float TowardLimit = 1f;
        [ShowIf("CameraTrail")] [Range(0.1f, 2f)] [Tooltip("Hard Lock: the trail stays under this many times the distance to the enemy. Lower = the view swings less close up")]
        public float LockTrailLimit = 0.8f;

        [Header("Camera tilt")]
        [Tooltip("On: the camera rolls into a sideways dash")]
        public bool CameraTilt = true;
        [ShowIf("CameraTilt")] [Range(-15f, 15f)] [Tooltip("Degrees for a dash straight to the side. Negative tilts the other way")]
        public float TiltDegrees = 3.5f;
        [ShowIf("CameraTilt")] [Min(0.01f)] [Tooltip("Seconds to tilt")]
        public float TiltIn = 0.05f;
        [ShowIf("CameraTilt")] [Min(0.01f)] [Tooltip("Seconds to level out")]
        public float TiltOut = 0.28f;

        [Header("Mech lean")]
        [Tooltip("On: the mech's model leans into the dash. Its collider, aim and hits stay where they are")]
        public bool MechLean = true;
        [ShowIf("MechLean")] [Range(0f, 45f)] [Tooltip("Degrees towards the dash")]
        public float LeanDegrees = 16f;
        [ShowIf("MechLean")] [Min(0.01f)] [Tooltip("Seconds to lean in")]
        public float LeanIn = 0.045f;
        [ShowIf("MechLean")] [Min(0.01f)] [Tooltip("Seconds to straighten up")]
        public float LeanOut = 0.09f;
        [ShowIf("MechLean")] [Min(0f)] [Tooltip("Metres the model hops in a dash from the ground. 0 = no hop")]
        public float HopHeight = 0.4f;
        [ShowIf("MechLean")] [Min(0.05f)] [Tooltip("Seconds the hop takes")]
        public float HopSeconds = 0.34f;
        [ShowIf("MechLean")] [Tooltip("On: outside Hard Lock the model also turns towards a dash to the front or side, unless it is attacking")]
        public bool TurnIntoDash = true;

        [Header("Attacks in a dash")]
        [Min(0f)] [Tooltip("Seconds after a dash before a melee attack can start; none can start in the dash itself. A click a little early is kept and starts when this is over")]
        public float MeleeRecovery = 0.3f;
        [Min(0f)] [Tooltip("The sword or mace combo goes on if the next swing starts within this many seconds after a dash. 0 = a dash ends the combo. The Spinner's mace combo always starts over")]
        public float ComboKeep = 1f;
        [Min(0f)] [Tooltip("A ranged weapon fired this many seconds before a dash, or in it, keeps the model facing the way it does instead of turning into the dash. 0 = it always turns")]
        public float KeepFacing = 0.5f;
        [ShowIf("CameraTrail")] [Tooltip("On: the camera catches up sideways when a swing starts, so that it hits what the centre dot is on. Off: it goes on trailing, and the swing can miss beside the dot")]
        public bool CatchUpForSwings = true;
        [ShowIf("CatchUpForSwings")] [Min(0.05f)] [Tooltip("Seconds that takes. The quickest sword or mace swing hits 0.4 s after the click. The punchy arm, spear, scythe, hammer and supersword hit right at the click, so for that hit it does nothing")]
        public float CatchUpSeconds = 0.35f;
        [ShowIf("CatchUpForSwings")] [Tooltip("On: with a melee weapon equipped the camera also catches up right after every dash, before any click, so the dot no longer slides away from what you click on. The camera then trails for a shorter time")]
        public bool CatchUpAfterDash = false;
    }

    public sealed partial class MechPlayer
    {
        public DashLook dashLook = new DashLook();
        public string mechVisualName = "Mech Visual";   // the entity all the models hang under: the lean moves only this

        // --- for QA and debugging ------------------------------------------------------------ //
        /// <summary>Metres from the point the camera follows to the mech.</summary>
        public Vector3 CameraTrailOffset { get { return cameraTrail; } }
        /// <summary>The camera's roll in degrees.</summary>
        public float CameraTiltAngle { get { return cameraTilt; } }
        /// <summary>The model's lean, 0 to 1, along the dash.</summary>
        public Vector3 DashLean { get { return dashLean; } }
        /// <summary>Degrees the mech faces away from the camera's direction (Hard Lock).</summary>
        public float FaceOffset { get { return faceOffset; } }
        /// <summary>How far the camera has caught up sideways for a swing, 0 to 1.</summary>
        public float SwingCatchUpShare { get { return MechMath.SmoothStep01(swingCatchUp); } }

        const float TeleportSpeed = 90f;    // m/s: the mech never moves this fast by itself (a dash is 40)
        const float HipHeight = 1.4f;       // metres above the feet: the lean turns about the hips, so the legs swing back as the body goes forward
        const float LooseShare = 0.5f;      // of the mech's movement: the pivot is off the mech while the camera lags behind more than this
        const float MaxTurnAngle = 120f;    // degrees: a dash further round than this is backwards, and the model leaps backwards

        readonly MechCameraTrail trail = new MechCameraTrail();
        bool trailOn;                     // PlaceCameraPivot places the Camera Pivot, on the mech or off it
        bool pivotLoose;                    // the Camera Pivot is off the mech: around a dash, and after death
        Vector3 handOver;                   // metres still to ease out after the pivot went under the mech or off it (HangCameraPivot)
        float trailSeconds;                 // last frame's length
        bool trailFromKnown;
        Vector3 trailFrom;                  // where the mech was last frame, only to measure this frame's movement
        Vector3 cameraTrail;                // the trail as shown: strength, Hard Lock and walls applied
        float lockTighten;                  // 1 / the Hard Lock trail limit in metres; 0 = no limit
        float viewYaw, viewPitch;           // the angles this frame is drawn with
        PlayerController cameraFacer;       // only for its Face Camera setting (EngineFacesCamera)
        float faceOffset;                   // degrees the mech's facing differs from the view's

        float swingCatchUp;                 // 0..1, evenly in time (SwingCatchUpShare eases it)

        float cameraTilt;
        Quaternion cameraRestRotation = Quaternion.Identity;

        Entity mechVisual;
        bool mechVisualLooked, mechVisualMoved, wasDashing;
        Vector3 visualRest;
        Quaternion visualRestRotation;
        Vector3 dashLean;                   // world direction x amount (0..1), so a dash in a new direction swings over smoothly
        float dashTurn;                     // degrees the model is turned towards the dash
        float hopAge = float.PositiveInfinity;

        // The options menu's Camera Motion, 0..1. Read every frame, so moving the slider counts at once.
        static float CameraMotion { get { return QualitySettings.CameraMotion; } }

        /// <summary>The point on the mech's level the camera follows: the mech itself without a trail.</summary>
        Vector3 CameraFollowPoint { get { return followsWreck ? wreckFollow : Transform.WorldPosition - cameraTrail; } }   // dead: MechPlayer.Wreck.cs

        // The share of the way to go this frame so that 95% of it is done after "seconds", at any frame rate.
        static float EaseShare(float seconds, float deltaTime) { return MechMath.Damp(3f / Math.Max(0.01f, seconds), deltaTime); }

        // The orbit's yaw as directions along the ground (view forward = (-sin, 0, -cos), as in UpdateLockCamera).
        static void YawAxes(float yaw, out Vector3 right, out Vector3 ahead)
        {
            double radians = yaw * Math.PI / 180.0;
            float sin = (float)Math.Sin(radians), cos = (float)Math.Cos(radians);
            right = new Vector3(cos, 0f, -sin);
            ahead = new Vector3(-sin, 0f, -cos);
        }

        static float YawTowards(Vector3 direction) { return (float)(Math.Atan2(-direction.X, -direction.Z) * 180.0 / Math.PI); }

        // ---------------------------------------------------------------------------- //
        // Camera trail
        // ---------------------------------------------------------------------------- //

        // Before UpdateLockCamera, which looks from the follow point worked out here.
        void UpdateDashCamera(float deltaTime)
        {
            if (orbit == null || pivot == null || !pivot.IsAlive) return;   // UpdateLockCamera finds them on the first frame
            if (followsWreck) ResetCameraTrail();   // alive again without a respawn (the debug heal key): back to the mech
            ReadViewAngles();
            float strength = dashLook != null && dashLook.CameraTrail ? dashLook.TrailStrength : 0f;
            float motion = CameraMotion;
            if (strength <= 0f || motion <= 0f) { AttachCameraPivot(); return; }
            if (!trailOn) { trailOn = true; ResetCameraTrail(); }

            Vector3 at = Transform.WorldPosition;
            Vector3 step = trailFromKnown ? at - trailFrom : Vector3.Zero;
            Vector3 moved = MechMath.Flat(step);
            trailFrom = at;
            trailFromKnown = true;
            // Moved by something other than its legs (a level placing it): the camera jumps along, as it always did.
            if (moved.Length > Math.Max(3f, TeleportSpeed * deltaTime)) { trail.Reset(); moved = step = handOver = Vector3.Zero; }

            bool locked = Targeting.IsHardLocked && !Health.IsDead;
            trail.DashFollow = dashLook.FollowInDash;     // Inspector changes apply live
            trail.MoveFollow = dashLook.FollowMoving;
            // Under the mech the engine turns the mech to the view, not to the enemy. Without a trail that is the same.
            trail.WalkShare = locked ? 0f : dashLook.WalkTrail;
            trail.StandFollow = dashLook.FollowStanding;
            trail.RegainSeconds = dashLook.FollowRegain;
            trail.EdgeStart = dashLook.EdgeStart;
            trail.EdgeEnd = dashLook.EdgeEnd;
            trail.DashAheadLimit = dashLook.DashAheadLimit;
            trail.WalkAheadLimit = dashLook.WalkAheadLimit;
            trail.TowardLimit = dashLook.TowardLimit;

            // How much of the world fits on the screen beside the mech. The camera's distance is this moment's,
            // not the authored 9 m: pulled in by a wall it sees less, and the trail has to shrink with it.
            float scale = Math.Max(0.01f, Math.Abs(Transform.Scale.Y));   // the tutorial's mech is smaller, and its camera nearer
            Vector3 boom = cameraRestKnown ? gameplayCamera.Entity.Transform.Position * scale : new Vector3(0f, 0f, 9f * scale);
            Vector2 screen = Camera.ScreenSize;
            float aspect = screen.Y > 0f ? screen.X / screen.Y : 16f / 9f;
            float halfWidth = Math.Max(0.5f, boom.Z) * aspect
                            * (float)Math.Tan(MechMath.Clamp(baseFov > 0f ? baseFov : 60f, 1f, 170f) * 0.5f * Math.PI / 180.0);

            Vector3 right, ahead;
            YawAxes(viewYaw, out right, out ahead);
            bool moving = MechMath.Flat(Velocity).Length > 0.5f;
            // moved is last frame's. Off the mech the camera is a frame late as a whole, so that fits. Under the mech it needs
            // this frame's: as far as at the same speed, or the trail would twitch whenever a frame takes longer than the last.
            if (!pivotLoose && !IsQuickBoosting && trailSeconds > 0f) moved = moved * (deltaTime / trailSeconds);
            trailSeconds = deltaTime;
            trail.Step(moved, IsQuickBoosting, moving, right, ahead, boom.X, halfWidth, strength, deltaTime);
            Vector3 shown = trail.Gap * strength;
            HangCameraPivot(step, deltaTime);

            // Hard Lock looks from the follow point to the enemy, so a long trail beside a near one would spin
            // the view. The limit bends the length (tanh) instead of cutting it, and eases in and out, because
            // the distance jumps when the lock moves to another enemy.
            float tighten = 0f;
            if (locked)
            {
                float away = MechMath.Flat(Targeting.CurrentTarget.AimPosition - at).Length;
                tighten = 1f / Math.Max(0.2f, away * Math.Max(0.1f, dashLook.LockTrailLimit));
            }
            lockTighten += (tighten - lockTighten) * EaseShare(0.3f, deltaTime);
            float length = shown.Length;
            if (length * lockTighten > 1e-3f) shown = shown * ((float)Math.Tanh(length * lockTighten) / (length * lockTighten));

            shown = SwingCatchUp(shown, right, boom.X, locked, deltaTime);

            // The options' Camera Motion scales the finished trail, not the strength above: the limits in Step and in
            // Hard Lock are metres on the screen, so they would give a weaker trail more room, and half would not be half.
            shown = shown * motion + handOver;

            // The follow point must not end up inside or behind a wall: the camera's own check starts from it.
            if (avoidObstacles && shown.Length > 0.05f)
            {
                Vector3 root = at + Vector3.Up * ((pivotBaseY + lockHeight) * scale);
                cameraObstacles.CameraRadius = cameraRadius;
                float clear = cameraObstacles.ClearShare(root, root - shown, gameplayCamera, Entity);
                if (clear < 1f) { trail.Shorten(clear); handOver = handOver * clear; shown = shown * clear; }
            }
            cameraTrail = shown;

            // In Hard Lock the mech faces the enemy from where it stands, not from where the camera follows.
            if (!pivotLoose) { faceOffset = 0f; return; }   // the engine turns it
            float offset = 0f;
            if (locked)
            {
                Vector3 aim = Targeting.CurrentTarget.AimPosition;
                Vector3 fromMech = MechMath.Flat(aim - at), fromFollow = MechMath.Flat(aim - at + shown);
                if (fromMech.Length > 0.1f && fromFollow.Length > 0.1f)
                    offset = WrapDegrees(YawTowards(fromMech) - YawTowards(fromFollow));
            }
            // Eased only when the lock ends or changes; the 0.12 s of UpdateLockCamera is about the same.
            faceOffset += WrapDegrees(offset - faceOffset) * EaseShare(0.2f, deltaTime);
        }

        // Before anything changes them: Hard Lock turns the orbit for the NEXT frame.
        void ReadViewAngles() { viewYaw = orbit.Yaw; viewPitch = orbit.Pitch; }

        // Under the mech or off it (the file header says why). step: the mech's last movement.
        void HangCameraPivot(Vector3 step, float deltaTime)
        {
            handOver = handOver * (1f - EaseShare(1f, deltaTime));
            // Under the mech this script counts on the engine turning the mech to the view.
            bool under = !IsQuickBoosting && trail.Share < LooseShare && EngineFacesCamera();
            if (under != pivotLoose) return;          // it hangs where it should
            // Under the mech the camera is one frame of movement further on than off it. handOver takes that back, so that
            // nothing jumps, and eases it out.
            if (!under)
            {
                if (LoosenCameraPivot()) handOver -= step;
                return;
            }
            // In Hard Lock the mech must face the view already, or it would turn there in one frame.
            if (Math.Abs(faceOffset) > 0.5f || !pivot.Transform.SetParent(Entity, true)) return;
            pivotLoose = false;
            pivot.Transform.Rotation = ViewPitch();   // the engine worked out this frame's for a pivot off the mech
            handOver += step;
        }

        // Off the mech, to be placed in the world. The engine worked out this frame's rotation for a pivot under it.
        bool LoosenCameraPivot()
        {
            if (pivotLoose) return true;
            if (!pivot.Transform.SetParent(null, true)) return false;
            pivotLoose = true;
            pivot.Transform.WorldRotation = Quaternion.AngleAxis(viewYaw, Vector3.Up) * ViewPitch();
            return true;
        }

        // As the engine does it (LocalPlayerInputSystem): + pitch looks down.
        Quaternion ViewPitch() { return Quaternion.AngleAxis(-viewPitch, new Vector3(1f, 0f, 0f)); }

        // A melee attack is under way, from the click (kept ones too) until the next can start.
        bool MeleeUnderWay
        {
            get
            {
                return bufferedMelee != null || pendingMelee.Count > 0 || meleeWeapon != null || punchWeapon != null || maceCombo.Running || dualMove != null
                    || (bodyMoveWeapon != null && bodyMoveWeapon.IsMelee && bodyClock < bodyMoveFreeAt);
            }
        }

        // CatchUpAfterDash: the recovery after a dash, for a mech that has something to swing.
        bool AfterDashWithMelee
        {
            get
            {
                if (!dashLook.CatchUpAfterDash || bodyClock >= meleeFreeAt) return false;
                foreach (MechWeapon weapon in Weapons) if (weapon != null && weapon.IsMelee) return true;
                return false;
            }
        }

        // The trail with its sideways part taken in while a swing is under way. Only that part puts the dot's line
        // beside the mech; the trail ahead stays. Not in a dash (a swing kept for after it must not spoil its look), and
        // not in Hard Lock, where the mech faces its enemy itself.
        // shoulder: how far right of the mech the camera sits without a trail.
        Vector3 SwingCatchUp(Vector3 shown, Vector3 right, float shoulder, bool locked, float deltaTime)
        {
            bool wanted = dashLook.CatchUpForSwings && (MeleeUnderWay || AfterDashWithMelee) && !locked && !IsQuickBoosting && !Health.IsDead;
            if (!wanted && swingCatchUp <= 0f) return shown;
            if (wanted) swingCatchUp = Math.Min(1f, swingCatchUp + deltaTime / Math.Max(0.05f, dashLook.CatchUpSeconds));

            // Between the mech's usual place on the screen (0) and the screen's centre (shoulder) the dot's line is at most
            // the shoulder's 1.4 m beside the mech, well inside a swing. Only what goes past that is taken in.
            float side = Vector3.Dot(shown, right);
            float past = side - MechMath.Clamp(side, Math.Min(0f, shoulder), Math.Max(0f, shoulder));
            float taken = past * SwingCatchUpShare;
            shown = shown - right * taken;
            if (wanted) return shown;
            // Over: the real trail is cut down to what is shown, so the camera goes on from where it is and trails
            // again as the mech moves. Keeping the old gap would pull the camera back to the side.
            if (taken != 0f) trail.ShortenSide(right, 1f - taken / side);
            swingCatchUp = 0f;
            return shown;
        }

        // After UpdateLockCamera, which works out lockHeight.
        void PlaceCameraPivot()
        {
            if ((!trailOn && !pivotLoose) || !pivot.IsAlive) return;
            float scale = Math.Max(0.01f, Math.Abs(Transform.Scale.Y));
            if (EngineFacesCamera()) Transform.WorldRotation = DrawnFacing();   // first: under the mech the pivot turns with it
            Vector3 height = Vector3.Up * (pivotBaseY + lockHeight);
            if (pivotLoose) pivot.Transform.WorldPosition = CameraFollowPoint + height * scale;
            else pivot.Transform.Position = height - DrawnFacing().Inverse * cameraTrail * (1f / scale);
        }

        // PlayerController's Face Camera. The component is switched off (OnCreate), but the engine turns the
        // mech to the camera all the same, every frame after scripts, as long as the pivot is under the mech.
        bool EngineFacesCamera()
        {
            if (cameraFacer == null) cameraFacer = GetComponent<PlayerController>();
            return cameraFacer != null && cameraFacer.FaceCamera;
        }

        // The mech's rotation as this frame will be drawn. Transform.WorldRotation is not it yet: Tick has just
        // turned it a little towards the movement, which the engine (or PlaceCameraPivot) then overrules.
        Quaternion DrawnFacing()
        {
            if (orbit == null || !EngineFacesCamera()) return Transform.WorldRotation;
            return Quaternion.AngleAxis(viewYaw + (pivotLoose ? faceOffset : 0f), Vector3.Up);
        }

        // The trail was switched off (or this script ends): the pivot goes back under the mech, where the scene had it.
        void AttachCameraPivot()
        {
            if (!trailOn && !pivotLoose) return;
            if (pivot != null && pivot.IsAlive && (!pivotLoose || pivot.Transform.SetParent(Entity, true)))
                pivot.Transform.Position = new Vector3(0f, pivotBaseY + lockHeight, 0f);
            pivotLoose = trailOn = false;
            ResetCameraTrail();
        }

        void ResetCameraTrail()
        {
            trail.Reset();
            trailFromKnown = false;
            cameraTrail = handOver = Vector3.Zero;
            lockTighten = faceOffset = 0f;
            swingCatchUp = 0f;
            followsWreck = false;
        }

        // Respawn, after it has moved the mech: nothing of the last life's dash is left on screen.
        void ResetDashLook()
        {
            ResetCameraTrail();
            StraightenMech();
            LevelCamera();
            if (orbit != null) ReadViewAngles();
            PlaceCameraPivot();
        }

        // ---------------------------------------------------------------------------- //
        // Camera tilt
        // ---------------------------------------------------------------------------- //

        // PlaceCamera calls it: the camera's rotation, next to its position.
        void UpdateDashTilt(Transform view, float deltaTime)
        {
            float wanted = 0f;
            if (dashLook != null && dashLook.CameraTilt && IsQuickBoosting && !Health.IsDead && orbit != null)
            {
                Vector3 right, ahead;
                YawAxes(viewYaw, out right, out ahead);
                // Times the dash's own speed curve, so it starts to level out as the dash slows down.
                float speed = MechMath.Clamp01(planarVelocity.Length / Math.Max(0.1f, quickBoostPeakSpeed));
                wanted = dashLook.TiltDegrees * CameraMotion * Vector3.Dot(quickBoostDirection, right) * speed;
            }
            if (wanted == 0f && cameraTilt == 0f) return;   // level and staying level: leave the camera alone
            float seconds = dashLook == null ? 0.28f : Math.Abs(wanted) > Math.Abs(cameraTilt) ? dashLook.TiltIn : dashLook.TiltOut;
            cameraTilt += (wanted - cameraTilt) * EaseShare(seconds, deltaTime);
            if (wanted == 0f && Math.Abs(cameraTilt) < 0.01f) cameraTilt = 0f;
            // About the camera's own Z, which points back at the player: + rolls the camera anticlockwise, and the
            // picture clockwise. A dash to the left is negative, so the horizon's left end drops.
            view.Rotation = cameraRestRotation * Quaternion.AngleAxis(cameraTilt, new Vector3(0f, 0f, 1f));
        }

        // Level at once: a respawn, or the end of this script.
        void LevelCamera()
        {
            if (cameraTilt != 0f && gameplayCamera != null && gameplayCamera.Entity.IsAlive)
                gameplayCamera.Entity.Transform.Rotation = cameraRestRotation;
            cameraTilt = 0f;
        }

        // ---------------------------------------------------------------------------- //
        // Mech lean
        // ---------------------------------------------------------------------------- //

        void UpdateDashLean(float deltaTime)
        {
            if (!mechVisualLooked)
            {
                mechVisualLooked = true;
                mechVisual = string.IsNullOrEmpty(mechVisualName) ? null : Entity.FindChild(mechVisualName);
                if (mechVisual != null) { visualRest = mechVisual.Transform.Position; visualRestRotation = mechVisual.Transform.Rotation; }
                else Log.Warning("MechPlayer: no '" + mechVisualName + "' under the mech, so it cannot lean into a dash.");
            }
            bool dashing = IsQuickBoosting;
            bool started = dashing && !wasDashing;
            wasDashing = dashing;
            if (mechVisual == null || !mechVisual.IsAlive) return;
            if (dashLook == null || !dashLook.MechLean) { StraightenMech(); return; }

            // Straightens over the dash's last part, where walking blends back in, so it is upright when the dash ends.
            bool leaning = dashing && QuickBoostProgress < quickBoostExitBlendStart;
            Vector3 lean = leaning ? quickBoostDirection : Vector3.Zero;
            dashLean = dashLean + (lean - dashLean) * EaseShare(leaning ? dashLook.LeanIn : dashLook.LeanOut, deltaTime);

            // An air dash has no ground to hop from.
            if (started) hopAge = IsGrounded ? 0f : float.PositiveInfinity;
            else if (!MechHitStop.IsFrozen(Entity)) hopAge += deltaTime;   // a hit stop holds the mech in the air too
            float hopSeconds = Math.Max(0.05f, dashLook.HopSeconds);
            float hop = hopAge < hopSeconds ? dashLook.HopHeight * (float)Math.Sin(Math.PI * hopAge / hopSeconds) : 0f;

            // The dash as seen from the mech, which itself faces the camera or the locked enemy.
            Quaternion toMech = DrawnFacing().Inverse;
            float turn = 0f;
            UpdateDashFacing(started);   // MechPlayer.DashAttacks.cs
            if (dashing && dashKeepsFacing && !Targeting.IsHardLocked) turn = dashTurn;   // as it is now, part of the way round too
            else if (dashing && dashLook.TurnIntoDash && !Targeting.IsHardLocked && TorsoFreeForRunSwing())
            {
                float angle = YawTowards(toMech * quickBoostDirection);
                if (Math.Abs(angle) <= MaxTurnAngle) turn = angle;
            }
            dashTurn += (turn - dashTurn) * MechMath.Damp(rotationSharpness, deltaTime);

            float amount = Math.Min(1f, dashLean.Length);
            if (!dashing && amount < 0.002f && Math.Abs(dashTurn) < 0.1f && hop <= 0f) { StraightenMech(); return; }

            Quaternion tip = Quaternion.Identity;
            if (amount > 0.002f)
            {
                // Up x direction is the axis that tips "up" towards the direction.
                Vector3 axis = Vector3.Cross(Vector3.Up, (toMech * dashLean).Normalized);
                tip = Quaternion.AngleAxis(dashLook.LeanDegrees * amount, axis);
            }
            // Tipped about the hips, not the feet: the hips stay put, and the feet trail behind.
            Vector3 hips = visualRest + Vector3.Up * HipHeight;
            mechVisual.Transform.Position = hips + tip * (visualRest - hips) + Vector3.Up * hop;
            mechVisual.Transform.Rotation = tip * Quaternion.AngleAxis(dashTurn, Vector3.Up) * visualRestRotation;
            mechVisualMoved = true;
        }

        // Upright at once: the lean is switched off or over, a respawn, or death (the wreck copies the models' pose).
        void StraightenMech()
        {
            dashLean = Vector3.Zero;
            dashTurn = 0f;
            hopAge = float.PositiveInfinity;
            if (!mechVisualMoved) return;
            mechVisualMoved = false;
            if (mechVisual == null || !mechVisual.IsAlive) return;
            mechVisual.Transform.Position = visualRest;
            mechVisual.Transform.Rotation = visualRestRotation;
        }

        // OnDestroy: a script reloaded during Play finds the mech and its camera as the scene had them.
        void EndDashLook()
        {
            StraightenMech();
            AttachCameraPivot();
            LevelCamera();
        }
    }
}
