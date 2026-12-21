/*************************************************************************
* \file:         MechSetAbilities.cs
* \brief         MechPlayer, part: the Spinner set's head and legs abilities.
*                  Shield head (Tab)      Dome: a dome that stops enemy projectiles.
*                  Big Ball legs (Space)  SpeedBoost: x1.7 walking / running speed.
*                Both start their cooldown when the effect ends
*                (PartData.CooldownAfterEffect); the HUD greys them out until then.
*                The Spinner torso's own ability is not here (a teammate's work).
*
* \details
*    Dome. Raised on the ground under the mech, AbilityPower metres radius, for
*    AbilityDuration. It moves with the mech (shieldDomeFollows; untick it to
*    leave it where it was raised, like Gibraltar's). The look is
*    shieldDomePrefab (a see-through lattice sphere, Prefabs/Player/Shield
*    Dome) scaled to the radius; the blocking is MechProjectileShields, so a
*    missing prefab only loses the look.
*
*    An enemy shot stopped on the dome shows where it hit: shieldHitPrefab
*    (a ripple, VFX/ShieldHit.cs; Docs/Effects.md, "A hit on a shield") is
*    played on the dome at that point. No prefab = no ripple, nothing else
*    changes.
*
*    Death ends every running effect (the cooldown of these two starts then).
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    public sealed partial class MechPlayer
    {
        // --- Big Ball legs ---------------------------------------------------------------------- //
        public AudioClip speedBoostSound;              // the speed boost starts
        public float speedBoostVolume = 1f;

        // --- Shield head ------------------------------------------------------------------------- //
        public Prefab shieldDomePrefab;                // the dome's look: a sphere of diameter 1, scaled to the radius
        public Prefab shieldHitPrefab;                 // the ripple where an enemy shot is stopped on the dome (ShieldHit.cs); none = no ripple
        public bool shieldDomeFollows = true;          // true: moves with the mech; false: stays where it was raised (Gibraltar)
        public AudioClip domeSound;                    // the dome goes up
        public float domeVolume = 1f;

        /// <summary>The Shield head's dome is up.</summary>
        public bool DomeRaised { get { return domeUp; } }
        public Vector3 DomeCentre { get { return domeCentre; } }
        public float DomeRadius { get { return domeRadius; } }

        /// <summary>Walking / running speed scale from a running SpeedBoost (1 when none).</summary>
        public float AbilitySpeedMultiplier
        {
            get
            {
                MechAbility boost = ActiveAbility(MechAbilityKind.SpeedBoost);
                return boost != null ? 1f + boost.Power / 100f : 1f;
            }
        }

        bool domeUp, domeWarned;
        Vector3 domeCentre;
        float domeRadius;
        Entity domeVisual;

        MechAbility ActiveAbility(MechAbilityKind kind)
        {
            if (Abilities == null) return null;
            float now = Time.ElapsedTime;
            foreach (var ability in Abilities)
                if (ability != null && ability.Kind == kind && ability.IsActive(now)) return ability;
            return null;
        }

        // RequestAbility, once the ability was accepted: what starts with it.
        void StartSetAbility(MechAbility ability)
        {
            switch (ability.Kind)
            {
                case MechAbilityKind.SpeedBoost:
                    PlaySound2D(speedBoostSound, speedBoostVolume);
                    break;
                case MechAbilityKind.Dome:
                    RaiseDome(ability.Power);
                    PlaySound2D(domeSound, domeVolume);
                    break;
            }
        }

        // Every frame after movement: the dome follows the mech, and comes down when its time is up.
        void UpdateSetAbilities()
        {
            if (!domeUp) return;
            if (ActiveAbility(MechAbilityKind.Dome) == null || IsDead) LowerDome();
            else if (shieldDomeFollows) PlaceDome(GroundBelow(Transform.WorldPosition));
        }

        void RaiseDome(float radius)
        {
            domeRadius = Math.Max(0.5f, radius);
            domeUp = true;
            if (domeVisual == null || !domeVisual.IsAlive)
            {
                domeVisual = shieldDomePrefab != null ? shieldDomePrefab.Instantiate() : null;
                if (domeVisual == null && !domeWarned)
                {
                    domeWarned = true;
                    Log.Warning("MechPlayer: no Shield Dome Prefab set; the dome blocks shots but cannot be seen.");
                }
            }
            if (domeVisual != null) domeVisual.Transform.Scale = Vector3.One * (domeRadius * 2f);
            PlaceDome(GroundBelow(Transform.WorldPosition));
        }

        void PlaceDome(Vector3 centre)
        {
            domeCentre = centre;
            MechProjectileShields.Raise(Entity, domeCentre, domeRadius);
            if (domeVisual != null && domeVisual.IsAlive) domeVisual.Transform.WorldPosition = domeCentre;
        }

        void LowerDome()
        {
            domeUp = false;
            MechProjectileShields.Lower(Entity);
            if (domeVisual != null && domeVisual.IsAlive) Destroy(domeVisual);
            domeVisual = null;
        }

        /// <summary>
        /// An enemy shot was stopped on this mech's dome at <paramref name="point"/>
        /// (MechProjectileShields.CountAbsorbed): the ripple is played there. It is a child of the
        /// dome's look, so it follows the dome and goes when the dome comes down.
        /// </summary>
        public void ShowDomeHit(Vector3 point)
        {
            if (!domeUp || domeVisual == null || !domeVisual.IsAlive) return;
            CombatVfx.ShieldBlocked(shieldHitPrefab, domeVisual, point);
        }

        // Death (or a respawn): every running effect stops, the dome with it.
        void EndAbilityEffects(float now)
        {
            if (Abilities != null) foreach (var ability in Abilities) if (ability != null) ability.EndEffect(now);
            if (domeUp) LowerDome();
        }
    }
}
