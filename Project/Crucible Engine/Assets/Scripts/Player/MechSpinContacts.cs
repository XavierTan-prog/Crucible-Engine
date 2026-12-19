/*************************************************************************
* \file:         MechSpinContacts.cs
* \date          16 December 2026
* \version       1.0
* \brief         When a melee weapon may next hit a target during the
*                Spinner's Spin (MechPlayer, MechBodyAnimation.cs).
*
* \details
*    While Spin runs, the disc carries each melee weapon past everything
*    within its reach once per turn, and it hits what it passes. This keeps
*    the timing: for each pair of target and weapon socket, the time before
*    which that weapon cannot touch that target again.
*
*    Nothing here calls the engine (targets are known by their entity's
*    index and generation), so it can be run and tested by itself.
*
**************************************************************************/
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class MechSpinContacts
    {
        struct Pair
        {
            public uint Index, Generation;   // the target's entity
            public int Socket;               // the weapon's socket
            public float Next;               // it may be touched again from this time on
        }

        readonly List<Pair> pairs = new List<Pair>();

        /// <summary>Forgets everything (a new Spin starts).</summary>
        public void Clear() { pairs.Clear(); }

        /// <summary>Pairs of target and socket being timed.</summary>
        public int Count { get { return pairs.Count; } }

        /// <summary>
        /// Call every frame for each target inside the reach of the weapon in <paramref name="socket"/>.
        /// True = the weapon touches it now: hit it. After a touch the same weapon cannot touch the same
        /// target for <paramref name="turn"/> seconds (the disc has to bring it round again).
        /// The first touch of a pair comes <paramref name="firstDelay"/> seconds after the target is first
        /// seen in reach: 0 = at once; a weapon on the far side of the disc gives part of a turn, so two
        /// weapons take turns instead of landing together. A target that leaves the reach is not touched;
        /// when it comes back it is touched at once if its time has passed.
        /// </summary>
        public bool Touch(uint index, uint generation, int socket, float now, float turn, float firstDelay)
        {
            if (!(turn > 0f)) turn = 0f;
            for (int i = 0; i < pairs.Count; i++)
            {
                Pair pair = pairs[i];
                if (pair.Index != index || pair.Generation != generation || pair.Socket != socket) continue;
                if (now < pair.Next) return false;
                pair.Next = now + turn;
                pairs[i] = pair;
                return true;
            }
            bool atOnce = !(firstDelay > 0f);
            pairs.Add(new Pair { Index = index, Generation = generation, Socket = socket, Next = now + (atOnce ? turn : firstDelay) });
            return atOnce;
        }
    }
}
