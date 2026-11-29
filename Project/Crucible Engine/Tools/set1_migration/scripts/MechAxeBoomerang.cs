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
*      flight           a loop, level with the ground: out along the mech's facing to
*                       axeReachGolems, bulging axeArcWidth to one side going out and
*                       to the other coming back, and ending at wherever the mech is
*                       THEN. Every enemy within axeHitRadius of it is hit once on the
*                       way out and once on the way back (the weapon's damage each).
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
        public float axeReachGolems = 3.5f;         // how far out it goes (never beyond the weapon's range)
        public float axeArcWidth = 4f;              // metres it swings out to the side of the straight line
        public float axeSpeed = 24f;                // metres per second along the loop
        public float axeHitRadius = 1.6f;           // metres from the axe that count as hit
        public float axeHeight = 0.4f;              // above the mech's centre
        public float axeCatchSeconds = 0.3f;        // after the catch, before the next throw

        sealed class AxeFlight
        {
            public MechWeapon Weapon; public MechPart Part; public Entity Flyer;
            public float ReleaseAt, Duration, Reach, Damage, Progress; public int Attack;
            public Vector3 From, Forward, Side;
            public readonly List<MechCombatTargets.Target> HitOut = new List<MechCombatTargets.Target>();
            public readonly List<MechCombatTargets.Target> HitBack = new List<MechCombatTargets.Target>();
        }
        readonly List<AxeFlight> axeFlights = new List<AxeFlight>();

        // ResolveHit: true when this attack is a boomerang throw (and so not a projectile).
        bool BeginAxeThrow(MechWeapon weapon)
        {
            if (axeBoomerang == null || weapon == null || weapon.Def.Id != "throwing_axe") return false;
            MechPart part = mountedParts[(int)weapon.Socket];
            if (part == null) return false;
            float now = Time.ElapsedTime;
            float reach = Math.Max(2f, Math.Min(weapon.Def.Range, axeReachGolems * MechPartDef.MetresPerGolem));
            // The loop is about 2.3 x its reach long.
            float duration = Math.Max(0.4f, 2.3f * reach / Math.Max(1f, axeSpeed));
            int side = weapon.Socket == MechSocket.ArmR ? 1 : -1;   // it leaves toward its own arm's side
            Vector3 forward = MechMath.Flat(Transform.Forward).Normalized;
            axeFlights.Add(new AxeFlight
            {
                Weapon = weapon, Part = part, ReleaseAt = now + Math.Max(0f, axeReleaseSeconds), Duration = duration, Reach = reach,
                Damage = weapon.Def.Damage * DamageMultiplier, Attack = hitSoundAttack,
                Forward = forward, Side = Vector3.Cross(forward, Vector3.Up).Normalized * side,
            });
            weapon.SetReadyIn(now, axeReleaseSeconds + duration + 5f);   // until the catch sets the real time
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
                    flight.From = flight.Part.MuzzlePosition;
                    flight.Flyer = axeBoomerang.Instantiate(flight.From, Quaternion.Identity);
                    if (flight.Flyer == null) { EndAxeFlight(flight, true, now); axeFlights.RemoveAt(i); continue; }
                    ShowAxeOnArm(flight.Part, false);
                }

                flight.Progress += deltaTime / flight.Duration;
                float t = Math.Min(1f, flight.Progress);
                // Out and back along the facing it was thrown on, swinging wide of the line one way then the other,
                // while the straight line's own end slides to where the mech is now.
                Vector3 home = Transform.WorldPosition + Vector3.Up * axeHeight;
                Vector3 line = flight.From + (home - flight.From) * t;
                float ahead = (float)Math.Sin(Math.PI * t) * flight.Reach;
                float aside = (float)Math.Sin(2.0 * Math.PI * t) * axeArcWidth;
                Vector3 position = line + flight.Forward * ahead + flight.Side * aside;
                flight.Flyer.Transform.WorldPosition = position;

                List<MechCombatTargets.Target> hit = t < 0.5f ? flight.HitOut : flight.HitBack;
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

                if (t >= 1f) { EndAxeFlight(flight, true, now); axeFlights.RemoveAt(i); }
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
