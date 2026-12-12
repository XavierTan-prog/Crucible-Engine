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

        public override void OnCreate()
        {
            hasParticles = Visit(Entity, playParticles);
            if (seconds > 0f)
            {
                removed = true;
                Destroy(Entity, seconds);
            }
        }

        public override void OnUpdate(float deltaTime)
        {
            if (removed || !hasParticles) return;
            age += deltaTime;
            if (age < FirstLook) return;
            bool tooLong = longestSeconds > 0f && age >= longestSeconds;
            if (tooLong || !AnyAlive(Entity))
            {
                removed = true;
                Destroy(Entity);
            }
        }

        // Starts every emitter on the entity and under it, if asked. True if there is one at all.
        static bool Visit(Entity entity, bool play)
        {
            if (entity == null || !entity.IsAlive) return false;
            bool found = false;
            if (entity.HasComponent<ParticleEmitter>())
            {
                found = true;
                if (play) entity.ParticleEmitter.Restart();
            }
            for (int i = 0; i < entity.Transform.ChildCount; i++)
                if (Visit(entity.Transform.GetChild(i), play)) found = true;
            return found;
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
