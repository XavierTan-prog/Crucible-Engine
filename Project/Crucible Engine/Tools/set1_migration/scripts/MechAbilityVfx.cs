/*************************************************************************
* \file:         MechAbilityVfx.cs
* \date          29 November 2026
* \version       1.0
* \brief         MechPlayer's ability and damage effects: the team's VFX
*                prefabs (Assets/Prefabs/VFX) spawned when an ability starts
*                or the mech is hurt, and the Spinner's circle of damage.
*
* \details
*    Every slot is optional: an empty one spawns nothing.
*      healVfx / damageAmpVfx / spinVfx   looping effects; follow the mech for the
*                                         ability's duration, then are removed
*      jumpVfx                            one burst at the feet
*      hurtVfx                            one burst at the chest per hit, at most
*                                         one every hurtVfxInterval seconds
*      shieldVfx                          the Dome head's Shield: a sphere round the mech
*                                         while it blocks damage (MechWeaponEffects.cs)
*      spinRing                           a flat ring (radius 0.5) kept on the
*                                         ground under the mech while Spin runs,
*                                         as wide as the Spin melee reach
*    Damage Amp also plays the torso's and head's PowerUp clip (Set 1).
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    public sealed partial class MechPlayer
    {
        // --- Ability / damage effects (MechAbilityVfx.cs) ------------------------------------ //
        public Prefab healVfx;
        public Prefab damageAmpVfx;
        public Prefab spinVfx;
        public Prefab jumpVfx;
        public Prefab hurtVfx;
        public Prefab spinRing;
        public Prefab shieldVfx;                 // the Dome head's shield: a 1 m sphere, scaled to shieldVfxDiameter round the mech
        public float shieldVfxDiameter = 5f;
        public float burstVfxSeconds = 3f;       // a one-burst effect is removed after this long
        public float hurtVfxInterval = 0.25f;

        bool vfxHooked;
        float lastHurtVfxAt = -10f;
        Entity spinRingEntity;

        // BuildLoadout (first frame): listen to this mech's own events, once.
        void HookAbilityVfx()
        {
            if (vfxHooked) return;
            vfxHooked = true;
            AbilityActivated += OnAbilityVfx;
            Health.Damaged += amount => OnHurtVfx();
        }

        Vector3 FeetPosition()
        {
            return Transform.WorldPosition - Vector3.Up * (body != null ? body.Height * 0.5f : 1f);
        }

        void OnAbilityVfx(MechAbility ability)
        {
            if (ability == null) return;
            if (ability.Kind == MechAbilityKind.Jump)
            {
                SpawnBurst(jumpVfx, FeetPosition());
                return;
            }
            Prefab effect = ability.Kind == MechAbilityKind.Heal ? healVfx
                          : ability.Kind == MechAbilityKind.DamageAmp ? damageAmpVfx
                          : ability.Kind == MechAbilityKind.Spin ? spinVfx
                          : ability.Kind == MechAbilityKind.Shield ? shieldVfx : null;
            if (effect != null)
            {
                Entity spawned = effect.Instantiate(Entity);   // a child: it follows the mech
                if (spawned != null && ability.Kind == MechAbilityKind.Shield)
                    spawned.Transform.Scale = Vector3.One * Math.Max(0.5f, shieldVfxDiameter);
                if (spawned != null) Entity.Destroy(spawned, Math.Max(0.5f, ability.Def.AbilityDuration));
            }
            if (ability.Kind == MechAbilityKind.DamageAmp && Time.ElapsedTime >= torsoBusyUntil)
            {
                // The Set 1 power-up clip, on the parts that have one and are not mid-swing.
                foreach (Animator animator in new[] { AnimatorOf(TorsoVisual()), PartModelAnimator(MechSocket.Head) })
                    if (animator != null) animator.SetTrigger("PowerUp");
                torsoBusyUntil = Time.ElapsedTime + 2f;
            }
        }

        void OnHurtVfx()
        {
            float now = Time.ElapsedTime;
            if (hurtVfx == null || now - lastHurtVfxAt < hurtVfxInterval) return;
            lastHurtVfxAt = now;
            SpawnBurst(hurtVfx, Transform.WorldPosition + Vector3.Up * 0.5f);
        }

        void SpawnBurst(Prefab effect, Vector3 position)
        {
            if (effect == null) return;
            Entity spawned = effect.Instantiate(position, Quaternion.Identity);
            if (spawned != null) Entity.Destroy(spawned, Math.Max(0.1f, burstVfxSeconds));
        }

        // UpdateBodyAnimation, every frame: the Spinner's circle of damage, on the ground under the mech.
        void UpdateSpinRing()
        {
            if (!spinning)
            {
                if (spinRingEntity != null) { Entity.Destroy(spinRingEntity); spinRingEntity = null; }
                return;
            }
            if (spinRing == null) return;
            if (spinRingEntity == null || !spinRingEntity.IsAlive)
            {
                spinRingEntity = spinRing.Instantiate(FeetPosition(), Quaternion.Identity);
                if (spinRingEntity == null) return;
            }
            float diameter = 2f * Math.Max(0.5f, spinMeleeReachGolems * MechPartDef.MetresPerGolem);
            spinRingEntity.Transform.WorldPosition = FeetPosition() + Vector3.Up * 0.06f;
            spinRingEntity.Transform.WorldRotation = Quaternion.Identity;
            spinRingEntity.Transform.Scale = new Vector3(diameter, 1f, diameter);
        }
    }
}
