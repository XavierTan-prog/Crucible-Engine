/*************************************************************************
* \file:         MechAxeBoomerang.cs
* \date          29 November 2026
* \version       1.0
* \brief         MechPlayer's throwing axe as a boomerang: one throw, the axe
*                flies out in a flat arc, hits everything on its way out and
*                on its way back, and the arm can throw again once it is caught.
*
* \details
*    Used when axeBoomerang is set (a prefab of the flying axe: ARM_ThrowingAxe
*    playing its spin loop, "Projectile Axe Boomerang"). Empty = the old straight
*    projectile.
*
*      press            the attack is accepted; the arm and torso play the throw
*      + axeReleaseSeconds   (the clips' release frame, 25 at 30 fps) the axe on the
*                       arm is hidden and the flying one appears at its Muzzle
*      flight           straight at the enemy that was locked at the press (following it
*                       if it moves), or at the point under the crosshair; it turns
*                       round there, or at axeMaxReachGolems if that is nearer, and
*                       flies straight back to wherever the mech is THEN. Every enemy
*                       within axeHitRadius of it is hit once on the way out and once
*                       on the way back (the weapon's damage each).
*      caught           the flying axe goes, the arm's axe is shown and plays its Catch
*                       clip, and the weapon is ready after axeCatchSeconds.
*
*    The weapon stays unavailable from the press until the catch (its HUD pod
*    shows it cooling down). Swapping the axe off the arm mid-flight ends the
*    flight; the dropped axe is shown again.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed partial class MechPlayer
    {
        // --- Throwing axe boomerang (MechAxeBoomerang.cs) -------------------------------------- //
        public Prefab axeBoomerang;                 // the flying axe; empty = the old straight projectile
        public float axeReleaseSeconds = 25f / 30f; // the throw clips' release frame
        public float axeMaxReachGolems = 6f;        // how far out it can go (never beyond the weapon's range)
        public float axeSpeed = 28f;                // metres per second, out and back
        public float axeHitRadius = 1.6f;           // metres from the axe that count as hit
        public float axeHeight = 0.4f;              // above the mech's centre: where it comes back to
        public float axeCatchRadius = 1.2f;         // this close to the mech on the way back = caught
        public float axeCatchSeconds = 0.3f;        // after the catch, before the next throw

        sealed class AxeFlight
        {
            public MechWeapon Weapon; public MechPart Part; public Entity Flyer;
            public float ReleaseAt, Reach, Damage, Travelled, GiveUpAt; public int Attack;
            public bool Returning;
            public MechCombatTargets.Target Target;   // the enemy locked when it was thrown, or null
            public Vector3 AimPoint;                  // free aim: the point under the crosshair then
            public readonly List<MechCombatTargets.Target> HitOut = new List<MechCombatTargets.Target>();
            public readonly List<MechCombatTargets.Target> HitBack = new List<MechCombatTargets.Target>();
        }
        readonly List<AxeFlight> axeFlights = new List<AxeFlight>();

        // ResolveHit: true when this attack is a boomerang throw (and so not a projectile).
        // The axe flies STRAIGHT at the locked enemy (following it if it moves), or at the point under
        // the crosshair, and then straight back to the mech wherever it is by then.
        bool BeginAxeThrow(MechWeapon weapon)
        {
            if (axeBoomerang == null || weapon == null || weapon.Def.Id != "throwing_axe") return false;
            MechPart part = mountedParts[(int)weapon.Socket];
            if (part == null) return false;
            float now = Time.ElapsedTime;
            float reach = Math.Max(2f, Math.Min(weapon.Def.Range, axeMaxReachGolems * MechPartDef.MetresPerGolem));

            // Free aim, as a shot would: what is under the screen centre, else straight ahead at full reach.
            Vector3 origin = Transform.WorldPosition;
            Vector3 aimPoint = origin + MechMath.Flat(Transform.Forward).Normalized * reach;
            Ray ray;
            if (gameplayCamera != null && gameplayCamera.ViewportPointToRay(new Vector2(0.5f, 0.5f), out ray))
            {
                float far = reach + (origin - ray.Origin).Length;
                RaycastHit hit;
                aimPoint = Physics.Raycast(ray, out hit, far, Entity) ? hit.Point : ray.Origin + ray.Direction.Normalized * far;
            }
            axeFlights.Add(new AxeFlight
            {
                Weapon = weapon, Part = part, ReleaseAt = now + Math.Max(0f, axeReleaseSeconds), Reach = reach,
                Damage = weapon.Def.Damage * DamageMultiplier, Attack = hitSoundAttack,
                Target = Targeting.CurrentTarget, AimPoint = aimPoint,
            });
            weapon.SetReadyIn(now, axeReleaseSeconds + 2f * reach / Math.Max(1f, axeSpeed) + 5f);   // until the catch sets the real time
            return true;
        }

        static void ShowAxeOnArm(MechPart part, bool show)
        {
            if (part == null || !part.Entity.IsAlive) return;
            Entity model = part.Entity.FindChild("Model");
            if (model != null && model.HasComponent<MeshRenderer>()) model.SetEnabled<MeshRenderer>(show);
        }

        // UpdateBodyAnimation, every frame.
        void UpdateAxeFlights(float now, float deltaTime)
        {
            for (int i = axeFlights.Count - 1; i >= 0; i--)
            {
                AxeFlight flight = axeFlights[i];
                bool gone = Health.IsDead || !IsStillEquipped(flight.Weapon) || !flight.Part.Entity.IsAlive;
                if (gone) { EndAxeFlight(flight, false, now); axeFlights.RemoveAt(i); continue; }
                if (now < flight.ReleaseAt) continue;

                if (flight.Flyer == null)
                {
                    // Release: the axe leaves the arm.
                    flight.Flyer = axeBoomerang.Instantiate(flight.Part.MuzzlePosition, Quaternion.Identity);
                    if (flight.Flyer == null) { EndAxeFlight(flight, true, now); axeFlights.RemoveAt(i); continue; }
                    ShowAxeOnArm(flight.Part, false);
                }

                // Out: straight at the enemy it was thrown at (where it is now), else at the aimed point.
                // Back: straight at the mech, wherever it has gone.
                Vector3 home = Transform.WorldPosition + Vector3.Up * axeHeight;
                bool chasing = !flight.Returning && flight.Target != null && flight.Target.Entity != null
                               && flight.Target.Entity.IsAlive && flight.Target.Entity.IsActive;
                if (!flight.Returning && flight.Target != null && !chasing) flight.Returning = true;   // its enemy is gone: come back
                Vector3 goal = flight.Returning ? home : chasing ? flight.Target.AimPosition : flight.AimPoint;
                Vector3 position = flight.Flyer.Transform.WorldPosition;
                Vector3 toGoal = goal - position;
                float distance = toGoal.Length;
                float step = Math.Max(1f, axeSpeed) * deltaTime;
                bool arrived = distance <= Math.Max(step, flight.Returning ? axeCatchRadius : 0.3f);
                if (!arrived) position += toGoal * (step / distance);
                else if (!flight.Returning) position = goal;
                flight.Travelled += step;
                flight.Flyer.Transform.WorldPosition = position;
                if (flight.GiveUpAt <= 0f) flight.GiveUpAt = now + 2f * flight.Reach / Math.Max(1f, axeSpeed) + 3f;

                List<MechCombatTargets.Target> hit = flight.Returning ? flight.HitBack : flight.HitOut;
                var targets = new List<MechCombatTargets.Target>(MechCombatTargets.All);
                foreach (var target in targets)
                {
                    if (!target.Entity.IsAlive || hit.Contains(target)) continue;
                    Vector3 offset = target.Entity.Transform.WorldPosition + Vector3.Up * 1f - position;
                    if (MechMath.Flat(offset).Length > axeHitRadius || Math.Abs(offset.Y) > 2.5f) continue;
                    hit.Add(target);
                    target.OnDamage(flight.Damage, position);
                    ConfirmHit(target.Entity, MechHitKind.Projectile, flight.Part, flight.Attack);
                }

                if (!flight.Returning)
                {
                    // It turns round at its goal, or at the end of its reach if the goal is further.
                    if (arrived || flight.Travelled >= flight.Reach) flight.Returning = true;
                }
                else if (arrived || now >= flight.GiveUpAt) { EndAxeFlight(flight, true, now); axeFlights.RemoveAt(i); }
            }
        }

        void EndAxeFlight(AxeFlight flight, bool caught, float now)
        {
            if (flight.Flyer != null) { Entity.Destroy(flight.Flyer); flight.Flyer = null; }
            ShowAxeOnArm(flight.Part, true);
            if (caught && flight.Part.Entity.IsAlive)
            {
                Animator model = AnimatorOf(flight.Part.Entity.FindChild("Model"));
                if (model != null) model.SetTrigger("Catch");
            }
            flight.Weapon.SetReadyIn(now, caught ? Math.Max(0f, axeCatchSeconds) : 0f);
        }
    }
}
