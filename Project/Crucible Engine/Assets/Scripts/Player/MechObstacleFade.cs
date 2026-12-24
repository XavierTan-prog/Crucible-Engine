/*************************************************************************
* \file:         MechObstacleFade.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          23 December 2026
* \version       1.0
* \brief         Makes obstacles near the camera partly see-through, in a
*                pattern of small squares, while they are in the way of the
*                mech or of the centre dot.
*
* \details
*    A plain object owned by MechPlayer (MechPlayer.Obstacles.cs), like
*    MechCameraObstacles. Every frame:
*
*      1. two paths from the camera are checked for obstacles: to the mech,
*         and straight ahead to the centre dot. Both end Distance metres from
*         the camera, so a tree further away never fades.
*      2. what is on a path eases towards Strength, the rest back to solid.
*      3. MeshRenderer.FadeThisFrame passes it on to the renderer, which
*         leaves out that share of the object's squares (SurfaceTemplate.slang).
*         It lasts one frame, so nothing stays see-through if this stops.
*
*    An obstacle is in the way when its collider is within PathRadius of a path,
*    or when what is drawn of it is within LeafWidth. The second is for leaves:
*    a tree's collider is only its trunk, which can be behind the camera while
*    the leaves fill the screen. That test goes through the mesh, so it is asked
*    only of obstacles whose collider is within LeafReach. Unity has no such fade built in either: there it is usually a
*    script like this one plus a dithered shader.
*
*    Never faded: the ground, anything wider than MaxWidth (the invisible
*    walls round a level, a floor made of a box), and meshes without a
*    collider.
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class MechObstacleFade
    {
        // MechPlayer copies its Inspector fields in.
        public float Distance = 9.5f;     // metres from the camera
        public float Strength = 0.6f;     // the share of the squares left out: 0 = solid, 1 = gone
        public float PathRadius = 1.5f;   // metres to each side of a path that still count as in the way
        public float LeafWidth = 1f;      // the same for what is drawn of it, such as leaves; 0 = colliders only
        public float MaxWidth = 6f;       // metres: wider obstacles stay solid
        public float Seconds = 0.2f;      // to fade out, and to come back

        const float LeafReach = 8f;       // metres from a trunk to its furthest leaves: 5.2 times the biggest scale in a level, 1.3, and some room
        const float HoldMargin = 0.3f;    // metres: a faded one must be this much further away to come back, or it could flicker at the edge

        // An obstacle nearby, faded or not. Kept while it is near, so its meshes are looked up only once.
        sealed class Nearby
        {
            public Entity Obstacle;       // the one with the collider
            public MeshRenderer[] Meshes; // everything drawn for it; null = too wide to fade, not looked up
            public float Width;
            public float Amount;          // 0 = solid
            public bool Near, InTheWay;
        }

        readonly List<Nearby> nearby = new List<Nearby>();
        readonly Entity[] found = new Entity[128];

        /// <summary>How many obstacles are not solid right now.</summary>
        public int Count
        {
            get
            {
                int count = 0;
                foreach (Nearby n in nearby) if (n.Amount > 0f) count++;
                return count;
            }
        }

        /// <summary>One frame. on = false lets everything come back.</summary>
        public void Update(Vector3 eye, Vector3 mech, Vector3 forward, Entity ignore, float deltaTime, bool on)
        {
            foreach (Nearby n in nearby) n.Near = n.InTheWay = false;
            if (on && Strength > 0f)
            {
                if (LeafWidth > 0f)
                {
                    // Round the whole of both paths, and behind the camera as well.
                    int count = Physics.OverlapSphereNonAlloc(eye + forward * (Distance * 0.5f), Distance * 0.5f + LeafReach, found,
                                                              LayerMask.GetMask(PhysicsLayer.NonMoving), ignore);
                    for (int i = 0; i < count; i++) Know(found[i]);
                }
                Vector3 toMech = mech - eye;
                float away = toMech.Length;
                if (away > 0.1f) Check(eye, toMech * (1f / away), Math.Min(away, Distance), ignore);
                Check(eye, forward, Distance, ignore);
            }

            float share = Seconds < 1e-4f ? 1f : MechMath.Damp(4.6f / Seconds, deltaTime);   // 99% of the way after Seconds
            for (int i = nearby.Count - 1; i >= 0; i--)
            {
                Nearby n = nearby[i];
                n.Amount += ((n.InTheWay ? MechMath.Clamp01(Strength) : 0f) - n.Amount) * share;
                if (!n.InTheWay && n.Amount < 0.01f) n.Amount = 0f;
                if (!n.Obstacle.IsAlive || (!n.Near && n.Amount <= 0f)) { nearby.RemoveAt(i); continue; }
                if (n.Amount > 0f) foreach (MeshRenderer mesh in n.Meshes) mesh.FadeThisFrame(n.Amount);
            }
        }

        // The entry of an obstacle, a new one if need be.
        Nearby Know(Entity obstacle)
        {
            Nearby known = null;
            foreach (Nearby n in nearby) if (n.Obstacle == obstacle) { known = n; break; }
            if (known == null)
            {
                known = new Nearby { Obstacle = obstacle, Width = MechCameraObstacles.WidthOf(obstacle) };
                nearby.Add(known);
            }
            known.Near = true;
            // The width first: the ground is among these, and below it hangs the whole level.
            if (known.Meshes == null && known.Width <= MaxWidth) known.Meshes = MeshesOf(obstacle);
            return known;
        }

        // Marks every obstacle that is in the way of the first `length` metres.
        void Check(Vector3 eye, Vector3 direction, float length, Entity ignore)
        {
            // By collider. The capsule's round ends reach PathRadius further than its two points.
            float radius = Math.Max(0.05f, Math.Min(PathRadius, length * 0.5f));
            int count = Physics.OverlapCapsuleNonAlloc(eye + direction * radius, eye + direction * (length - radius), radius,
                                                       found, LayerMask.GetMask(PhysicsLayer.NonMoving), ignore);
            for (int i = 0; i < count; i++)
            {
                Nearby n = Know(found[i]);
                n.InTheWay |= n.Width <= MaxWidth && n.Meshes.Length > 0;
            }

            // By what is drawn. This one starts at the camera itself, so leaves right behind and beside it count.
            if (LeafWidth <= 0f) return;
            Vector3 end = eye + direction * Math.Max(0f, length - LeafWidth);
            foreach (Nearby n in nearby)
            {
                if (n.InTheWay || !n.Near || n.Width > MaxWidth) continue;
                float width = LeafWidth + (n.Amount > 0f ? HoldMargin : 0f);
                foreach (MeshRenderer mesh in n.Meshes)
                    if (mesh.IsDrawnNear(eye, end, width)) { n.InTheWay = true; break; }
            }
        }

        // The meshes that belong to a collider: on its entity and below it. A doorway's collider is the other way
        // round, a child of the entity with the mesh, so with none below it looks at the parents.
        static MeshRenderer[] MeshesOf(Entity obstacle)
        {
            List<MeshRenderer> meshes = new List<MeshRenderer>();
            Collect(obstacle, meshes, 0);
            Entity parent = obstacle.Transform.Parent;
            for (int up = 0; meshes.Count == 0 && parent != null && up < 3; up++, parent = parent.Transform.Parent)
            {
                // Everything in a level hangs under its terrain, and the ground must never fade.
                if (parent.HasComponent<Terrain>()) break;
                if (parent.HasComponent<MeshRenderer>()) Collect(parent, meshes, 0);
            }
            return meshes.ToArray();
        }

        static void Collect(Entity entity, List<MeshRenderer> meshes, int depth)
        {
            if (entity.HasComponent<MeshRenderer>()) meshes.Add(entity.MeshRenderer);
            if (depth >= 4) return;
            int children = entity.Transform.ChildCount;
            for (int i = 0; i < children; i++)
            {
                Entity child = entity.Transform.GetChild(i);
                if (child != null) Collect(child, meshes, depth + 1);
            }
        }
    }
}
