/* Start Header ************************************************************************/
/*!
\file       WeaponAimRig.cs
\brief      The barrels of one mech's weapon parts, for a mech whose parts do not aim
            themselves: the network copy (NetMechPlayer, whose NetMechPart has no aim of its
            own), or any other script with weapon parts under mounts. One WeaponAim per part,
            kept while the part is on the mech and let go when it leaves (21 Dec 2026; made for
            the multiplayer aim hand-off, see Docs/Animation.md).

            Every frame, on every machine that draws the mech, after its player's aim is known:

                foreach weapon part on the mech:
                    rig.Aim(part.Entity, on, point, deltaTime);   // on: a ranged weapon, the mech alive
                rig.Sweep();      // parts no longer on the mech go back to their clips

            A part's barrel is its "Model" child's aim bones, as for MechPart (WeaponAim.cs); a
            part without them is left alone. The limits and the catch-up are the rig's
            (YawLimit ... ; MechPart's defaults).

            Where the barrels point, worked out the same way on every machine:
              - Look(yaw, pitch): the direction a NetInput's Yaw and Pitch mean, as the host's
                shot builds it (NetMechPlayer.ResolveHit);
              - AimPoint(eye, look, reach, mech): what a ray from the eye along it meets within
                reach (the mech itself left out), else the ray's end. Each machine looks for
                itself (Physics.Raycast); the host's shot rewinds (Network.RaycastAt). For
                looks only.
              - PackAim / UnpackAim: the two angles in one network variable (32 bits), for the
                machines that are neither the player's nor the host's; LookAngle: how far two
                looks are apart, so the host need not resend a look that has hardly moved.

            Local to this machine, like all of the pose hook. MechPlayer does not use it: its
            parts (MechPart) hold their own WeaponAim.
*/
/* End Header **************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class WeaponAimRig
    {
        /// <summary>For every part this rig aims: degrees each way from rest, and seconds for 90% of a change (MechPart's defaults).</summary>
        public float YawLimit = 35f, UpLimit = 35f, DownLimit = 35f, CatchUpSeconds = 0.1f;

        sealed class Entry
        {
            public uint Index, Generation;   // the part's entity
            public Entity Model;             // its "Model" child
            public readonly WeaponAim Aim = new WeaponAim();
            public bool Seen;                // given to Aim since the last Sweep
        }
        readonly List<Entry> parts = new List<Entry>();

        /// <summary>How many parts it holds now (aiming, or on their way back to rest).</summary>
        public int Count { get { return parts.Count; } }

        /// <summary>
        /// One part on the mech this frame. part: the weapon part's root entity (its "Model" child is
        /// turned). on: turn toward point (world); off: ease back to rest, then the clips have it.
        /// </summary>
        public void Aim(Entity part, bool on, Vector3 point, float deltaTime)
        {
            if (part == null || !part.IsAlive) return;
            Entry entry = Find(part);
            if (entry == null)
            {
                if (!on) return;   // never aimed: nothing to let go
                entry = new Entry { Index = part.Index, Generation = part.Generation };
                parts.Add(entry);
            }
            entry.Seen = true;
            if (entry.Aim.NoBones) return;
            if (entry.Model == null || !entry.Model.IsAlive) entry.Model = part.FindChild("Model");
            Animator model = entry.Model != null && entry.Model.HasComponent<Animator>() ? entry.Model.Animator : null;
            entry.Aim.Update(model, on, point, YawLimit, UpLimit, DownLimit, CatchUpSeconds, "", deltaTime);
        }

        /// <summary>After this frame's Aim calls: every part that was not given (dropped, taken by another mech) goes back to its clips.</summary>
        public void Sweep()
        {
            for (int i = parts.Count - 1; i >= 0; i--)
            {
                if (parts[i].Seen) { parts[i].Seen = false; continue; }
                parts[i].Aim.Release();
                parts.RemoveAt(i);
            }
        }

        /// <summary>Every part back to its clips at once (the mech died, or is gone).</summary>
        public void ReleaseAll()
        {
            foreach (Entry entry in parts) entry.Aim.Release();
            parts.Clear();
        }

        Entry Find(Entity part)
        {
            foreach (Entry entry in parts)
                if (entry.Index == part.Index && entry.Generation == part.Generation) return entry;
            return null;
        }

        // ---- where the barrels point ------------------------------------------------------ //
        /// <summary>
        /// The direction a NetInput's Yaw and Pitch mean (degrees): yaw about +Y from +Z towards +X, pitch up
        /// from level. NetMechPlayer's shot builds the same.
        /// </summary>
        public static Vector3 Look(float yawDegrees, float pitchDegrees)
        {
            double yaw = yawDegrees * Math.PI / 180.0, pitch = pitchDegrees * Math.PI / 180.0;
            return new Vector3((float)(Math.Sin(yaw) * Math.Cos(pitch)), (float)Math.Sin(pitch), (float)(Math.Cos(yaw) * Math.Cos(pitch)));
        }

        /// <summary>
        /// What a ray from eye along look meets within reach, the entity ignore (the mech) seen through; else the
        /// ray's end. This machine's own physics: for looks only.
        /// </summary>
        public static Vector3 AimPoint(Vector3 eye, Vector3 look, float reach, Entity ignore)
        {
            Vector3 direction = look.Normalized;
            RaycastHit hit;
            return Physics.Raycast(eye, direction, out hit, reach, ignore) ? hit.Point : eye + direction * reach;
        }

        /// <summary>
        /// Yaw (any degrees) and pitch (-90 to 90) in one network variable: yaw in 16 bits, pitch in 15, and the top
        /// bit set so a written slot is never 0 (a slot reads 0 until the host writes it). About 0.006 degrees.
        /// </summary>
        public static int PackAim(float yawDegrees, float pitchDegrees)
        {
            double yaw = double.IsNaN(yawDegrees) || double.IsInfinity(yawDegrees) ? 0.0 : yawDegrees % 360.0;
            if (yaw < 0.0) yaw += 360.0;
            double pitch = double.IsNaN(pitchDegrees) ? 0.0 : Math.Max(-90.0, Math.Min(90.0, (double)pitchDegrees));
            uint y = (uint)Math.Round(yaw / 360.0 * 65536.0) & 0xFFFFu;
            uint p = (uint)Math.Round((pitch + 90.0) / 180.0 * 32767.0) & 0x7FFFu;
            return unchecked((int)(0x80000000u | (p << 16) | y));
        }

        /// <summary>The angles PackAim put in (yaw 0 to 360, pitch -90 to 90); false for a slot never written (0).</summary>
        public static bool UnpackAim(int packed, out float yawDegrees, out float pitchDegrees)
        {
            uint bits = unchecked((uint)packed);
            if ((bits & 0x80000000u) == 0) { yawDegrees = 0f; pitchDegrees = 0f; return false; }
            yawDegrees = (float)((bits & 0xFFFFu) * 360.0 / 65536.0);
            pitchDegrees = (float)(((bits >> 16) & 0x7FFFu) * 180.0 / 32767.0 - 90.0);
            return true;
        }

        /// <summary>Degrees between two looks (yaw and pitch each), for deciding whether one is worth sending again.</summary>
        public static float LookAngle(float yawA, float pitchA, float yawB, float pitchB)
        {
            float d = Vector3.Dot(Look(yawA, pitchA), Look(yawB, pitchB));
            return (float)(Math.Acos(Math.Max(-1.0, Math.Min(1.0, (double)d))) * 180.0 / Math.PI);
        }
    }
}
