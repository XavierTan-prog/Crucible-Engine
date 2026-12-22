/* Start Header ************************************************************************/
/*!
\file       WeaponAim.cs
\brief      A weapon model's barrel turned to a point in the world, the way a turret turns: the
            ranged weapons following the crosshair (21 Dec 2026; MechWeaponAim.cs drives it, one
            per weapon part).

            The bones are the art contract's (the golem art pipeline): <Part>_AimYaw turns about
            its own Y (sideways) and <Part>_AimPitch, under it, about its own X (up and down). The
            barrel is the line along the pitch bone's Y through Marker_Muzzle (a marker's +Y is the
            way the shot goes). <Part> comes from the model's file name: ARM_Blaster.glb has
            Blaster_AimYaw / Blaster_AimPitch, SHOULDER_Cannon.glb Cannon_*, SHOULDER_Sniper.glb
            Sniper_*. A model whose bones are named otherwise can name them ("Yaw,Pitch":
            MechPart.aimBones). A model without them is left alone.

            Every frame the two turns that put the barrel's line through the point are worked out
            exactly (a muzzle above or beside the pivots included), held to the limits and eased
            toward: catchUp is how long a change takes to be 90% done. They go on through the pose
            hook (Animator.SetBoneRotation, animation plan step 7a), so the clips go on playing
            below the pitch bone (the recoil, the floating pieces) and the muzzle, which sockets
            and shots follow, turns with the barrel.

            Where the two bones rest on their parents, and where the muzzle sits on the pitch bone,
            are read from the clips' own pose before anything is turned (the clips keep the aim
            bones still), once per mounting: so the recoil a Fire clip plays is shown and not
            aimed away. Moves whose clips swing the
            barrel themselves (MechAnimation.WeaponSwingsBarrel: the blaster's Spin and its swing
            for the Spinner's sword hit 3) take it back: the barrel is let go at once (in about
            0.04 s) and the clip has it until it is over.

            Local to this machine, like all of the pose hook.
*/
/* End Header **************************************************************************/
using System;

namespace Crucible.Scripts
{
    public sealed class WeaponAim
    {
        /// <summary>The art contract's names: &lt;Part&gt;_AimYaw, &lt;Part&gt;_AimPitch, and the muzzle marker.</summary>
        public const string YawSuffix = "_AimYaw", PitchSuffix = "_AimPitch", MuzzleBone = "Marker_Muzzle";

        // Letting go when the weapon's own clip takes the barrel: 90% of the way back in this many seconds (its
        // moves blend in over 0.05 to 0.08 s), given back within this many degrees of rest. Otherwise the barrel
        // eases back at its catch-up and is given back this close to rest.
        const float SwingLetGoSeconds = 0.04f, SwingLetGoDegrees = 1.5f;
        const float LetGoDegrees = 0.1f;
        const float Ln10 = 2.30258509f;   // e^-(ln 10) = 0.1: 90% of the way in `catchUp` seconds

        Animator animator;              // the model it was set up for (another one starts it afresh)
        uint modelIndex, modelGeneration;
        int yawBone = -1, pitchBone = -1, muzzleBone = -1;
        bool searched, noBones;         // the bones were looked up; the model has none (stop looking)
        bool captured;                  // where the bones rest was read
        Quaternion yawRest = Quaternion.Identity;     // the yaw bone in the model entity's frame, at rest
        Quaternion pitchRest = Quaternion.Identity;   // the pitch bone in the yaw bone's frame, at rest
        Vector3 muzzleRest;             // the muzzle in the pitch bone's frame, at rest (world units; zero: no marker)
        float upSign = 1f;              // +1 when a turn about the pitch bone's +X lifts the barrel
        float yaw, pitch;               // the turns shown, degrees from rest (yaw about the yaw bone's Y, pitch about the pitch bone's X)
        bool turning;                   // the bones are held (SetBoneRotation)
        bool poseTurned;                // let go of, but the last pose was made with them turned: read no rest from it

        /// <summary>The model was looked at and has no aim bones: nothing to do for it.</summary>
        public bool NoBones { get { return noBones; } }

        /// <summary>The barrel is turned by code now (false: the clips have it).</summary>
        public bool Turning { get { return turning; } }

        /// <summary>The turns shown now, in degrees from rest: sideways (about the yaw bone's Y) and up (+) or down (-).</summary>
        public float Yaw { get { return yaw; } }
        public float Pitch { get { return pitch * upSign; } }

        /// <summary>
        /// One frame. on: turn toward point (world), at most yawLimit either side, upLimit up and downLimit
        /// down (degrees from rest), 90% of a change in catchUp seconds (0 = at once). Off: ease back to rest,
        /// then the clips have the bones again. bonesOverride: "YawBone,PitchBone", or empty for the art
        /// contract's names.
        /// </summary>
        public void Update(Animator model, bool on, Vector3 point, float yawLimit, float upLimit, float downLimit,
                           float catchUp, string bonesOverride, float deltaTime)
        {
            if (model == null) { Release(); return; }
            Entity entity = model.Entity;
            if (animator == null || entity.Index != modelIndex || entity.Generation != modelGeneration)
            {
                Release();
                Forget();
                animator = model; modelIndex = entity.Index; modelGeneration = entity.Generation;
            }
            if (noBones) return;
            if (!searched && !Search(entity, bonesOverride)) return;   // the model is not evaluated yet: next frame

            bool swings = MechAnimation.WeaponSwingsBarrel(animator);
            if (swings) on = false;
            if (!on && !turning) return;
            if (!captured)   // only reached when turning starts: nothing is held now
            {
                if (poseTurned) { poseTurned = false; return; }   // the next update makes a pose without the turns
                if (!Capture(entity)) return;
            }

            float wantYaw = 0f, wantPitch = 0f;
            if (on && !Solve(entity, point, out wantYaw, out wantPitch)) { wantYaw = yaw; wantPitch = pitch; }   // nothing sensible this frame: hold
            float sideways = Math.Max(0f, yawLimit);
            wantYaw = Clamp(wantYaw, -sideways, sideways);
            wantPitch = Clamp(wantPitch * upSign, -Math.Max(0f, downLimit), Math.Max(0f, upLimit)) * upSign;

            float seconds = swings ? SwingLetGoSeconds : catchUp;
            float step = seconds <= 0f ? 1f : deltaTime <= 0f ? 0f : 1f - (float)Math.Exp(-Ln10 * deltaTime / seconds);
            yaw += (wantYaw - yaw) * step;
            pitch += (wantPitch - pitch) * step;
            float letGo = swings ? SwingLetGoDegrees : LetGoDegrees;
            if (!on && Math.Abs(yaw) <= letGo && Math.Abs(pitch) <= letGo) { Release(); return; }
            Apply(entity);
        }

        /// <summary>
        /// The part went onto the mech or came off it: the clips have the barrel again at once, and where it rests is
        /// read again before it next turns (another mech may be another size).
        /// </summary>
        public void Remount()
        {
            Release();
            captured = false;
        }

        /// <summary>The clips have the barrel again at once (the mech died, another model).</summary>
        public void Release()
        {
            if (turning && animator != null)
            {
                animator.ClearBoneRotation(yawBone);
                animator.ClearBoneRotation(pitchBone);
                poseTurned = true;
            }
            turning = false;
            yaw = 0f; pitch = 0f;
        }

        // A new model: look everything up again.
        void Forget()
        {
            animator = null;
            yawBone = pitchBone = muzzleBone = -1;
            searched = noBones = captured = poseTurned = false;
            yawRest = pitchRest = Quaternion.Identity;
            muzzleRest = Vector3.Zero;
            upSign = 1f;
        }

        // The aim bones and the muzzle marker. False while the model is not evaluated yet (try again next frame).
        bool Search(Entity entity, string bonesOverride)
        {
            int foundYaw = -1, foundPitch = -1;
            if (!string.IsNullOrEmpty(bonesOverride))
            {
                string[] names = bonesOverride.Split(',');
                if (names.Length == 2)
                {
                    foundYaw = animator.FindBone(names[0].Trim());
                    if (foundYaw == -2) return false;
                    foundPitch = animator.FindBone(names[1].Trim());
                }
                if (foundYaw < 0 || foundPitch < 0)
                    Log.Warning("WeaponAim: aimBones '" + bonesOverride + "' does not name a yaw and a pitch bone of " + ModelName(entity) + ".");
            }
            else
            {
                foreach (string part in PartNames(ModelName(entity)))
                {
                    foundYaw = animator.FindBone(part + YawSuffix);
                    if (foundYaw == -2) return false;
                    if (foundYaw < 0) continue;
                    foundPitch = animator.FindBone(part + PitchSuffix);
                    if (foundPitch >= 0) break;
                }
            }
            searched = true;
            if (foundYaw < 0 || foundPitch < 0 || foundYaw == foundPitch) { noBones = true; return false; }
            yawBone = foundYaw;
            pitchBone = foundPitch;
            muzzleBone = animator.FindBone(MuzzleBone);   // none: the barrel's line goes through the pitch bone
            return true;
        }

        static string ModelName(Entity entity)
        {
            Model model = entity.MeshRenderer.Model;
            return model != null ? model.Name : string.Empty;
        }

        /// <summary>
        /// The &lt;Part&gt; names to try for a model file: "ARM_Blaster.glb" gives "Blaster" (after the slot), then
        /// what follows its last '_', then the whole name ("ARM_Blaster").
        /// </summary>
        public static string[] PartNames(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return new string[0];
            int dot = fileName.LastIndexOf('.');
            string name = dot > 0 ? fileName.Substring(0, dot) : fileName;
            int first = name.IndexOf('_'), last = name.LastIndexOf('_');
            string afterSlot = first >= 0 && first + 1 < name.Length ? name.Substring(first + 1) : null;
            string afterLast = last >= 0 && last + 1 < name.Length && last != first ? name.Substring(last + 1) : null;
            var names = new System.Collections.Generic.List<string>(3);
            if (afterSlot != null) names.Add(afterSlot);
            if (afterLast != null) names.Add(afterLast);
            if (name.Length > 0) names.Add(name);
            return names.ToArray();
        }

        // Where the bones and the muzzle rest, from the clips' pose (nothing turned yet).
        bool Capture(Entity entity)
        {
            Vector3 yawAt, pitchAt, muzzleAt; Quaternion yawNow, pitchNow, muzzleNow;
            if (!animator.GetBone(yawBone, out yawAt, out yawNow) || !animator.GetBone(pitchBone, out pitchAt, out pitchNow)) return false;
            yawRest = (entity.Transform.WorldRotation.Inverse * yawNow).Normalized;
            pitchRest = (yawNow.Inverse * pitchNow).Normalized;
            muzzleRest = muzzleBone >= 0 && animator.GetBone(muzzleBone, out muzzleAt, out muzzleNow)
                ? pitchNow.Inverse * (muzzleAt - pitchAt) : Vector3.Zero;   // none: on the pitch bone's line
            upSign = Vector3.Dot(pitchNow * new Vector3(0f, 0f, 1f), Vector3.Up) >= 0f ? 1f : -1f;
            captured = true;
            return true;
        }

        // The turns (degrees from rest) that put the barrel's line through the point. False if there are none
        // to find (the point on a pivot, a barrel along the yaw axis, a pose not there).
        bool Solve(Entity entity, Vector3 point, out float wantYaw, out float wantPitch)
        {
            wantYaw = 0f; wantPitch = 0f;
            Vector3 yawAt, pitchAt; Quaternion yawNow, pitchNow;
            if (!animator.GetBone(yawBone, out yawAt, out yawNow) || !animator.GetBone(pitchBone, out pitchAt, out pitchNow)) return false;
            // The pitch pivot in the yaw bone's frame (the two are joined rigidly, whatever is turned), and the muzzle
            // in the pitch bone's frame as it rests (the recoil moves it only for show).
            Vector3 pitchOffset = yawNow.Inverse * (pitchAt - yawAt);
            Vector3 muzzle = muzzleRest;
            Quaternion yaw0 = entity.Transform.WorldRotation * yawRest;   // the yaw bone unturned, as its mount is now
            Vector3 axis = yaw0 * new Vector3(0f, 1f, 0f);

            // Sideways: across the yaw axis, the unturned barrel's line, turned about the axis until it passes the point.
            Vector3 u = Across(yaw0 * (pitchRest * new Vector3(0f, 1f, 0f)), axis);
            if (u.Length < 1e-4f) return false;
            u = u.Normalized;
            Vector3 w = Vector3.Cross(axis, u);   // where a quarter turn about the axis takes u
            float offset = Vector3.Dot(yaw0 * (pitchOffset + pitchRest * muzzle), w);   // the line's distance from the axis
            Vector3 to = point - yawAt;
            float alongU = Vector3.Dot(to, u), alongW = Vector3.Dot(to, w);
            float reach = (float)Math.Sqrt(alongU * alongU + alongW * alongW);
            if (reach < 1e-3f) return false;
            wantYaw = Degrees(Math.Atan2(alongW, alongU) - Math.Asin(Clamp(offset / reach, -1f, 1f)));

            // Up and down: in the turned pitch bone's frame the barrel's line runs along Y at the muzzle's height (Z);
            // turned about X until it passes the point.
            Quaternion yawTurned = yaw0 * Quaternion.AngleAxis(wantYaw, new Vector3(0f, 1f, 0f));
            Vector3 v = (yawTurned * pitchRest).Inverse * (point - (yawAt + yawTurned * pitchOffset));
            float range = (float)Math.Sqrt(v.Y * v.Y + v.Z * v.Z);
            if (range < 1e-3f) return false;
            wantPitch = Degrees(Math.Atan2(v.Z, v.Y) - Math.Asin(Clamp(muzzle.Z / range, -1f, 1f)));
            return !float.IsNaN(wantYaw) && !float.IsNaN(wantPitch) && !float.IsInfinity(wantYaw) && !float.IsInfinity(wantPitch);
        }

        // The bones turned by the angles shown, as world rotations (SetBoneRotation replaces the clip's).
        void Apply(Entity entity)
        {
            Quaternion yawWorld = entity.Transform.WorldRotation * yawRest * Quaternion.AngleAxis(yaw, new Vector3(0f, 1f, 0f));
            Quaternion pitchWorld = yawWorld * pitchRest * Quaternion.AngleAxis(pitch, new Vector3(1f, 0f, 0f));
            animator.SetBoneRotation(yawBone, yawWorld.Normalized);
            animator.SetBoneRotation(pitchBone, pitchWorld.Normalized);
            turning = true;
            poseTurned = false;
        }

        static Vector3 Across(Vector3 v, Vector3 axis) { return v - axis * Vector3.Dot(v, axis); }

        // Radians to degrees, wrapped into -180..180.
        static float Degrees(double radians)
        {
            double degrees = radians * (180.0 / Math.PI);
            degrees -= 360.0 * Math.Floor((degrees + 180.0) / 360.0);
            return (float)degrees;
        }

        static float Clamp(float value, float low, float high) { return value < low ? low : value > high ? high : value; }
    }
}
