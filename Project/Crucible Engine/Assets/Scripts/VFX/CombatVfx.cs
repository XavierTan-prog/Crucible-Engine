/* Start Header ************************************************************************/
/*!
\file       CombatVfx.cs
\brief      The one door combat code goes through for its effects. Combat says WHAT happened
            (a shot left, a blast landed, a heavy blow landed, a shield stopped something, a
            swing began); what that looks like is decided here and in the effect prefabs.

            If the combat scripts are rewritten, these calls are all that has to be made again:

                CombatVfx.ShotFired(from, direction, range, enemyShot, shooter);       // a streak, for weapons that have one
                CombatVfx.BlastLanded(playerBurst, enemyBurst, point, radius, fit,
                                      enemyShot, groundSnap, self);                    // an explosion the size of the damage
                CombatVfx.HeavyBlowLanded(burst, mark, point, radius, self);          // the ground breaks under a heavy blow
                CombatVfx.ShieldBlocked(ripple, shield, point);                        // a ripple on a shield where it was hit
                CombatVfx.SwingTrail(weapon, true / false);                            // a melee weapon's trail, for the swing only
                CombatVfx.ShakeCamera(strength, seconds);                              // this machine's player camera

            Every call is decoration, and local: call it on each machine that should see it, and
            never rely on it for anything the game's rules need. A missing prefab means "no effect".

            The attack warnings are not here: they are a thing that lasts, driven every frame by
            whoever winds the attack up. Their part that does not depend on combat is
            WarningGround.cs (where the box lies) and the Telegraph graph (Docs/Effects.md).
*/
/* End Header **************************************************************************/
using System;

namespace Crucible.Scripts
{
    public static class CombatVfx
    {
        /// <summary>
        /// Who shakes the camera. Null (the default) = the mech player (MechPlayer.ShakeCamera). A
        /// different player or camera script sets its own here once, and every effect follows.
        /// </summary>
        public static Action<float, float> CameraShaker;

        /// <summary>A shot left `from` along `direction` and can fly `range` metres: its streak (ShotBeam; blue for a player's, red for an enemy's).</summary>
        public static void ShotFired(Vector3 from, Vector3 direction, float range, bool enemyShot, Entity shooter)
        {
            ShotBeam.Fire(from, direction, range, enemyShot, shooter);
        }

        /// <summary>
        /// A blast went off at `point`. The burst is the player's or the enemy's prefab by who
        /// fired; ground within `groundSnap` metres under the point takes it (0 = where it is);
        /// it is sized so that its child "Fire" reaches radius x fit (fit 0 = the size it was made).
        /// Returns the effect, or null.
        /// </summary>
        public static Entity BlastLanded(Prefab playerBurst, Prefab enemyBurst, Vector3 point, float radius, float fit, bool enemyShot, float groundSnap, Entity ignore)
        {
            Prefab burst = enemyShot ? enemyBurst : playerBurst;
            if (burst == null) return null;
            RaycastHit ground;
            if (groundSnap > 0f && Physics.Raycast(point + Vector3.Up * 0.2f, new Vector3(0f, -1f, 0f), out ground,
                    groundSnap + 0.2f, LayerMask.GetMask(PhysicsLayer.NonMoving), ignore))
                point = ground.Point;
            Entity effect = Effect.Play(burst, point);      // a kept copy when there is one; at the size it was made, then fitted
            FitBlast(effect, radius * fit);
            return effect;
        }

        /// <summary>
        /// Scales a whole effect so that its child "Fire" (a built-in Sphere: half a metre in radius
        /// at scale 1) reaches `radius` metres; everything else keeps its proportion to the fire, and
        /// particles keep their own speeds and sizes. No such child, or no radius: left as it is.
        /// </summary>
        public static void FitBlast(Entity effect, float radius)
        {
            if (effect == null || !effect.IsAlive || !(radius > 0f)) return;
            Entity fire = effect.FindChild("Fire");
            if (fire == null) return;
            float made = 0.5f * Math.Abs(fire.Transform.Scale.X * effect.Transform.Scale.X);
            if (!(made > 0.01f)) return;
            effect.Transform.Scale = effect.Transform.Scale * (radius / made);
        }

        /// <summary>A heavy blow landed at `point` with this reach: the burst on the ground there, and the mark under it (GroundImpact, GroundMark). False: no ground to break.</summary>
        public static bool HeavyBlowLanded(Prefab burst, Prefab mark, Vector3 point, float radius, Entity ignore)
        {
            return GroundImpact.Play(burst, mark, point, radius, ignore);
        }

        /// <summary>A shield stopped something at `point`: a ripple on it from there (ShieldHit).</summary>
        public static void ShieldBlocked(Prefab ripple, Entity shield, Vector3 point)
        {
            ShieldHit.Play(ripple, shield, point);
        }

        /// <summary>A melee weapon's swing began (true) or ended (false): every Trail under the weapon is switched with it.</summary>
        public static void SwingTrail(Entity weapon, bool on)
        {
            if (weapon != null && weapon.IsAlive) Trail.SetEmittingAll(weapon, on);
        }

        /// <summary>Shakes this machine's player camera (a weapon's firing shake is about 0.1 to 0.3 for a quarter of a second).</summary>
        public static void ShakeCamera(float strength, float seconds)
        {
            if (!(strength > 0f) || !(seconds > 0f)) return;
            if (CameraShaker != null) CameraShaker(strength, seconds);
            else MechPlayer.ShakeCamera(strength, seconds);
        }
    }
}
