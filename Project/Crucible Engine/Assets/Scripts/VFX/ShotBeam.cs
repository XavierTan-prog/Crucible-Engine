/*************************************************************************
* \file:         ShotBeam.cs
* \date          16 December 2026
* \version       1.0
* \brief         The streak a weapon's shot leaves in the air: the Sniper's.
*
* \details
*    A weapon whose MechPartDef has ShotBeam set (MechLoadout.cs: the Sniper,
*    "large_crossbow") draws a streak along its shot the moment it fires:
*    from where the shot starts to where its flight would end (its range, or
*    the first piece of the level in the way). Blue when the player fired
*    it, red when an enemy did. MechProjectile.Launch calls Fire for every
*    shot, the player's and the golems' alike, so nothing has to be set on
*    any prefab.
*
*    The streak is the engine's Beam.Shoot (Docs/Effects.md): a soft-edged
*    line with no entity behind it, bright and wide at once, gone a moment
*    later. It is decoration: the shot itself is still the projectile, and
*    hits when and what the projectile hits.
*
*    WHO SEES IT. The machine that runs the shot's script. In a networked
*    game every machine that launches its own copy of the projectile draws
*    its own streak; nothing of it is sent.
*
*    The numbers below are the whole look: change them here.
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    public static class ShotBeam
    {
        public static Color PlayerColour = new Color(0.2f, 0.55f, 1f);    // blue: the player's shots
        public static Color EnemyColour  = new Color(1f, 0.12f, 0.08f);   // red: the golems' shots
        public static float Width      = 0.5f;    // metres across, at the moment of the shot
        public static float Seconds    = 0.3f;    // how long the streak lasts
        public static float Brightness = 5f;      // times the colour at the moment of the shot (it blooms above 1)

        /// <summary>
        /// Draws the streak of a shot that leaves <paramref name="from"/> along <paramref name="direction"/>
        /// and flies at most <paramref name="range"/> metres: up to the first piece of the level in its
        /// way (it passes through targets, as the Sniper's shot does). <paramref name="shooter"/> is
        /// left out of the search for that piece.
        /// </summary>
        public static void Fire(Vector3 from, Vector3 direction, float range, bool enemy, Entity shooter)
        {
            if (!(range > 0f) || MechMath.SqrLength(direction) < 1e-8f) return;
            direction = direction.Normalized;
            float length = range;
            RaycastHit wall;
            if (Physics.Raycast(from, direction, out wall, range, LayerMask.GetMask(PhysicsLayer.NonMoving), shooter))
                length = Math.Min(length, (wall.Point - from).Length);
            if (length < 0.05f) return;
            Beam.Shoot(from, from + direction * length, enemy ? EnemyColour : PlayerColour, Width, Seconds, Brightness);
        }
    }
}
