/*************************************************************************
* \file:         EnemyEffects.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          24 December 2026
* \version       1.0
* \brief         What keeps running on golems after a hit. Burns for now; a
*                slow (stagger, frost) belongs here later.
*
* \details
*    Burn: damage in small bits over a few seconds. The golem glows but does
*    not flinch or flash (Enemy.ApplyQuietDamage), or it would twitch the
*    whole time.
*
*    The flames: most golems are nearly black, and a colour multiplied with
*    black stays black, so the glow alone is hardly seen. The effect is kept
*    on the golem and stopped when the burn ends; what still floats fades.
*    It has to loop, run without an end of its own (EffectLife, Longest
*    Seconds 0) and be made for a golem one metre wide, high and deep.
*
*    A second burn on the same golem never stacks. It starts the time again
*    and keeps the stronger of the two. The next bit of damage still comes
*    when it was due: if each hit moved it back, a Minigun hitting ten times
*    a second would keep a golem alight without ever hurting it.
*
*    One list for everyone, not something on each golem: golems without a
*    burn cost nothing, and the Zoo's placeholder enemies, which have no
*    Enemy script, can burn too (with plain damage, flames and no glow).
*
*    MechPlayer runs it (Update once a frame, also while the mech is dead)
*    and clears it when the player goes away: a static list outlives the
*    scene its golems were in.
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public static class EnemyEffects
    {
        sealed class Burning
        {
            public MechCombatTargets.Target Target;
            public Enemy Golem;             // null for something without an Enemy script
            public float PerTick, TickSeconds, NextTick;
            public int TicksLeft;
            public Entity Flames;           // null = none
        }

        static readonly List<Burning> burns = new List<Burning>();

        /// <summary>How many golems burn right now (tests and tuning).</summary>
        public static int BurningCount { get { return burns.Count; } }

        /// <summary>Sets a target alight: totalDamage spread evenly over seconds, one bit every tickSeconds.</summary>
        public static void Burn(MechCombatTargets.Target target, float totalDamage, float seconds, float tickSeconds, Color glow, Prefab flames = null)
        {
            if (target == null || target.Entity == null || !target.Entity.IsAlive || !(totalDamage > 0f)) return;
            if (!MechCombatTargets.All.Contains(target)) return;   // it died from the hit that would light it

            tickSeconds = Math.Max(0.1f, tickSeconds);
            int ticks = Math.Max(1, (int)Math.Round(seconds / tickSeconds));
            float perTick = totalDamage / ticks;

            Burning burn = Find(target);
            if (burn == null)
            {
                burn = new Burning
                {
                    Target = target, Golem = CombatHealth.Find(target.Entity) as Enemy,
                    TickSeconds = tickSeconds, NextTick = Time.ElapsedTime + tickSeconds
                };
                burns.Add(burn);
            }
            burn.TicksLeft = ticks;
            burn.PerTick = Math.Max(burn.PerTick, perTick);
            if (burn.Golem != null) burn.Golem.SetGlow(glow);
            if (burn.Flames == null) burn.Flames = LightUp(target, flames);
        }

        /// <summary>Once a frame: the burn damage that is due, and the end of burns that are over.</summary>
        public static void Update()
        {
            float now = Time.ElapsedTime;
            for (int i = burns.Count - 1; i >= 0; i--)   // backwards, because entries are taken out on the way
            {
                Burning burn = burns[i];
                bool gone = burn.Target.Entity == null || !burn.Target.Entity.IsAlive;
                if (!gone && now >= burn.NextTick)
                {
                    burn.NextTick += burn.TickSeconds;
                    burn.TicksLeft--;
                    if (MechCombatTargets.All.Contains(burn.Target))   // still alive and in the fight
                    {
                        if (burn.Golem != null) burn.Golem.ApplyQuietDamage(burn.PerTick);
                        else if (burn.Target.OnDamage != null) burn.Target.OnDamage(burn.PerTick, burn.Target.AimPosition);
                    }
                }
                bool dead = gone || !MechCombatTargets.All.Contains(burn.Target);
                if (!dead && burn.TicksLeft > 0) { Follow(burn); continue; }
                burns.RemoveAt(i);
                PutOut(burn.Flames);
                if (!gone && burn.Golem != null) burn.Golem.SetGlow(null);
            }
        }

        /// <summary>Forgets everything that runs (the player is going away, usually with the scene).</summary>
        public static void Clear()
        {
            foreach (Burning burn in burns) PutOut(burn.Flames);
            burns.Clear();
        }

        // ---- Flames ---------------------------------------------------------------------------

        // Scaled to the golem's collider: that spreads the flames over the whole golem and leaves each flame its size.
        static Entity LightUp(MechCombatTargets.Target target, Prefab flames)
        {
            if (flames == null) return null;
            Entity effect = Effect.Play(flames, target.AimPosition, target.Entity.Transform.WorldRotation);
            if (effect != null) effect.Transform.Scale = SizeOf(target.Entity);
            return effect;
        }

        static Vector3 SizeOf(Entity golem)
        {
            if (!golem.HasComponent<Collider>()) return new Vector3(1.5f, 1.5f, 1.5f);
            Collider shape = golem.Collider;
            float across = shape.Radius * 2f;
            Vector3 size = shape.Shape == ColliderShape.Box ? shape.Size
                         : new Vector3(across, shape.Shape == ColliderShape.Capsule ? shape.Height : across, across);
            Vector3 scale = golem.Transform.Scale;
            return new Vector3(Math.Abs(size.X * scale.X), Math.Abs(size.Y * scale.Y), Math.Abs(size.Z * scale.Z));
        }

        static void Follow(Burning burn)
        {
            if (burn.Flames == null || !burn.Flames.IsAlive) return;
            burn.Flames.Transform.Position = burn.Target.AimPosition;
            burn.Flames.Transform.Rotation = burn.Target.Entity.Transform.WorldRotation;
        }

        // Stops the emitters and lets the last flames fade; EffectLife gives the effect back after that.
        static void PutOut(Entity flames)
        {
            if (flames == null || !flames.IsAlive) return;
            // Not started yet (lit and put out within a frame): EffectLife would still start it, and it would burn forever.
            if (!StopEmitters(flames)) Effect.Stop(flames);
        }

        // On the entity and everything under it, because EffectLife starts them at every depth: a looping one
        // missed here would burn forever where the golem died. True if any was running.
        static bool StopEmitters(Entity part)
        {
            if (part == null || !part.IsAlive) return false;
            bool any = false;
            if (part.HasComponent<ParticleEmitter>() && part.ParticleEmitter.IsEmitting)
            {
                part.ParticleEmitter.Stop();
                any = true;
            }
            for (int i = 0; i < part.Transform.ChildCount; i++)
                if (StopEmitters(part.Transform.GetChild(i))) any = true;
            return any;
        }

        static Burning Find(MechCombatTargets.Target target)
        {
            foreach (Burning burn in burns) if (ReferenceEquals(burn.Target, target)) return burn;
            return null;
        }
    }
}
