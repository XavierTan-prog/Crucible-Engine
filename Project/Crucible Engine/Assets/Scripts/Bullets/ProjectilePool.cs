/*************************************************************************
* \file:         ProjectilePool.cs
* \brief         Reuses projectile entities instead of spawning and
*                destroying one per shot.
*
* \details
*    Spawning a projectile prefab costs about 0.25 ms plus its script
*    starting up the next frame, and destroying it costs again; switching a
*    kept one off and back on costs about 0.01 ms. A dense pattern (a
*    spiral, a rocket salvo, a sparkler) fires hundreds a second, so:
*
*      Spawn(prefab, position, rotation)
*          an idle copy of that prefab, moved there and switched on, or a
*          new one if there is none idle. Then fire it as usual
*          (MechProjectile.Fire).
*      Release(entity)
*          a projectile that is done: switched off and kept for the next
*          Spawn. false if the pool did not make it (or keeps enough idle
*          copies already) - destroy it then, as before.
*
*    One pool per prefab (Prefab compares by its asset). Idle copies are
*    switched-off entities of the current scene: a scene change destroys
*    them, and the pool drops copies that no longer exist. At most
*    MaxIdlePerPrefab idle copies of each prefab are kept.
*
*    Used by WeaponShots, BulletVolleys and MechProjectile (child bullets
*    and the end of a flight).
**************************************************************************/
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public static class ProjectilePool
    {
        /// <summary>Idle copies kept per prefab; more are destroyed when released.</summary>
        public const int MaxIdlePerPrefab = 256;

        static readonly Dictionary<Prefab, Stack<Entity>> idle = new Dictionary<Prefab, Stack<Entity>>();
        static readonly Dictionary<ulong, KeyValuePair<Entity, Prefab>> made = new Dictionary<ulong, KeyValuePair<Entity, Prefab>>();   // every copy the pool made

        /// <summary>Copies spawned new / taken from the idle ones (for tests and the profiler).</summary>
        public static int Created { get; private set; }
        public static int Reused { get; private set; }

        /// <summary>Idle copies of this prefab right now.</summary>
        public static int IdleCount(Prefab prefab)
        {
            Stack<Entity> stack;
            return prefab != null && idle.TryGetValue(prefab, out stack) ? stack.Count : 0;
        }

        static ulong Key(Entity e) { return ((ulong)e.Generation << 32) | e.Index; }

        /// <summary>A copy of prefab at position / rotation, switched on: an idle one if any, else a new one.</summary>
        public static Entity Spawn(Prefab prefab, Vector3 position, Quaternion rotation)
        {
            if (prefab == null) return null;
            Stack<Entity> stack;
            if (idle.TryGetValue(prefab, out stack))
                while (stack.Count > 0)
                {
                    Entity copy = stack.Pop();
                    if (copy == null || !copy.IsAlive) { if (copy != null) made.Remove(Key(copy)); continue; }   // gone with a scene change
                    copy.Transform.WorldPosition = position;   // moved before it shows, so it never flashes where it was
                    copy.Transform.WorldRotation = rotation;
                    copy.SetActive(true);
                    Reused++;
                    return copy;
                }
            Entity fresh = prefab.Instantiate(position, rotation);
            if (fresh == null) return null;
            if (made.Count > 4096) Prune();
            made[Key(fresh)] = new KeyValuePair<Entity, Prefab>(fresh, prefab);
            Created++;
            return fresh;
        }

        /// <summary>Takes back a finished projectile (switched off, kept). false: not the pool's, or
        /// enough idle copies already - destroy it instead.</summary>
        public static bool Release(Entity entity)
        {
            if (entity == null || !entity.IsAlive) return false;
            KeyValuePair<Entity, Prefab> entry;
            ulong key = Key(entity);
            if (!made.TryGetValue(key, out entry)) return false;
            Prefab prefab = entry.Value;
            Stack<Entity> stack;
            if (!idle.TryGetValue(prefab, out stack)) idle[prefab] = stack = new Stack<Entity>();
            if (stack.Count >= MaxIdlePerPrefab) { made.Remove(key); return false; }
            entity.SetActive(false);
            stack.Push(entity);
            return true;
        }

        // Forgets copies that no longer exist (scene changes), so the table doesn't grow forever.
        static void Prune()
        {
            var gone = new List<ulong>();
            foreach (var pair in made)
                if (pair.Value.Key == null || !pair.Value.Key.IsAlive) gone.Add(pair.Key);
            foreach (ulong key in gone) made.Remove(key);
        }
    }
}
