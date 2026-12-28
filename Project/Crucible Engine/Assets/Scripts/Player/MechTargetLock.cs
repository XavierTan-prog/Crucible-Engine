/*************************************************************************
* \file:         MechTargetLock.cs
* \author:       Tok Duan Jie Nelson
* \par:          Email: t.duanjienelson@digipen.edu
* \date          8 November 2026
* \version       3.0
* \brief         Target selection for the three aim modes. Port of Unity's
*                MechTargetLockController (LockMode NoLockOn /
*                FreeCameraLockOn / CameraLockOn), with Crucible's own
*                picking rules:
*
*                - Free Aim: no target. Weapons aim at the screen centre.
*                - Soft Lock: the camera stays free. The enemy nearest the
*                  screen centre is the target, judged again every frame, so
*                  the lock follows where the player looks. An enemy the
*                  centre ray touches comes first. Nobody inside the lock
*                  circle (AutoAimRadius, wider up close) means no target:
*                  weapons aim at the screen centre.
*                - Hard Lock: the camera follows the target (MechPlayer). The
*                  target only changes when the player rests the screen centre
*                  on another enemy: MechPlayer lets the mouse add a bounded
*                  look offset on top of the camera tracking, and the camera
*                  then follows the new one. Only while the player holds the
*                  view away (HardLookAway): the camera rests its own target a
*                  little off centre, so an enemy walking under the centre
*                  would otherwise take the lock. (Unity used a mouse flick toward
*                  a screen direction instead. That was dropped at the design
*                  owner's request.)
*
* \details
*    A plain object owned by MechPlayer (one script per entity). Candidates
*    are the damageable targets in MechCombatTargets. Valid means: alive,
*    switched on, registered, not the player, inside LockRange and in front
*    of the camera inside the screen (minus ScreenPadding for a new pick).
*
*    Stability (hysteresis), all tunable from MechPlayer's Inspector fields:
*      - soft lock: another enemy must be SwitchMargin nearer the centre than
*        the current target, for SwitchDwellSeconds, before it takes over, so
*        two enemies side by side cannot make the selection flicker;
*      - hard lock: another enemy must stay under the centre that long;
*      - the current target wins while it is under the centre itself;
*      - soft lock drops its target only once it leaves KeepRadiusScale x the
*        lock circle, a little outside where it could have been picked;
*      - a dead, destroyed, unregistered or out-of-range target is dropped at
*        once (hard lock then recovers the nearest visible enemy by world
*        distance, as Unity did, leaving out those nearer than
*        HardPickMinRange: the camera would have to look straight down; a
*        soft lock target that near is not carried into hard lock either).
*
*    Walls (level geometry, the NonMoving layer), both lock modes: a new target
*    needs a clear line from the camera. One already picked is kept for
*    HiddenKeepSeconds after it goes behind a wall, so a passing pillar does
*    not break the lock. A tree trunk in the way does not hide an enemy, but
*    shots would hit it: an enemy behind one is picked only when nobody is in
*    the clear, and after HiddenKeepSeconds soft lock gives it up for anyone in
*    the clear inside the circle. Leaves have no collider, so neither the lock
*    nor a shot notices them.
*
*    A search tests at most MaxWallRays enemies a frame. With nothing selected,
*    a longer one carries on next frame, and after one that found nobody the
*    next waits EmptySearchWait.
*
*    v2.0  Three explicit modes (F cycles them, as Unity), dwell hysteresis,
*          hard-lock switching through the shared cursor.
*    v3.0  Soft lock prefers the screen centre; no locking through walls; one
*          pass over the enemies per search (Hugo).
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    /// <summary>Unity's LockMode order: NoLockOn, FreeCameraLockOn, CameraLockOn.</summary>
    public enum MechAimMode { FreeAim = 0, SoftLock = 1, HardLock = 2 }

    public sealed class MechTargetLock
    {
        // Screen distances are fractions of the smaller screen side (0.05 = 54 px at 1080p).
        public float LockRange = 60f;              // metres (Unity's value)
        public float ScreenPadding = 0.04f;        // viewport fraction; acquisition only
        public float TargetSwitchRadius = 0.025f;  // this near the centre counts as under it
        public float AutoAimRadius = 0.3f;         // soft lock circle
        public float CloseAimRadius = 0.4f;        // the circle for enemies within CloseRange: right in front of the mech they show far off-centre
        public float CloseRange = 8f;              // metres from the mech
        // Crucible hysteresis (MechPlayer copies its Inspector fields here every frame).
        public float SwitchDwellSeconds = 0.12f;   // another enemy must stay the better one this long
        public float KeepRadiusScale = 1.15f;      // soft lock keeps its target out to this x the lock circle
        public float SwitchMargin = 0.05f;         // soft lock: how much nearer the centre another enemy must be
        public float DistanceWeight = 0.1f;        // soft lock: what an enemy at LockRange adds to its score. 0 = centre only
        public float HiddenKeepSeconds = 1.5f;     // a target behind a wall is kept this long
        public float HardPickMinRange = 3.5f;      // hard lock never picks by itself an enemy nearer than this (metres, on the ground)
        /// <summary>Hard lock: the player is holding the view away from the target. MechPlayer sets it every frame.</summary>
        public bool HardLookAway;

        const int MaxWallRays = 32;                // enemies a search tests per frame. Each takes one ray, plus one per trunk in the way
        const int MaxTrunks = 3;                   // trees a wall ray looks past before it gives up
        const float EmptySearchWait = 0.1f;        // nothing selected: seconds until the next search after one that found nobody
        static readonly int WallMask = LayerMask.GetMask(PhysicsLayer.NonMoving);

        /// <summary>The selected enemy (null = none). The setter is private: QA sets it by reflection.</summary>
        public MechCombatTargets.Target CurrentTarget { get; private set; }
        public MechAimMode Mode { get; private set; }
        public bool IsFreeAim { get { return Mode == MechAimMode.FreeAim; } }
        public bool IsSoftLock { get { return Mode == MechAimMode.SoftLock; } }
        public bool IsHardLockMode { get { return Mode == MechAimMode.HardLock; } }
        public bool IsHardLocked { get { return IsHardLockMode && IsTargetInRange(CurrentTarget); } }
        /// <summary>The valid enemy the centre ray touches this frame (null = none).</summary>
        public MechCombatTargets.Target CursorTarget { get; private set; }
        /// <summary>
        /// Another enemy is waiting out SwitchDwellSeconds to take over. MechPlayer holds the hard-lock look
        /// offset meanwhile (for a limited time per mouse movement), so a quick flick onto it is not undone
        /// by the view easing back first.
        /// </summary>
        public bool IsSwitchPending { get { return pendingTarget != null; } }
        /// <summary>Every change of CurrentTarget, for QA and presentation.</summary>
        public int TargetChanges { get; private set; }

        public event Action<bool> HardLockChanged;
        public event Action<MechAimMode> ModeChanged;
        /// <summary>(previous, next) whenever the selection changes.</summary>
        public event Action<MechCombatTargets.Target, MechCombatTargets.Target> TargetChanged;

        /// <summary>What stands between the camera and an enemy.</summary>
        enum Sight { Clear, BehindTree, Hidden }

        struct Candidate { public MechCombatTargets.Target Target; public float Score; }   // lowest score = best

        MechAimMode rememberedLockMode = MechAimMode.SoftLock;
        MechCombatTargets.Target pendingTarget;   // waiting out SwitchDwellSeconds
        float pendingTime;
        float hiddenTime;                         // seconds the current target has been behind a wall
        float coveredTime;                        // the same, counting tree trunks as well
        float searchWait;                         // seconds until the next search may run
        int searchFrom;                           // where a search that ran out of rays carries on
        Vector3 eye;                              // the camera's position this frame
        readonly List<Candidate> candidates = new List<Candidate>();   // reused by every search
        static readonly Comparison<Candidate> ByScore = (a, b) => a.Score.CompareTo(b.Score);
        readonly Entity owner;

        /// <summary>MechPlayer's: the camera looks past small obstacles behind the mech, and so must the rays here. Null = they stop at everything.</summary>
        public MechCameraObstacles CameraObstacles;

        bool Cast(Vector3 from, Vector3 direction, out RaycastHit hit, float length, int layerMask)
        {
            return CameraObstacles != null ? CameraObstacles.Look(from, direction, out hit, length, layerMask, OwnerPosition, owner)
                                           : Physics.Raycast(from, direction, out hit, length, layerMask, owner);
        }

        public MechTargetLock(Entity owner) { this.owner = owner; Mode = MechAimMode.SoftLock; }

        Vector3 OwnerPosition { get { return owner.Transform.WorldPosition; } }

        // ---------------------------------------------------------------------------- //
        // Modes
        // ---------------------------------------------------------------------------- //

        /// <summary>Z: Free Aim -> Soft Lock -> Hard Lock -> Free Aim (Unity's CycleLockMode).</summary>
        public void CycleMode(Camera camera)
        {
            SetMode((MechAimMode)(((int)Mode + 1) % 3), camera);
        }

        public void SetMode(MechAimMode mode, Camera camera)
        {
            if (mode == Mode) return;
            bool wasHard = IsHardLockMode;
            Mode = mode;
            ResetDwell();
            ResetSearch();
            if (mode == MechAimMode.FreeAim) SetTarget(null);
            else
            {
                rememberedLockMode = mode;
                // Keep a visible selection: entering hard lock must not silently choose another
                // enemy, and soft lock judges it again every frame anyway. Except one at the mech's
                // feet the player is not aiming at: the hard-lock camera would look straight down.
                if (camera == null || !IsValidTarget(CurrentTarget, camera)
                    || (IsHardLockMode && AtFeet(CurrentTarget) && FindCursorTarget(camera) != CurrentTarget))
                    AcquireNew(camera);
            }
            if (wasHard != IsHardLockMode && HardLockChanged != null) HardLockChanged(IsHardLockMode);
            if (ModeChanged != null) ModeChanged(mode);
        }

        /// <summary>Soft <-> hard (Unity's ToggleHardLock). From Free Aim it enters hard lock.</summary>
        public void ToggleHardLock(Camera camera)
        {
            SetMode(IsHardLockMode ? MechAimMode.SoftLock : MechAimMode.HardLock, camera);
        }

        public void EnterFreeAim() { SetMode(MechAimMode.FreeAim, null); }

        /// <summary>Back to the last lock mode used (Unity's ResumeTargeting).</summary>
        public void ResumeTargeting(Camera camera)
        {
            if (IsFreeAim) SetMode(rememberedLockMode, camera);
        }

        /// <summary>Forget the selection but keep the mode (respawn, scene change).</summary>
        public void ClearTarget()
        {
            ResetDwell();
            SetTarget(null);
        }

        // ---------------------------------------------------------------------------- //
        // Per frame
        // ---------------------------------------------------------------------------- //

        /// <summary>Once per frame after the camera moved: keep, switch or re-pick the target.</summary>
        public void Update(Camera camera, float deltaTime)
        {
            if (IsFreeAim || camera == null) { CursorTarget = null; ResetDwell(); return; }

            // A destroyed, dead, unregistered or out-of-range lock is dropped before anything else.
            if (CurrentTarget != null && !IsTargetInRange(CurrentTarget)) SetTarget(null);

            Vector2 size = Camera.ScreenSize;
            if (size.X <= 0f || size.Y <= 0f) { ResetDwell(); return; }
            deltaTime = Math.Max(0f, deltaTime);
            searchWait -= deltaTime;
            CursorTarget = FindCursorTarget(camera);

            float offCentre = 0f, score = 0f;
            if (CurrentTarget != null && !KeepsTarget(camera, size, deltaTime, out offCentre, out score)) SetTarget(null);
            if (CurrentTarget == null)
            {
                // Nothing selected: take the best enemy at once, no dwell.
                ResetDwell();
                SetTarget(CursorTarget ?? Search(camera, size, float.MaxValue));
                return;
            }

            MechCombatTargets.Target better = FindBetter(camera, size, offCentre, score);
            if (better == null) { ResetDwell(); return; }
            // Hard lock: one and the same enemy must stay under the centre. Soft lock only asks that the
            // current target stays beaten: in a crowd the best enemy changes often, and starting over
            // each time would hold on to one the player has long looked away from.
            if (IsHardLockMode && better != pendingTarget) pendingTime = 0f;
            pendingTarget = better;
            pendingTime += deltaTime;
            if (pendingTime + 1e-5f < Math.Max(0f, SwitchDwellSeconds)) return;
            ResetDwell();
            SetTarget(better);
        }

        void ResetDwell() { pendingTarget = null; pendingTime = 0f; }
        void ResetSearch() { searchWait = 0f; searchFrom = 0; }

        void SetTarget(MechCombatTargets.Target next)
        {
            if (ReferenceEquals(CurrentTarget, next)) return;
            MechCombatTargets.Target previous = CurrentTarget;
            CurrentTarget = next;
            hiddenTime = coveredTime = 0f;
            ResetSearch();   // what the last search ruled out was judged against the old target
            TargetChanges++;
            if (TargetChanged != null) TargetChanged(previous, next);
        }

        // ---------------------------------------------------------------------------- //
        // Picking
        // ---------------------------------------------------------------------------- //

        /// <summary>
        /// Does the current target stay selected? Also gives its distance from the screen centre and
        /// its soft-lock score, the one another enemy has to beat.
        /// </summary>
        bool KeepsTarget(Camera camera, Vector2 size, float deltaTime, out float offCentre, out float score)
        {
            float distance;
            bool onScreen = OnScreen(CurrentTarget, camera, size, OwnerPosition, out offCentre, out distance);
            score = SoftScore(offCentre, distance);
            if (CursorTarget == CurrentTarget) { hiddenTime = coveredTime = 0f; return true; }   // the centre ray touches it, so it is in view

            // Soft lock lets go of a target outside the keep circle. Hard lock keeps even an off-screen
            // one: the camera is still turning toward it.
            float keep = Math.Max(1f, KeepRadiusScale);
            if (IsSoftLock && (!onScreen || offCentre > LockRadius(distance / keep) * keep)) return false;
            Sight sight = Look(CurrentTarget);
            hiddenTime = sight == Sight.Hidden ? hiddenTime + deltaTime : 0f;
            coveredTime = sight == Sight.Clear ? 0f : coveredTime + deltaTime;
            return hiddenTime <= HiddenKeepSeconds;
        }

        /// <summary>The enemy that should take over if it stays better for the dwell time, or null.</summary>
        MechCombatTargets.Target FindBetter(Camera camera, Vector2 size, float offCentre, float score)
        {
            if (CursorTarget == CurrentTarget) return null;
            // Hard lock switches only while the player holds the view away from the target.
            if (IsHardLockMode && !HardLookAway) return null;
            // Soft lock, too long behind a tree: anyone in the clear is better, as shots here hit the trunk.
            if (IsSoftLock && coveredTime > HiddenKeepSeconds)
                return CursorTarget ?? Search(camera, size, float.MaxValue);
            // The current target wins while it is under the centre itself. This comes before the centre
            // ray's enemy, or one that walks across in front of it would steal the lock.
            if (offCentre <= TargetSwitchRadius) return null;
            if (CursorTarget != null) return CursorTarget;
            return Search(camera, size, IsSoftLock ? score - Math.Max(0f, SwitchMargin) : float.MaxValue);
        }

        /// <summary>A fresh pick outside Update (a mode change).</summary>
        void AcquireNew(Camera camera)
        {
            SetTarget(null);
            if (IsFreeAim || camera == null) return;
            Vector2 size = Camera.ScreenSize;
            if (size.X <= 0f || size.Y <= 0f) return;
            SetTarget(FindCursorTarget(camera) ?? Search(camera, size, float.MaxValue));
        }

        /// <summary>The valid enemy whose collider the screen-centre ray crosses first. A wall in front stops the ray.</summary>
        MechCombatTargets.Target FindCursorTarget(Camera camera)
        {
            Ray ray; RaycastHit hit;
            if (!camera.ViewportPointToRay(new Vector2(0.5f, 0.5f), out ray)) return null;
            eye = ray.Origin;
            if (!Cast(ray.Origin, ray.Direction, out hit, LockRange + (OwnerPosition - ray.Origin).Length, LayerMask.All)) return null;
            MechCombatTargets.Target owning = MechCombatTargets.Owning(hit.Entity);
            return owning != null && IsValidTarget(owning, camera) ? owning : null;
        }

        /// <summary>The soft lock circle for an enemy this many metres from the mech.</summary>
        float LockRadius(float distance)
        {
            return distance <= CloseRange ? Math.Max(AutoAimRadius, CloseAimRadius) : AutoAimRadius;
        }

        /// <summary>
        /// Soft lock's order of preference: distance from the screen centre, plus a little for real
        /// distance, so the golem in front beats a slightly more central one 40 m behind it.
        /// </summary>
        float SoftScore(float offCentre, float distance)
        {
            return offCentre + DistanceWeight * distance / LockRange;
        }

        /// <summary>
        /// The best enemy, other than the current one, that scores under mustBeat and is not behind a
        /// wall. One behind a tree only counts when nobody is in the clear. Also null while a search is
        /// waiting or has not finished: ask again next frame.
        /// </summary>
        MechCombatTargets.Target Search(Camera camera, Vector2 size, float mustBeat)
        {
            if (searchWait > 0f) return null;
            candidates.Clear();
            Vector3 from = OwnerPosition;
            IList<MechCombatTargets.Target> all = MechCombatTargets.All;
            for (int i = 0; i < all.Count; i++)
            {
                MechCombatTargets.Target target = all[i];
                float offCentre, distance, score;
                if (target == CurrentTarget || !OnScreen(target, camera, size, from, out offCentre, out distance)) continue;
                if (IsSoftLock)
                {
                    if (offCentre > LockRadius(distance)) continue;
                    score = SoftScore(offCentre, distance);
                }
                else if (offCentre <= TargetSwitchRadius) score = offCentre - 1f;   // under the centre: ahead of every distance below
                else if (CurrentTarget == null)
                {
                    // Hard-lock recovery: the nearest (Unity's rule), but not one at the mech's feet. The
                    // camera would swing straight down to it, and spin as the mech walks past.
                    if (AtFeet(target)) continue;
                    score = distance;
                }
                else continue;
                if (score < mustBeat) candidates.Add(new Candidate { Target = target, Score = score });
            }

            // Best first, a limited number a frame. An enemy behind a tree never takes over from a soft
            // lock target. In hard lock the player has put the centre on it, so there it may.
            candidates.Sort(ByScore);
            bool treesCount = CurrentTarget == null || IsHardLockMode;
            MechCombatTargets.Target behindTree = null;
            int end = Math.Min(candidates.Count, searchFrom + MaxWallRays);
            for (int i = searchFrom; i < end; i++)
            {
                Sight sight = Look(candidates[i].Target);
                if (sight == Sight.Clear) return candidates[i].Target;
                if (sight == Sight.BehindTree && treesCount && behindTree == null) behindTree = candidates[i].Target;
            }
            if (behindTree != null) return behindTree;
            // Nobody in view. With a target selected, start over next frame: waiting would restart the
            // dwell, and carrying on by position could return the wrong enemy, as the order changes
            // while everyone moves. With none, any visible enemy beats no lock, so carry on past the
            // hidden ones, and rest once the whole list is done.
            if (CurrentTarget != null) return null;
            searchFrom = end;
            if (end >= candidates.Count) { searchFrom = 0; searchWait = EmptySearchWait; }
            return null;
        }

        /// <summary>
        /// Is there level geometry between the camera and the target's aim point? Trees are told apart: a
        /// trunk is thinner than an enemy, and its collider is an upright post while many trunks are drawn
        /// leaning, so an enemy in plain view can sit behind it. They are the level's only capsule colliders.
        /// </summary>
        Sight Look(MechCombatTargets.Target target)
        {
            Vector3 from = eye, to = target.AimPosition;
            Entity skip = owner;
            for (int trunks = 0; trunks <= MaxTrunks; trunks++)
            {
                Vector3 line = to - from;
                RaycastHit wall;
                bool blocked = trunks == 0 ? Cast(from, line, out wall, line.Length, WallMask)
                                           : Physics.Raycast(from, line, out wall, line.Length, WallMask, skip);
                if (!blocked) return trunks == 0 ? Sight.Clear : Sight.BehindTree;
                if (wall.Entity.Collider.Shape != ColliderShape.Capsule) return Sight.Hidden;
                from = wall.Point;   // carry on from the trunk, looking through that one tree
                skip = wall.Entity;
            }
            return Sight.Hidden;   // thick woods
        }

        // ---------------------------------------------------------------------------- //
        // Validity
        // ---------------------------------------------------------------------------- //

        /// <summary>Nearer the mech than HardPickMinRange, measured along the ground (height does not count).</summary>
        bool AtFeet(MechCombatTargets.Target target)
        {
            Vector3 away = target.AimPosition - OwnerPosition;
            away.Y = 0f;
            return away.Length < HardPickMinRange;
        }

        /// <summary>Alive, switched on, still registered, not the player, within LockRange.</summary>
        public bool IsTargetInRange(MechCombatTargets.Target target)
        {
            // Contains walks the whole list: fine for one target, not inside a loop over all of them.
            Vector3 aim; float distance;
            return target != null && MechCombatTargets.All.Contains(target)
                && IsLiveInRange(target, OwnerPosition, out aim, out distance);
        }

        bool IsValidTarget(MechCombatTargets.Target target, Camera camera)
        {
            float offCentre, distance;
            return IsTargetInRange(target)
                && OnScreen(target, camera, Camera.ScreenSize, OwnerPosition, out offCentre, out distance);
        }

        /// <summary>IsTargetInRange for a target known to be registered.</summary>
        bool IsLiveInRange(MechCombatTargets.Target target, Vector3 from, out Vector3 aim, out float distance)
        {
            aim = Vector3.Zero;
            distance = float.MaxValue;
            if (target.Entity == null || !target.Entity.IsAlive || !target.Entity.IsActive
                || MechCombatTargets.Same(target.Entity, owner)) return false;
            aim = target.AimPosition;
            distance = (aim - from).Length;
            return distance <= LockRange;
        }

        /// <summary>
        /// Live, in range and on screen. offCentre: its aim point's distance from the screen centre, as a
        /// fraction of the smaller screen side.
        /// </summary>
        bool OnScreen(MechCombatTargets.Target target, Camera camera, Vector2 size, Vector3 from,
                      out float offCentre, out float distance)
        {
            offCentre = float.MaxValue;
            Vector3 aim; Vector2 screen; float depth;
            if (!IsLiveInRange(target, from, out aim, out distance) || size.X <= 0f || size.Y <= 0f
                || !camera.WorldToScreenPoint(aim, out screen, out depth)) return false;
            // Padding affects acquisition only. Keep a selected enemy until it actually exits.
            float padding = target == CurrentTarget ? 0f : ScreenPadding;
            float vx = screen.X / size.X, vy = screen.Y / size.Y;
            if (depth < camera.NearClip || depth > camera.FarClip
                || vx < padding || vx > 1f - padding || vy < padding || vy > 1f - padding) return false;
            offCentre = (screen - size * 0.5f).Length / Math.Min(size.X, size.Y);
            return true;
        }
    }
}
