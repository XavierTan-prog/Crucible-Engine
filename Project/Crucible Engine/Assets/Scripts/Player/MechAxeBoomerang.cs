/*************************************************************************
* \file:         MechAxeBoomerang.cs
* \date          29 November 2026
* \version       1.1 (21 Dec 2026: released on the throw clip's Release event)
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
*      Release          the torso's throw clip's Release event (AxeThrow_L / _R, frame
*                       25; axeReleaseSeconds after the press on a clip without it):
*                       the axe on the arm is hidden and the flying one appears at its Muzzle
*      flight           straight at the enemy that was locked at the press (following it
*                       if it moves), or at the point under the crosshair; it turns
*                       round there, or at axeMaxReachGolems if that is nearer, and
*                       hangs there spinning for axeLingerSeconds (hitting whatever is
*                       in reach every axeLingerHitSeconds), then flies straight back to wherever the mech is THEN. Every enemy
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
        public float axeReleaseSeconds = 25f / 30f; // only for a throw clip without a Release event: when it leaves the hand
        public float axeMaxReachGolems = 6f;        // how far out it can go (never beyond the weapon's range)
        public float axeSpeed = 28f;                // metres per second, out and back
        public float axeHitRadius = 1.6f;           // metres from the axe that count as hit
        public float axeHeight = 0.4f;              // above the mech's centre: where it comes back to
        public float axeCatchRadius = 1.2f;         // this close to the mech on the way back = caught
        public float axeLingerSeconds = 1.5f;       // it hangs spinning at its goal this long before coming back (0 = turns round at once)
        public float axeLingerHitSeconds = 0.5f;    // while it hangs, everything in reach is hit again this often
        public float axeCatchSeconds = 0.3f;        // after the catch, before the next throw

        sealed class AxeFlight
        {
            public MechWeapon Weapon; public MechPart Part; public Entity Flyer;
            public float ReleaseAt, Reach, Damage, Travelled, GiveUpAt; public int Attack;
            public string ReleaseState;               // the torso state whose Release lets it go (due ReleaseDue; ReleaseAt at the latest); null = at ReleaseAt
            public float ReleaseDue;
            public bool Returning, Lingering;
            public float LingerUntil, LingerNextHit;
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
            float reach = Math.Max(2f, Math.Min(weapon.Def.Range, axeMaxReachGolems * PartData.MetresPerGolem));
            // It leaves the hand on the torso's throw clip's Release (animation plan step 5); a clip without one: axeReleaseSeconds.
            Animator torso = AnimatorOf(TorsoVisual());
            string throwState = MechAnimation.AttackState(torso, MechAnimation.ThrowingAxe, weapon.Socket == MechSocket.ArmR ? 1 : 0, 1);
            float releaseIn = EventIn(torso, throwState, MechAnimation.Events.Release, false);
            bool onEvent = releaseIn >= 0f;
            if (!onEvent)
            {
                releaseIn = Math.Max(0f, axeReleaseSeconds);
                WarnMissing(torso, throwState, MechAnimation.Events.Release, "the axe leaves the hand axeReleaseSeconds after the press");
            }

            // Free aim, as a shot would: what is under the screen centre, else straight ahead at full reach.
            Vector3 origin = Transform.WorldPosition;
            Vector3 aimPoint = origin + MechMath.Flat(Transform.Forward).Normalized * reach;
            Ray ray;
            if (gameplayCamera != null && gameplayCamera.ViewportPointToRay(new Vector2(0.5f, 0.5f), out ray))
            {
                float far = reach + (origin - ray.Origin).Length;
                RaycastHit hit;
                aimPoint = cameraObstacles.Look(ray.Origin, ray.Direction, out hit, far, LayerMask.All, origin, Entity) ? hit.Point : ray.Origin + ray.Direction.Normalized * far;
            }
            axeFlights.Add(new AxeFlight
            {
                Weapon = weapon, Part = part, ReleaseAt = now + releaseIn + (onEvent ? EventSlack : 0f), Reach = reach,
                ReleaseState = onEvent ? throwState : null, ReleaseDue = now + releaseIn,
                Damage = weapon.Def.Damage * DamageMultiplier, Attack = hitSoundAttack,
                Target = Targeting.CurrentTarget, AimPoint = aimPoint,
            });
            weapon.SetReadyIn(now, releaseIn + 2f * reach / Math.Max(1f, axeSpeed) + 5f);   // until the catch sets the real time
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
                // Not yet: before its Release, unless the throw was cut short (another state took the torso) and its time has come.
                if (now < flight.ReleaseAt && !(flight.ReleaseState != null && now >= flight.ReleaseDue && !TorsoPlays(flight.ReleaseState, null))) continue;

                if (flight.Flyer == null)
                {
                    // Release: the axe leaves the arm (on its Release event, or at ReleaseAt).
                    if (flight.ReleaseState != null)
                    {
                        WarnLate(flight.ReleaseState, MechAnimation.Events.Release, "the axe was let go without it");
                        flight.ReleaseState = null;
                    }
                    flight.Flyer = axeBoomerang.Instantiate(flight.Part.MuzzlePosition, Quaternion.Identity);
                    if (flight.Flyer == null) { EndAxeFlight(flight, true, now); axeFlights.RemoveAt(i); continue; }
                    PaintRuneOn(flight.Flyer, flight.Part);   // the flying axe is a model of its own
                    ShowAxeOnArm(flight.Part, false);
                }

                // Out: straight at the enemy it was thrown at (where it is now), else at the aimed point.
                // Back: straight at the mech, wherever it has gone.
                Vector3 home = Transform.WorldPosition + Vector3.Up * axeHeight;
                bool chasing = !flight.Returning && flight.Target != null && flight.Target.Entity != null
                               && flight.Target.Entity.IsAlive && flight.Target.Entity.IsActive;
                if (!flight.Returning && !flight.Lingering && flight.Target != null && !chasing) flight.Returning = true;   // its enemy is gone before it got there: come back
                Vector3 goal = flight.Returning ? home : chasing ? flight.Target.AimPosition : flight.AimPoint;
                Vector3 position = flight.Flyer.Transform.WorldPosition;
                Vector3 toGoal = goal - position;
                float distance = toGoal.Length;
                float step = flight.Lingering ? 0f : Math.Max(1f, axeSpeed) * deltaTime;
                bool arrived = !flight.Lingering && distance <= Math.Max(step, flight.Returning ? axeCatchRadius : 0.3f);
                if (flight.Lingering) { }                       // it hangs where it stopped
                else if (!arrived) position += toGoal * (step / distance);
                else if (!flight.Returning) position = goal;
                flight.Travelled += step;
                flight.Flyer.Transform.WorldPosition = position;
                if (flight.GiveUpAt <= 0f) flight.GiveUpAt = now + 2f * flight.Reach / Math.Max(1f, axeSpeed) + 3f + Math.Max(0f, axeLingerSeconds);

                // Hanging: the "already hit" list is emptied every axeLingerHitSeconds, so whatever stands in
                // it, or walks into it, keeps being hit.
                if (flight.Lingering && now >= flight.LingerNextHit)
                {
                    flight.HitOut.Clear();
                    flight.LingerNextHit = now + Math.Max(0.1f, axeLingerHitSeconds);
                }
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

                if (flight.Lingering)
                {
                    if (now >= flight.LingerUntil) { flight.Lingering = false; flight.Returning = true; }
                }
                else if (!flight.Returning)
                {
                    // At its goal, or at the end of its reach if the goal is further: it hangs there, then turns round.
                    if (arrived || flight.Travelled >= flight.Reach)
                    {
                        if (axeLingerSeconds > 0f)
                        {
                            flight.Lingering = true;
                            flight.LingerUntil = now + axeLingerSeconds;
                            flight.LingerNextHit = now + Math.Max(0.1f, axeLingerHitSeconds);
                        }
                        else flight.Returning = true;
                    }
                }
                else if (arrived || now >= flight.GiveUpAt) { EndAxeFlight(flight, true, now); axeFlights.RemoveAt(i); }
            }
        }

        // OnAnimationEvent: the torso's throw clip says Release: the axe thrown with that state leaves the hand this frame.
        void ReleaseAxeOnEvent(string state)
        {
            foreach (AxeFlight flight in axeFlights)
            {
                if (flight.Flyer != null || flight.ReleaseState == null || flight.ReleaseState != state) continue;
                flight.ReleaseAt = Time.ElapsedTime;
                flight.ReleaseState = null;
                return;
            }
        }

        void EndAxeFlight(AxeFlight flight, bool caught, float now)
        {
            if (flight.Flyer != null) { Entity.Destroy(flight.Flyer); flight.Flyer = null; }
            ShowAxeOnArm(flight.Part, true);
            if (caught && flight.Part.Entity.IsAlive)
            {
                MechAnimation.AxeCatch(AnimatorOf(flight.Part.Entity.FindChild("Model")));
            }
            flight.Weapon.SetReadyIn(now, caught ? Math.Max(0f, axeCatchSeconds) : 0f);
        }
    }
}
