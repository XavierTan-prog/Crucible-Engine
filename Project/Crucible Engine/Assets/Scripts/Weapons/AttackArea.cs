/*************************************************************************
* \file:         AttackArea.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          24 December 2026
* \version       1.0
* \brief         Where an attack hits, for a rune that shows something there
*                (FireRune: its cloud stays inside it), and one hit of it.
*
* \details
*    The attack's own code makes it, with the numbers it finds its targets
*    with, and MechPlayer hands it to the rune with each hit. A shot at one
*    target has none.
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
namespace Crucible.Scripts
{
    public sealed class AttackArea
    {
        public Vector3 Origin;     // the mech's middle, or where a shot burst
        public Vector3 Forward;    // the way of a swing
        public float Far;          // a swing: how far ahead of Origin it reaches, metres
        public float HalfWidth;    // and how far to each side
        public float Radius;       // above 0: all round Origin instead
        public bool Burst;         // a shot that burst here

        /// <summary>A box ahead of the mech.</summary>
        public static AttackArea Ahead(Vector3 origin, Vector3 forward, float far, float halfWidth)
        {
            return new AttackArea { Origin = origin, Forward = forward, Far = far, HalfWidth = halfWidth };
        }

        /// <summary>All round the mech (a spinning attack), or round the place where a shot burst.</summary>
        public static AttackArea Around(Vector3 origin, float radius, bool burst = false)
        {
            return new AttackArea { Origin = origin, Radius = radius, Burst = burst };
        }
    }

    /// <summary>One target an attack hit.</summary>
    public struct RuneHit
    {
        public Entity Victim;
        public Vector3 Point;      // the victim's middle when it was hit. It may have died of it
        public AttackArea Area;    // null = a shot at this one target
    }
}
