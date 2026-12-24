/*************************************************************************
* \file:         MechCameraObstacles.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          18 November 2026
* \version       1.0
* \brief         Keeps the third-person camera out of walls. Port of Unity's
*                MechCameraObstacles (with CameraControlThirdPerson's
*                Obstacle Avoidance settings).
*
* \details
*    A plain object owned by MechPlayer (one script per entity). The rig:
*
*        Camera Pivot   (CameraOrbit; the mouse turns it)
*        '- Camera      authored at a local spot such as (1.4, 0.6, 9):
*                       right of the shoulder, a little up, 9 m back
*
*    Unity's Third Person Follow rig has two segments, and both are kept:
*    pivot -> "hand" (the shoulder offset, the camera's spot with Z = 0) and
*    hand -> camera (the boom straight back along the pivot's +Z). A ball of
*    the camera's radius is swept along each, against level geometry only
*    (the NonMoving layer): the mech itself, enemies, corpses and trigger
*    pickups never pull the camera in. The hand is corrected at once; the
*    camera snaps in at once and eases back out (returnDamping).
*
*    Limits: scripts run before physics, so the mech can still move up to
*    one physics step after this runs (a fast dash backwards can touch a wall
*    for one frame). A ball already inside a wall at the start of a segment
*    puts the end at the start (Unity pushes it out with ComputePenetration,
*    which the engine does not have). In a level with a scaled mech (the
*    tutorial's is half size) the rig is scaled along: see Resolve's scale.
*
*    Small obstacles (IgnoreSmall). A trunk or a pillar between the mech and the
*    camera hides little, yet the sweep above throws the camera up to 9 m
*    forward for it. With IgnoreSmall on, the sweeps look past anything up to
*    SmallWidth wide. Only where the camera itself ends up counts: if it would
*    touch a small obstacle there, it goes in front of that one. Ground, walls
*    and everything wider pull the camera in as before. What is looked past can
*    be faded (MechObstacleFade).
*
*    The camera can then have a trunk between itself and the mech, so a ray from
*    the camera that is about what lies ahead of the mech (the aim, the lock)
*    must look past it too: Look does.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class MechCameraObstacles
    {
        // Unity's CameraControlThirdPerson defaults. MechPlayer copies its Inspector fields in.
        public float CameraRadius = 0.35f;     // minimum clearance from a wall, metres
        public float ReturnDamping = 0.25f;    // seconds to ease back out (99% of the way)

        // Off here, so that only a mech that asks for it (MechPlayer.Obstacles.cs) looks past anything.
        public bool IgnoreSmall = false;
        public float SmallWidth = 2f;          // metres: anything up to this wide is small (a trunk is 1 to 1.6)
        public float SmallEaseIn = 0.2f;       // seconds to move in front of a small obstacle; 0 = at once

        float correction;                      // how far the camera is pulled in along the boom now
        bool started;
        bool heldBySmall;                      // the camera is in front of a small obstacle now

        /// <summary>
        /// Where the camera should sit, in the pivot's local frame. rest is its authored local
        /// position; ignore is the mech (skipped by the casts as well as by the layer). scale is the
        /// pivot's in the world: one local metre is that many metres, and every check here is in metres.
        /// </summary>
        public Vector3 Resolve(Transform pivot, Vector3 rest, Camera camera, Entity ignore, float deltaTime, float scale = 1f)
        {
            rest *= scale;
            Vector3 root = pivot.WorldPosition;
            Quaternion rotation = pivot.WorldRotation;
            Vector3 hand = root + rotation * new Vector3(rest.X, rest.Y, 0f);
            Vector3 end = root + rotation * rest;
            float radius = Radius(camera);

            Vector3 past;
            if (IgnoreSmall && ResolvePastSmall(root, hand, rest.Z, rotation, radius, ignore, deltaTime, out past))
                return rotation.Inverse * (past - root) * (1f / scale);
            heldBySmall = false;

            // Segment 1, pivot -> hand: corrected at once, with a slightly bigger ball so the
            // boom never starts touching the wall it is about to be checked against.
            float handCorrection = 0f;
            hand = Sweep(root, hand, radius * 1.05f, -1f, ref handCorrection, ignore);
            // Segment 2, hand -> camera: snaps in, eases out.
            Vector3 placed = Sweep(hand, end, radius, started ? deltaTime : -1f, ref correction, ignore);
            started = true;

            // Back into the pivot's frame, where the camera child lives.
            return rotation.Inverse * (placed - root) * (1f / scale);
        }

        /// <summary>
        /// A ray from the camera to what lies ahead of the mech, as Physics.Raycast. With IgnoreSmall on it goes
        /// past small obstacles on the camera's side of the mech, as the camera itself does: a shot aimed at such
        /// a trunk would go backwards. Enemies, walls and the ground stop it wherever they are.
        /// </summary>
        public bool Look(Vector3 from, Vector3 direction, out RaycastHit hit, float length, int layerMask, Vector3 mech, Entity ignore)
        {
            bool any = Physics.Raycast(from, direction, out hit, length, layerMask, ignore);
            float mechAt = Vector3.Dot(mech - from, direction.Normalized);   // metres along the ray to beside the mech
            if (!any || !IgnoreSmall || hit.Distance >= mechAt || WidthOf(hit.Entity) > SmallWidth) return any;

            // Rare from here on. An enemy's collider is narrow too, so the level is asked apart from everything else.
            int level = LayerMask.GetMask(PhysicsLayer.NonMoving);
            int others = layerMask & ~level;
            // All means everything but corpses, but only as that exact value: with a layer taken out they would stop the ray.
            if (layerMask == LayerMask.All) others &= ~LayerMask.GetMask(PhysicsLayer.Corpse);
            any = others != 0 && Physics.Raycast(from, direction, out hit, length, others, ignore);
            int count = Physics.RaycastNonAlloc(from, direction, along, length, layerMask & level, ignore);   // nearest first
            for (int i = 0; i < count; i++)
            {
                if (any && along[i].Distance >= hit.Distance) break;
                if (along[i].Distance < mechAt && WidthOf(along[i].Entity) <= SmallWidth) continue;
                hit = along[i];
                return true;
            }
            return any;
        }
        readonly RaycastHit[] along = new RaycastHit[32];

        /// <summary>
        /// How much of the way from start to end (0 to 1) a ball of the camera's size can go before a wall.
        /// Tree trunks do not count, or dashing through a wood would throw the camera about, unless the way
        /// ends at one: the camera's own check starts from there and must not start inside it.
        /// </summary>
        public float ClearShare(Vector3 start, Vector3 end, Camera camera, Entity ignore)
        {
            Vector3 line = end - start;
            float length = line.Length;
            if (length < 1e-3f) return 1f;
            Vector3 direction = line * (1f / length);
            float radius = Radius(camera) * 1.1f;   // a little more than Resolve's ball, so that one starts in the clear
            float done = 0f;
            Entity skip = ignore;
            for (int trunks = 0; trunks <= MaxTrunks; trunks++)
            {
                RaycastHit hit;
                if (!Physics.SphereCast(start + direction * done, radius, direction, out hit, length - done,
                                        LayerMask.GetMask(PhysicsLayer.NonMoving), skip)) return 1f;
                done += Math.Max(0f, hit.Distance);
                bool trunk = hit.Entity != null && hit.Entity.Collider != null && hit.Entity.Collider.Shape == ColliderShape.Capsule;
                if (!trunk || length - done < TrunkRoom) break;
                skip = hit.Entity;
            }
            return MechMath.Clamp01(done / length);
        }

        const int MaxTrunks = 3;         // as MechTargetLock: the level's only capsules are tree trunks
        const float TrunkRoom = 2.2f;    // metres past a trunk's near side that are clear of it (0.6 m thick each way, plus the ball)

        // ---------------------------------------------------------------------------- //
        // Small obstacles
        // ---------------------------------------------------------------------------- //

        const int MaxCasts = 16;          // per sweep: one for every small obstacle on the way, more where two overlap
        const float BlindStep = 0.25f;    // metres: gets the ball out of two small obstacles it touches at the same time
        const float HoldMargin = 0.3f;    // metres: once in front of one, stay until there is this much room behind it

        struct Small { public Entity Entity; public float At; }   // At: metres along the sweep where the ball first touches it
        readonly List<Small> smalls = new List<Small>();
        readonly Entity[] touching = new Entity[16];

        /// <summary>
        /// How wide an obstacle is along the ground, in metres: its longest side, however it is turned. Its height
        /// does not count, so a tall trunk is small and a low wall is not. The ground is infinitely wide.
        /// </summary>
        public static float WidthOf(Entity obstacle)
        {
            if (obstacle == null || !obstacle.HasComponent<Collider>()) return float.PositiveInfinity;
            Collider collider = obstacle.Collider;
            switch (collider.Shape)
            {
                case ColliderShape.Sphere:
                case ColliderShape.Capsule:   // an upright post, as every capsule in the levels is
                    return OrInfinite(collider.WorldRadius * 2f);
                case ColliderShape.Box:
                    Vector3 size = collider.WorldSize;
                    Quaternion turn = obstacle.Transform.WorldRotation;
                    return OrInfinite(Math.Max(AlongGround(turn * new Vector3(size.X, 0f, 0f)),
                                      Math.Max(AlongGround(turn * new Vector3(0f, size.Y, 0f)),
                                               AlongGround(turn * new Vector3(0f, 0f, size.Z)))));
                default:
                    return float.PositiveInfinity;   // the terrain, and any shape added later
            }
        }

        static float AlongGround(Vector3 side) { return MechMath.Flat(side).Length; }

        // The Collider class answers 0 when it cannot tell. That must not make a wall small.
        static float OrInfinite(float width) { return width > 0f ? width : float.PositiveInfinity; }

        // Resolve with small obstacles looked past. False = it found no clear spot, and the usual way decides.
        bool ResolvePastSmall(Vector3 root, Vector3 hand, float boom, Quaternion rotation, float radius, Entity ignore,
                              float deltaTime, out Vector3 placed)
        {
            // Segment 1, pivot -> hand. Nothing is drawn from the hand, so it may be inside a trunk.
            Vector3 side = hand - root;
            float sideLength = side.Length;
            if (sideLength > 1e-4f)
            {
                Vector3 along = side * (1f / sideLength);
                hand = root + along * ClearOfBig(root, along, sideLength, radius * 1.05f, ignore);
            }

            // Segment 2, hand -> camera: as far back as the walls and the ground allow ...
            Vector3 back = rotation * new Vector3(0f, 0f, 1f);
            placed = hand;
            if (boom < 1e-4f) return false;
            float wall = ClearOfBig(hand, back, boom, radius, ignore);   // also fills `smalls`
            // ... and from there in front of any small one the camera would touch.
            float clear = wall;
            float margin = heldBySmall ? HoldMargin : 0.02f;
            bool settled = false;
            for (int i = 0; i < 4 && !settled; i++)   // in front of one may be inside the next
            {
                int count = Physics.OverlapSphereNonAlloc(hand + back * clear, radius + margin, touching,
                                                          LayerMask.GetMask(PhysicsLayer.NonMoving), ignore);
                float nearest = clear;
                for (int t = 0; t < count; t++)
                    foreach (Small small in smalls)
                        if (small.Entity == touching[t] && small.At < nearest) nearest = small.At;
                settled = nearest >= clear;
                // A little short of touching it, or the next check would find the same one again.
                if (!settled) clear = nearest - margin - 0.03f;
                if (clear < 0f) return false;   // it reaches all the way to the mech
            }
            if (!settled) return false;
            heldBySmall = clear < wall;

            float wanted = boom - clear, atLeast = boom - wall;
            if (!started) correction = wanted;
            if (atLeast > correction) correction = atLeast;   // walls and ground: at once, the view must never show their inside
            // Small ones: a short glide instead of a jump. Going forward through a trunk is the only way to its front.
            correction += (wanted - correction) * (wanted > correction ? Share(SmallEaseIn, deltaTime) : DampFraction(deltaTime));
            started = true;
            placed = hand + back * (boom - correction);
            return true;
        }

        // How many metres a ball can go from start before it touches something that is not small. `smalls` lists what
        // it went through on the way. The engine's sphere cast reports only the first body and can leave out one, so
        // this carries on from each small one, leaving that one out.
        float ClearOfBig(Vector3 start, Vector3 direction, float length, float radius, Entity ignore)
        {
            smalls.Clear();
            float done = 0f;
            bool blind = false;   // the last move was a BlindStep, which looked at nothing on its way
            Entity skip = ignore;
            for (int i = 0; i < MaxCasts; i++)
            {
                RaycastHit hit;
                if (!Physics.SphereCast(start + direction * done, radius, direction, out hit, length - done,
                                        LayerMask.GetMask(PhysicsLayer.NonMoving), skip)) return length;
                float distance = Math.Max(0f, hit.Distance);
                float at = done + distance;
                if (WidthOf(hit.Entity) > SmallWidth) return blind && distance <= 0f ? Math.Max(0f, at - BlindStep) : at;

                bool known = false;
                foreach (Small small in smalls) known |= small.Entity == hit.Entity;
                if (!known) smalls.Add(new Small { Entity = hit.Entity, At = at });

                // Known and met again: the ball touches two at once, and leaving out one finds the other for ever.
                blind = known;
                done = known ? at + BlindStep : at;
                if (done >= length) return length;
                skip = hit.Entity;
            }
            return done;   // thick woods: as far as it got
        }

        // The share of the way to go this frame so that 99% of it is done after "seconds".
        static float Share(float seconds, float dt) { return seconds < 1e-4f ? 1f : 1f - (float)Math.Exp(-4.605170186 * dt / seconds); }

        // Unity's Resolve: sweep a ball from start to end, and keep it short of the first wall.
        // displacement is how far back from end the result sits; dt < 0 means "jump straight there".
        Vector3 Sweep(Vector3 start, Vector3 end, float radius, float dt, ref float displacement, Entity ignore)
        {
            Vector3 boom = end - start;
            float length = boom.Length;
            if (length < 1e-4f) return end;
            Vector3 direction = boom * (1f / length);

            // How far back from end the ball must stop: 0 when nothing is in the way.
            float desired = 0f;
            RaycastHit hit;
            if (Physics.SphereCast(start, radius, direction, out hit, length,
                                   LayerMask.GetMask(PhysicsLayer.NonMoving), ignore))
                desired = length - Math.Max(0f, hit.Distance);   // Distance 0: already touching at the start

            // Into the wall at once (Unity's DampingIntoCollision 0), so the view never shows its
            // inside; back out smoothly (DampingFromCollision), so it doesn't pop when the wall ends.
            if (dt < 0f || desired > displacement) displacement = desired;
            else displacement += (desired - displacement) * DampFraction(dt);
            return end - direction * displacement;
        }

        // Cinemachine's Damper.Damp: the fraction of the gap closed this frame, such that 99% of
        // it is closed after ReturnDamping seconds whatever the frame rate (ln 0.01 = -4.605).
        float DampFraction(float dt)
        {
            if (ReturnDamping < 1e-4f) return 1f;   // no damping: straight back out
            return 1f - (float)Math.Exp(-4.605170186 * dt / ReturnDamping);
        }

        // Unity's CameraCollisionRadius: a clear camera centre is not enough, the corners of the
        // near plane can still cross a wall (wide screens, the dash FOV kick). Never less than
        // CameraRadius.
        float Radius(Camera camera)
        {
            float near = Math.Max(0.001f, camera.NearClip);
            float halfHeight = near * (float)Math.Tan(MechMath.Clamp(camera.FieldOfView, 1f, 179f) * 0.5f * Math.PI / 180.0);
            Vector2 screen = Camera.ScreenSize;
            float aspect = screen.Y > 0f ? screen.X / screen.Y : 16f / 9f;
            float corner = (float)Math.Sqrt(halfHeight * halfHeight * (1f + aspect * aspect) + near * near);
            return Math.Max(CameraRadius, corner + 0.02f);
        }
    }
}
