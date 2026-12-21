/* Start Header ************************************************************************/
/*!
\file       Effect.cs
\brief      Plays an effect prefab, reusing finished copies instead of spawning and destroying
            one each time (a pool for each prefab).

                Effect.Play(prefab, position);
                Effect.Play(prefab, position, rotation, size);      // size 2 = twice as big as made

            The first plays spawn copies. When a copy's EffectLife ends it, the copy is switched
            off and kept; the next Play of that prefab switches it on again, puts it in its new
            place, and starts it afresh: its particles are started again, its trails forgotten,
            and its meshes' Effect Age begins at 0 with a new Effect Seed (the renderer does that
            for anything switched off and on). At most MostKept copies of a prefab are kept: one
            that ends beyond that is destroyed as before.

            The prefab needs EffectLife on its top entity with Play Particles on (the default):
            that is what ends a copy and what starts its particles. A prefab without EffectLife
            still plays, but nothing gives its copies back: end one yourself with Effect.Stop.

            A copy that is switched off is still in the scene: do not keep the entity Play
            returned for longer than the effect lasts, it may be playing somewhere else by then.
            A scene change destroys the copies; the pools notice and start again.

            Decoration only, and local: call it on every machine that should see the effect.
*/
/* End Header **************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public static class Effect
    {
        /// <summary>The most switched-off copies kept for one prefab. 0 = no reuse at all.</summary>
        public static int MostKept = 24;

        sealed class Pool
        {
            public readonly List<Entity> Kept = new List<Entity>();     // switched off, ready to play again
        }

        sealed class Copy
        {
            public Entity Entity;
            public Pool Pool;
            public Vector3 MadeScale;      // the top entity's scale as the prefab has it
            public bool Playing;
            public int ReleasedFrame;      // the frame it was switched off in
        }

        static readonly Dictionary<ulong, Pool> pools = new Dictionary<ulong, Pool>();
        static readonly Dictionary<ulong, Copy> copies = new Dictionary<ulong, Copy>();      // by entity (index and generation)
        static int playsSincePrune;

        /// <summary>How many copies were spawned, and how many plays reused one, since the game started (for tuning and tests).</summary>
        public static int Spawned { get; private set; }
        public static int Reused { get; private set; }

        static ulong KeyOf(Entity entity) { return ((ulong)entity.Generation << 32) | entity.Index; }

        public static Entity Play(Prefab prefab, Vector3 position)
        {
            return Play(prefab, position, Quaternion.Identity, 1f);
        }

        /// <summary>
        /// Plays the prefab at a place, turned, `size` times as big as it was made. Returns the
        /// copy's top entity (to place it more exactly, or to end it early with Stop), or null.
        /// </summary>
        public static Entity Play(Prefab prefab, Vector3 position, Quaternion rotation, float size = 1f)
        {
            if (prefab == null) return null;
            if (!(size > 0f)) size = 1f;
            if (++playsSincePrune >= 256) Prune();

            Pool pool;
            if (!pools.TryGetValue(prefab.Id, out pool)) { pool = new Pool(); pools[prefab.Id] = pool; }

            // A kept copy, if one is still there (a scene change may have destroyed them).
            // Not one switched off this very frame: the renderer has to see it gone for a frame
            // before it gives its meshes a new Effect Age, so that one waits for the next play.
            int frame = Time.FrameCount;
            for (int i = pool.Kept.Count - 1; i >= 0; i--)
            {
                Entity kept = pool.Kept[i];
                Copy copy;
                if (kept == null || !kept.IsAlive || !copies.TryGetValue(KeyOf(kept), out copy)) { pool.Kept.RemoveAt(i); continue; }
                if (copy.ReleasedFrame == frame) continue;
                pool.Kept.RemoveAt(i);
                kept.Transform.Position = position;
                kept.Transform.Rotation = rotation;
                kept.Transform.Scale = copy.MadeScale * size;
                kept.SetActive(true);
                copy.Playing = true;
                Trail.ClearAll(kept);
                EffectLife life = kept.GetComponent<EffectLife>();
                if (life != null) life.Replay();
                ++Reused;
                return kept;
            }

            Entity spawned = prefab.Instantiate(position, rotation);
            if (spawned == null) return null;
            Vector3 made = spawned.Transform.Scale;
            if (size != 1f) spawned.Transform.Scale = made * size;
            copies[KeyOf(spawned)] = new Copy { Entity = spawned, Pool = pool, MadeScale = made, Playing = true };
            ++Spawned;
            return spawned;       // its EffectLife starts it next frame, as for any spawned prefab
        }

        /// <summary>Ends a copy Play returned, now: kept for the next Play, or destroyed when enough are kept. Anything else is destroyed.</summary>
        public static void Stop(Entity effect)
        {
            if (effect == null || !effect.IsAlive) return;
            if (!Release(effect)) Entity.Destroy(effect);
        }

        /// <summary>
        /// EffectLife calls this when a copy has finished. True: the copy was switched off and kept,
        /// and must not be destroyed. False: not one of Play's copies, or enough are kept already.
        /// </summary>
        public static bool Release(Entity effect)
        {
            Copy copy;
            if (effect == null || !effect.IsAlive || !copies.TryGetValue(KeyOf(effect), out copy)) return false;
            if (!copy.Playing) return true;                      // already given back
            if (copy.Pool.Kept.Count >= Math.Max(0, MostKept))
            {
                copies.Remove(KeyOf(effect));
                return false;
            }
            copy.Playing = false;
            copy.ReleasedFrame = Time.FrameCount;
            effect.SetActive(false);
            copy.Pool.Kept.Add(effect);
            return true;
        }

        /// <summary>Is this one of Play's copies, playing now?</summary>
        public static bool IsPlaying(Entity effect)
        {
            Copy copy;
            return effect != null && effect.IsAlive && copies.TryGetValue(KeyOf(effect), out copy) && copy.Playing;
        }

        /// <summary>How many copies of the prefab are switched off and kept now.</summary>
        public static int KeptOf(Prefab prefab)
        {
            Pool pool;
            if (prefab == null || !pools.TryGetValue(prefab.Id, out pool)) return 0;
            int alive = 0;
            foreach (Entity kept in pool.Kept) if (kept != null && kept.IsAlive) ++alive;
            return alive;
        }

        // Copies whose entity is gone (destroyed by a scene change, or by someone's own Destroy) are forgotten.
        static void Prune()
        {
            playsSincePrune = 0;
            var gone = new List<ulong>();
            foreach (KeyValuePair<ulong, Copy> entry in copies)
                if (entry.Value.Entity == null || !entry.Value.Entity.IsAlive) gone.Add(entry.Key);
            foreach (ulong key in gone) copies.Remove(key);
            foreach (Pool pool in pools.Values) pool.Kept.RemoveAll(kept => kept == null || !kept.IsAlive);
        }
    }
}
