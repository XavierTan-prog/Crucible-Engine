/*************************************************************************
* \file:         MechProjectileShields.cs
* \brief         Domes that stop enemy projectiles (the Shield head's ability).
*
* \details
*    A dome is a sphere (centre on the ground, so the half above it shows).
*    An enemy projectile whose step this frame crosses a dome's surface, from
*    outside in or from inside out, is stopped where it meets the surface and
*    does nothing (Gibraltar's dome). Shots that start and stay inside, or
*    stay outside, pass. The player's own shots are never stopped, so the
*    mech can shoot out of its dome. Melee attacks are not blocked.
*
*    MechProjectile (enemy launches) and Bolt ask Blocks() before each step.
*    MechPlayer raises / moves / lowers its dome (MechSetAbilities.cs).
*
*    A shot that is stopped shows on the dome: CountAbsorbed() tells the
*    dome's owner where (MechPlayer.ShowDomeHit, which plays the ripple of
*    VFX/ShieldHit.cs). Blocks() remembers which dome it found and where, so
*    the two callers need to pass nothing.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public static class MechProjectileShields
    {
        sealed class Dome
        {
            public Entity Owner;
            public Vector3 Centre;
            public float Radius;
        }

        static readonly List<Dome> domes = new List<Dome>();

        // The dome the last Blocks() found, and where its surface was met: what CountAbsorbed(),
        // called straight after by whoever was blocked, shows the hit on.
        static Entity blockedOwner;
        static Vector3 blockedPoint;

        /// <summary>How many domes stand right now (QA).</summary>
        public static int Count { get { return domes.Count; } }

        /// <summary>Enemy shots stopped by a dome since play started (QA).</summary>
        public static int Absorbed { get; private set; }

        /// <summary>
        /// A projectile stopped on a dome (MechProjectile, Bolt): counted, and shown on that dome
        /// where the shot met it (the dome and the point of the Blocks() call just before).
        /// </summary>
        public static void CountAbsorbed()
        {
            Absorbed++;
            Entity owner = blockedOwner;
            blockedOwner = null;   // one hit for one block
            if (owner == null || !owner.IsAlive) return;
            MechPlayer player = owner.GetComponent<MechPlayer>();
            if (player != null) player.ShowDomeHit(blockedPoint);
        }

        /// <summary>Raises (or moves) owner's dome.</summary>
        public static void Raise(Entity owner, Vector3 centre, float radius)
        {
            if (owner == null || !(radius > 0f)) return;
            foreach (var dome in domes)
                if (dome.Owner == owner) { dome.Centre = centre; dome.Radius = radius; return; }
            domes.Add(new Dome { Owner = owner, Centre = centre, Radius = radius });
        }

        /// <summary>Takes owner's dome down (no-op if it has none).</summary>
        public static void Lower(Entity owner)
        {
            for (int i = domes.Count - 1; i >= 0; i--)
                if (domes[i].Owner == owner || domes[i].Owner == null || !domes[i].Owner.IsAlive) domes.RemoveAt(i);
        }

        /// <summary>Is point inside any dome (QA)?</summary>
        public static bool Inside(Vector3 point)
        {
            foreach (var dome in domes)
                if ((point - dome.Centre).Length < dome.Radius) return true;
            return false;
        }

        /// <summary>
        /// Does the straight step from -> to cross a dome's surface? point is where it first does.
        /// </summary>
        public static bool Blocks(Vector3 from, Vector3 to, out Vector3 point)
        {
            point = to;
            blockedOwner = null;
            if (domes.Count == 0) return false;
            Vector3 step = to - from;
            float length = step.Length;
            if (!(length > 1e-5f)) return false;
            Vector3 direction = step * (1f / length);
            float nearest = float.MaxValue;
            Entity owner = null;
            for (int i = domes.Count - 1; i >= 0; i--)
            {
                Dome dome = domes[i];
                if (dome.Owner == null || !dome.Owner.IsAlive) { domes.RemoveAt(i); continue; }
                // |from + d t - c|^2 = r^2  ->  t^2 + 2 b t + c = 0
                Vector3 offset = from - dome.Centre;
                float b = Vector3.Dot(offset, direction);
                float c = Vector3.Dot(offset, offset) - dome.Radius * dome.Radius;
                float disc = b * b - c;
                if (disc < 0f) continue;
                float root = (float)Math.Sqrt(disc);
                // The entry (outside in) or, starting inside, the exit (inside out).
                float t = c > 0f ? -b - root : -b + root;
                if (t < 0f || t > length || t >= nearest) continue;
                nearest = t;
                owner = dome.Owner;
            }
            if (nearest == float.MaxValue) return false;
            point = from + direction * nearest;
            blockedOwner = owner;
            blockedPoint = point;
            return true;
        }
    }
}
