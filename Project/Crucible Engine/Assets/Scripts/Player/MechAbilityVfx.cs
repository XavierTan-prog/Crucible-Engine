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
*                                         while it blocks damage (MechWeaponEffects.cs)
*      spinRing                           a flat ring (radius 0.5) kept on the
*                                         ground under the mech while Spin runs,
*                                         as wide as Spin's reach
*    Damage Amp also plays the torso's and head's PowerUp clip (Set 1).
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    /// <summary>
    /// The effect prefabs (Assets/Prefabs/VFX) are saved with their emitters stopped, so a spawned
    /// effect shows nothing until it is started: this starts every emitter on it and under it.
    /// </summary>
    public static class MechVfx
    {
        public static void Play(Entity effect)
        {
            if (effect == null || !effect.IsAlive) return;
            if (effect.HasComponent<ParticleEmitter>()) effect.ParticleEmitter.Restart();
            for (int i = 0; i < effect.Transform.ChildCount; i++) Play(effect.Transform.GetChild(i));
        }
    }

    public sealed partial class MechPlayer
    {
        // --- Ability / damage effects (MechAbilityVfx.cs) ------------------------------------ //
        public Prefab healVfx;
        public Prefab damageAmpVfx;
        public Prefab spinVfx;
        public Prefab jumpVfx;
        public Prefab hurtVfx;
        public Prefab spinRing;
        public float burstVfxSeconds = 3f;       // a one-burst effect is removed after this long
        // Damage Amp: the whole golem glows gold, pulsing, for as long as the buff lasts. Every body
        // model with a MaterialParams takes part (its colour is put back afterwards).
        public bool buffGlow = true;
        public float buffGlowStrength = 1f;      // 1 = up to about twice as bright; 0 = no glow
        public float buffGlowPulses = 1.5f;      // pulses per second
        public float hurtVfxInterval = 0.25f;

        bool vfxHooked;
        sealed class GlowPiece { public Entity Entity; public Vector3 Custom; public float Emissive; }
        readonly List<GlowPiece> glowPieces = new List<GlowPiece>();
        bool glowing;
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
                          : ability.Kind == MechAbilityKind.Spin ? spinVfx : null;
            if (effect != null)
            {
                Entity spawned = effect.Instantiate(Entity);   // a child: it follows the mech
                MechVfx.Play(spawned);
                if (spawned != null) Entity.Destroy(spawned, Math.Max(0.5f, ability.Def.AbilityDuration));
            }
            if (ability.Kind == MechAbilityKind.DamageAmp && Time.ElapsedTime >= torsoBusyUntil)
            {
                // The Set 1 power-up clip, on the parts that have one and are not mid-swing.
                foreach (Animator animator in new[] { AnimatorOf(TorsoVisual()), PartModelAnimator(MechSocket.Head) })
                    MechAnimation.PowerUp(animator);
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
            MechVfx.Play(spawned);
            if (spawned != null) Entity.Destroy(spawned, Math.Max(0.1f, burstVfxSeconds));
        }

        // UpdateBodyAnimation, every frame: the Damage Amp glow, and the short flash when a level is ready (the same
        // gold; the stronger of the two shows).
        void UpdateBuffGlow(float now)
        {
            bool amp = false;
            if (buffGlow && buffGlowStrength > 0f && !Health.IsDead)
                foreach (var ability in Abilities)
                    if (ability != null && ability.Kind == MechAbilityKind.DamageAmp && ability.IsActive(now)) { amp = true; break; }
            float flash = Health.IsDead ? 0f : ReadyFlash;
            if (!amp && !(flash > 0f)) { EndBuffGlow(); return; }
            if (!glowing)
            {
                glowing = true;
                AddGlowPiece(legsEntity);
                AddGlowPiece(TorsoVisual());
                for (int s = 0; s < SocketCount; s++)
                    if (mountedParts[s] != null && mountedParts[s].Entity.IsAlive) AddGlowPiece(mountedParts[s].Entity.FindChild("Model"));
            }
            float pulse = 0.5f + 0.5f * (float)Math.Sin(now * Math.PI * 2.0 * Math.Max(0.1f, buffGlowPulses));
            float k = Math.Max(flash, amp ? buffGlowStrength * (0.45f + 0.55f * pulse) : 0f);
            foreach (GlowPiece piece in glowPieces)
            {
                if (!piece.Entity.IsAlive) continue;
                MaterialParams look = piece.Entity.MaterialParams;
                bool tinted = piece.Custom.X != 0f || piece.Custom.Y != 0f || piece.Custom.Z != 0f;
                Vector3 b = tinted ? piece.Custom : Vector3.One;
                look.Custom = new Vector3(b.X * (1f + 1.3f * k), b.Y * (1f + 0.8f * k), b.Z * (1f + 0.15f * k));   // gold
                look.EmissiveScale = piece.Emissive * (1f + 2f * k);
            }
        }

        void AddGlowPiece(Entity entity)
        {
            if (entity == null || !entity.IsAlive || !entity.HasComponent<MaterialParams>()) return;
            MaterialParams look = entity.MaterialParams;
            glowPieces.Add(new GlowPiece { Entity = entity, Custom = look.Custom, Emissive = look.EmissiveScale });
        }

        void EndBuffGlow()
        {
            if (!glowing) return;
            glowing = false;
            foreach (GlowPiece piece in glowPieces)
            {
                if (!piece.Entity.IsAlive || !piece.Entity.HasComponent<MaterialParams>()) continue;
                piece.Entity.MaterialParams.Custom = piece.Custom;
                piece.Entity.MaterialParams.EmissiveScale = piece.Emissive;
            }
            glowPieces.Clear();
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
            float diameter = 2f * Math.Max(0.5f, spinRadius);
            spinRingEntity.Transform.WorldPosition = FeetPosition() + Vector3.Up * 0.08f;
            spinRingEntity.Transform.WorldRotation = Quaternion.Identity;
            spinRingEntity.Transform.Scale = new Vector3(diameter, 1f, diameter);
        }
    }
}
