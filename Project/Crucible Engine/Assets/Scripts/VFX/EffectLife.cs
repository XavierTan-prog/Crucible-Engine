/*************************************************************************
* \file:         EffectLife.cs
* \date          13 December 2026
* \version       1.0
* \brief         Put this on the top entity of an effect prefab and the
*                effect looks after itself: it starts when it is spawned and
*                is removed when it has finished. Whoever spawns it only
*                has to spawn it.
*
* \details
*    What it does, on each machine that spawns the effect:
*      - starts every ParticleEmitter on the effect and under it (the effect
*        prefabs are saved with their emitters stopped);
*      - removes the effect after `seconds`. With `seconds` at 0 it waits
*        until every particle has gone, then removes it.
*
*    The effect's meshes need nothing from this script. A shader graph reads
*    how long its mesh has been there with the Effect Age and Effect Progress
*    nodes, and the Renderer starts that clock itself when the mesh appears.
*    For a mesh that dissolves over one second, give Effect Progress 1 second
*    in the graph and give this script 1 second too.
*
*    An effect is decoration: spawn it on each machine from the event that
*    caused it. It must not be a network object.
*
*        Entity blast = explosionPrefab.Instantiate(position, Quaternion.Identity);
*        // nothing else: EffectLife on the prefab plays it and removes it
*
**************************************************************************/
namespace Crucible.Scripts
{
    public sealed class EffectLife : EntityScript
    {
        /// <summary>
        /// How long the effect lives, in seconds. 0 = until its particles have gone (an effect
        /// with no particles is then left alone, for whoever spawned it to remove).
        /// </summary>
        public float seconds = 0f;

        /// <summary>Start every particle emitter on the effect when it appears.</summary>
        public bool playParticles = true;

        /// <summary>
        /// Only when seconds is 0: remove the effect after this long even if particles are still
        /// alive, so that an emitter left on Loop cannot keep it forever. 0 = no limit.
        /// </summary>
        public float longestSeconds = 15f;

        // Emitters report their particles as of the last frame, and a started emitter needs a
        // frame before it counts as emitting: do not look sooner than this.
        const float FirstLook = 0.25f;

        float age;
        bool hasParticles;
        bool removed;
        bool begun;
        // The effect's layers (children with an EffectLayer), found at each play.
        readonly System.Collections.Generic.List<EffectLayer> layers = new System.Collections.Generic.List<EffectLayer>();

        /// <summary>
        /// Starts the effect's life over: Effect.Play calls this when it plays a kept copy again
        /// (OnCreate only runs the first time).
        /// </summary>
        public void Replay()
        {
            Begin();
        }

        void Begin()
        {
            begun = true;
            age = 0f;
            removed = false;
            layers.Clear();
            hasParticles = Visit(Entity, playParticles, layers, true);
        }

        public override void OnUpdate(float deltaTime)
        {
            // The first play begins here, not in OnCreate: by the first update every script of the
            // spawned prefab exists, so the children's EffectLayers can be found.
            if (!begun) Begin();
            if (removed) return;
            age += deltaTime;
            if (seconds > 0f)
            {
                if (age >= seconds) End();
                return;
            }
            if ((!hasParticles && layers.Count == 0) || age < FirstLook) return;
            bool tooLong = longestSeconds > 0f && age >= longestSeconds;
            if (tooLong || (!AnyPending() && !AnyAlive(Entity))) End();
        }

        // Is a layer still to start, or still running to an end of its own?
        bool AnyPending()
        {
            foreach (EffectLayer layer in layers)
                if (layer != null && layer.IsPending) return true;
            return false;
        }

        // The effect is over: a copy played by Effect.Play is switched off and kept for the next
        // play; anything else is removed.
        void End()
        {
            removed = true;
            if (!Effect.Release(Entity)) Destroy(Entity);
        }

        // Starts every emitter on the entity and under it, if asked. True if there is one at all.
        // A child with an EffectLayer is a layer of the timeline: it is armed instead, and what
        // is on it and under it is its own to start, at its own time.
        static bool Visit(Entity entity, bool play, System.Collections.Generic.List<EffectLayer> found, bool top)
        {
            if (entity == null || !entity.IsAlive) return false;
            if (!top)
            {
                EffectLayer layer = entity.GetComponent<EffectLayer>();
                if (layer != null)
                {
                    found.Add(layer);
                    layer.Arm();
                    return HasEmitter(entity);
                }
            }
            bool any = false;
            if (entity.HasComponent<ParticleEmitter>())
            {
                any = true;
                if (play) entity.ParticleEmitter.Restart();
            }
            for (int i = 0; i < entity.Transform.ChildCount; i++)
                if (Visit(entity.Transform.GetChild(i), play, found, false)) any = true;
            return any;
        }

        static bool HasEmitter(Entity entity)
        {
            if (entity == null || !entity.IsAlive) return false;
            if (entity.HasComponent<ParticleEmitter>()) return true;
            for (int i = 0; i < entity.Transform.ChildCount; i++)
                if (HasEmitter(entity.Transform.GetChild(i))) return true;
            return false;
        }

        // Is any emitter on the entity or under it still emitting, or with particles alive?
        static bool AnyAlive(Entity entity)
        {
            if (entity == null || !entity.IsAlive) return false;
            if (entity.HasComponent<ParticleEmitter>() && entity.ParticleEmitter.IsAlive) return true;
            for (int i = 0; i < entity.Transform.ChildCount; i++)
                if (AnyAlive(entity.Transform.GetChild(i))) return true;
            return false;
        }
    }
}
