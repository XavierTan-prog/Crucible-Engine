/*************************************************************************
* \file:         FireCloud.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          24 December 2026
* \version       1.0
* \brief         The Fire rune's cloud: fire that rolls away from an attack,
*                forward from a swing or a shot, or out in a ring from a
*                blast or a spin.
*
* \details
*    The cloud is a row of ball-shaped emitters, the lanes. Each travels
*    outwards and turns about its side axis like a wheel. Its puffs live in
*    the ball's own space, so the ball carries them up, over the top and
*    down the front: that is the roll. Fast at first, slower at the end.
*
*    Prefabs/VFX/Fire Cloud (five lanes), Fire Cloud Shot (one) and Fire
*    Cloud Ring (fourteen in a circle). What a puff or a flame looks like,
*    and how many there are, is the prefab's. Where they go is worked out
*    here, by name:
*
*        Puffs 1, 2, ...   the lanes
*        Top               flames on top, thrown forward; carries the light
*        Embers            sparks out of the cloud
*        Tail              puffs shed off the back, which slow down and rise
*        Front, Path       burning grass, under it and where it has been
*        Sparks            once, in the direction of the hit
*
*    A ring would need the last five fourteen times. Instead there is one
*    of each, and it runs round the circle a few times a second.
*
*    The cloud stays inside the attack's own area and stops at walls. It is
*    only looks: who is hurt is decided by the attack (FireRune.cs).
*
*    How far a puff has faded at the end is passed to its shader through
*    the particle's colour: white is fresh, black is gone (FirePuff graph).
*
*    MechPlayer runs all clouds (Update once a frame, MechPlayer.Progress.cs).
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class FireCloud
    {
        // How one kind of cloud moves. Lengths are metres, Seconds is the way out.
        sealed class Kind
        {
            public float Seconds, Ease;            // Ease: 1 = the same speed all the way, more = faster at the start
            public float FirstRadius, LastRadius;  // of a lane's ball
            public float FirstHalf, LastHalf;      // half the width of the whole cloud (not for a ring)
            public float TailFrom;                 // the tail starts after this way
            public bool Round;
        }

        static readonly Kind Swing = new Kind { Seconds = 0.8f, Ease = 1.45f, FirstRadius = 0.34f, LastRadius = 1f, FirstHalf = 0.45f, LastHalf = 2.3f, TailFrom = 1.3f };
        static readonly Kind Shot = new Kind { Seconds = 0.55f, Ease = 1.4f, FirstRadius = 0.28f, LastRadius = 0.62f, FirstHalf = 0.25f, LastHalf = 0.65f };
        static readonly Kind Ring = new Kind { Seconds = 0.8f, Ease = 1.5f, FirstRadius = 0.34f, LastRadius = 0.85f, TailFrom = 0.9f, Round = true };

        const int MostAtOnce = 3;            // more would cost too much and hide the fight
        const float RoundsPerSecond = 4f;    // how fast a ring's shared emitters run round it
        const float WallCheckHeight = 1f;    // walls are looked for this high over the ground

        sealed class Part
        {
            public Entity Entity;
            public ParticleEmitter Emitter;
            public float Rate, SizeMin, SizeMax, Spread;   // the prefab's own, put back at the end: the copy is used again
        }

        sealed class Lane
        {
            public Part Puffs;
            public float Across;             // -1 to 1, its place in the row. 0 in a ring
            public Vector3 Way;              // the way it rolls
            public float WallAt = 1f;        // it stops at this share of the way
            public float FirstGround, LastGround;
            public float Seed;
            public Vector3 At;               // now: its middle, its radius, half its width
            public float Radius, Half;
        }

        static readonly List<FireCloud> rolling = new List<FireCloud>();
        static readonly Random random = new Random();

        Kind kind;
        Entity effect;
        readonly List<Lane> lanes = new List<Lane>();
        Part top, embers, tail, front, path;
        Vector3 from, way;                   // where it starts (a ring's middle), on the ground, and where it goes
        float start, reach, lastHalf;        // start: a ring's first radius, 0 for the others
        float size = 1f;                     // a ring's balls are bigger in a bigger blast
        float wait, time, turned, round, before;

        // ---------------------------------------------------------------- starting one

        /// <summary>From a swing: ends `far` metres ahead of origin. Null when enough clouds roll already.</summary>
        public static FireCloud Ahead(Prefab prefab, Vector3 origin, Vector3 forward, float far, float halfWidth)
        {
            float first = Math.Max(0.6f, far - 4.5f);
            var cloud = new FireCloud { kind = Swing, way = Flat(forward), lastHalf = Math.Max(0.8f, Math.Min(Swing.LastHalf, halfWidth - 0.45f)) };
            cloud.from = origin + cloud.way * first;
            cloud.reach = Math.Max(1f, far - Swing.LastRadius - first);
            return cloud.Begin(prefab, origin.Y);
        }

        /// <summary>From a shot that hit one target.</summary>
        public static FireCloud Through(Prefab prefab, Vector3 target, Vector3 forward)
        {
            var cloud = new FireCloud { kind = Shot, way = Flat(forward), reach = 1.7f, lastHalf = Shot.LastHalf };
            cloud.from = target - cloud.way * 0.5f;
            return cloud.Begin(prefab, target.Y);
        }

        /// <summary>All round a point, out to radius. first: the ring's radius as it starts. It waits `wait` seconds.</summary>
        public static FireCloud Around(Prefab prefab, Vector3 middle, float radius, float first, float wait)
        {
            var cloud = new FireCloud { kind = Ring, way = new Vector3(0f, 0f, -1f), from = middle, wait = wait };
            cloud.size = Math.Max(0.6f, Math.Min(1.2f, radius / 4f));
            cloud.start = Math.Max(first, 0.75f * radius / 4f);
            cloud.reach = Math.Max(0.8f, radius - Ring.LastRadius * cloud.size - cloud.start);
            return cloud.Begin(prefab, middle.Y);
        }

        FireCloud Begin(Prefab prefab, float height)
        {
            if (prefab == null || rolling.Count >= MostAtOnce) return null;
            from = new Vector3(from.X, GroundUnder(from, height - 1f), from.Z);
            effect = Effect.Play(prefab, from);
            if (effect == null) return null;
            for (int i = 1; ; i++)
            {
                Part puffs = Find("Puffs " + i);
                if (puffs == null) break;
                lanes.Add(new Lane { Puffs = puffs, Way = way, Seed = (float)random.NextDouble() * 6f });
            }
            top = Find("Top");
            embers = Find("Embers");
            tail = Find("Tail");
            front = Find("Front");
            path = Find("Path");
            if (lanes.Count == 0) { Log.Warning("FireCloud: '" + effect.Name + "' has no child 'Puffs 1'."); PutBack(); Effect.Stop(effect); return null; }

            for (int i = 0; i < lanes.Count; i++)
            {
                Lane lane = lanes[i];
                if (kind.Round) lane.Way = Turned(i / (float)lanes.Count * 360f + ((float)random.NextDouble() - 0.5f) * 14f);
                else if (lanes.Count > 1) lane.Across = i / (float)(lanes.Count - 1) * 2f - 1f;
                LookAhead(lane);
            }
            Entity sparks = effect.FindChild("Sparks");
            if (sparks != null)
            {
                sparks.Transform.Position = Vector3.Up * 1.2f;
                sparks.Transform.Rotation = Leaning(way, 70f);
            }
            rolling.Add(this);
            Step(0f);   // everything in its place before the first particle
            return this;
        }

        // The ground at the lane's end, and the wall that stops it before.
        void LookAhead(Lane lane)
        {
            Vector3 a = Place(lane, 0f), b = Place(lane, 1f);
            lane.FirstGround = GroundUnder(a, from.Y);
            float last = GroundUnder(b, lane.FirstGround);
            lane.LastGround = Math.Abs(last - lane.FirstGround) > 2f ? lane.FirstGround : last;   // the top of a wall, or a drop: not its way
            a = new Vector3(a.X, lane.FirstGround + WallCheckHeight, a.Z);
            b = new Vector3(b.X, lane.LastGround + WallCheckHeight, b.Z);
            Vector3 there = b - a;
            float length = there.Length, room = kind.LastRadius * size * 0.6f;
            RaycastHit wall;
            if (length > 0.01f && Physics.Raycast(a, there.Normalized, out wall, length + room, LayerMask.GetMask(PhysicsLayer.NonMoving)))
                lane.WallAt = MechMath.Clamp01((wall.Distance - room) / length);
        }

        static float GroundUnder(Vector3 at, float otherwise)
        {
            RaycastHit ground;
            Vector3 above = new Vector3(at.X, Math.Max(at.Y, otherwise) + 1.5f, at.Z);
            return Physics.Raycast(above, new Vector3(0f, -1f, 0f), out ground, 6f, LayerMask.GetMask(PhysicsLayer.NonMoving)) ? ground.Point.Y : otherwise;
        }

        // ---------------------------------------------------------------- the way

        /// <summary>In how many seconds the cloud reaches this point: a golem catches fire when it does.</summary>
        public float ArrivesIn(Vector3 point)
        {
            Vector3 there = MechMath.Flat(point - from);
            float distance = kind.Round ? there.Length - start : Vector3.Dot(there, way);
            float left = 1f - MechMath.Clamp01(distance / reach);
            return Math.Max(0f, wait + kind.Seconds * (1f - (float)Math.Pow(left, 1f / kind.Ease)) - time);
        }

        // The share of the way after this share of the time.
        float WayAfter(float share) { return 1f - (float)Math.Pow(1f - MechMath.Clamp01(share), kind.Ease); }

        // Half the cloud's width at this share of the way.
        float HalfAt(float share) { return kind.FirstHalf + (lastHalf - kind.FirstHalf) * share; }

        // A lane's middle at this share of the way, without its height. The outer lanes hang back a little, so the front is round.
        Vector3 Place(Lane lane, float share)
        {
            if (kind.Round) return from + lane.Way * (start + reach * share * (1f + 0.05f * (float)Math.Sin(lane.Seed * 3f)));
            float radius = kind.FirstRadius + (kind.LastRadius - kind.FirstRadius) * share;
            return from + way * (reach * share - lane.Across * lane.Across * 0.7f * share) + Side(way) * (lane.Across * Math.Max(0f, HalfAt(share) - radius * 0.55f));
        }

        // ---------------------------------------------------------------- every frame

        /// <summary>Once a frame: rolls every cloud on.</summary>
        public static void Update(float deltaTime)
        {
            for (int i = rolling.Count - 1; i >= 0; i--)
            {
                FireCloud cloud = rolling[i];
                if (cloud.effect.IsAlive && cloud.Step(deltaTime)) continue;
                cloud.PutBack();
                rolling.RemoveAt(i);
            }
        }

        /// <summary>The player is going away, usually with the scene.</summary>
        public static void Clear()
        {
            foreach (FireCloud cloud in rolling) { cloud.PutBack(); Effect.Stop(cloud.effect); }
            rolling.Clear();
        }

        // False when it is over.
        bool Step(float deltaTime)
        {
            time += deltaTime;
            float passed = Math.Max(0f, time - wait) / kind.Seconds;   // 1 = has arrived; the last puffs fade after that
            if (passed > 1.9f) return false;
            float share = WayAfter(passed), over = Math.Max(0f, passed - 1f), gone = reach * share;
            float speed = deltaTime > 0f ? (gone - before) / deltaTime : 0f;
            before = gone;
            float ball = (kind.FirstRadius + (kind.LastRadius - kind.FirstRadius) * share) * size;
            turned += Math.Max(1.6f, speed / ball * 1.05f) * deltaTime;   // a little faster than a wheel on the ground
            float births = time < wait ? 0f : passed < 0.85f ? 1f : Math.Max(0f, 1f - (passed - 0.85f) / 0.2f);
            float fresh = MechMath.Clamp01(1f - Math.Max(0f, passed - 0.74f));
            Color faded = Grey(fresh);

            foreach (Lane lane in lanes)
            {
                float at = Math.Min(share, lane.WallAt);
                lane.Radius = ball * (1f - 0.22f * lane.Across * lane.Across) * (1f + 0.1f * (float)Math.Sin(time * 5f + lane.Seed));
                lane.Half = kind.Round ? Math.Max(lane.Radius * 0.8f, (float)Math.PI * (start + gone) / lanes.Count * 1.4f) : lane.Radius;
                Vector3 place = Place(lane, at);
                lane.At = new Vector3(place.X, Mix(lane.FirstGround, lane.LastGround, at) + lane.Radius * Math.Max(0.3f, 0.78f - over * 0.5f), place.Z);

                Transform ballNow = lane.Puffs.Entity.Transform;
                ballNow.Position = lane.At - from;
                ballNow.Rotation = Leaning(lane.Way, turned * 57.29578f);
                ballNow.Scale = new Vector3(lane.Half, lane.Radius, lane.Radius);
                ParticleEmitter puffs = lane.Puffs.Emitter;
                puffs.Rate = lane.Puffs.Rate * births;
                float small = kind.FirstRadius / kind.LastRadius;
                SetSize(lane.Puffs, (small + (1f - small) * lane.Radius / (kind.LastRadius * size)) * size);
                puffs.StartColor = faded;
                puffs.EndColor = faded;
            }

            round = (round + 360f * RoundsPerSecond * deltaTime) % 360f;
            Share(share, gone, speed, births);
            return true;
        }

        // The emitters all lanes share: on the middle lane and as wide as the cloud, or running round the ring.
        void Share(float share, float gone, float speed, float births)
        {
            Lane lane = lanes[lanes.Count / 2];
            Vector3 heading = way;
            float half = HalfAt(share);
            Vector3 at = lane.At;
            if (kind.Round)
            {
                lane = lanes[(int)Math.Round(round / 360f * lanes.Count) % lanes.Count];
                heading = Turned(round);
                half = lane.Half;
                at = from + heading * MechMath.Flat(lane.At - from).Length;
                at = new Vector3(at.X, lane.At.Y, at.Z);
            }
            float r = lane.Radius, ground = lane.At.Y - r * 0.78f;

            if (top != null) Throw(top, at + Vector3.Up * (r * 0.35f), heading, speed * 0.5f, 0.85f, new Vector3(half, r * 0.5f, r * 0.7f), births);
            if (embers != null) Throw(embers, at + Vector3.Up * (r * 0.4f), heading, speed * 0.5f, 1.7f, new Vector3(half * 0.8f, r * 0.4f, r * 0.5f), births);
            if (tail != null)
            {
                Throw(tail, at - heading * (r * 0.75f) + Vector3.Up * (r * -0.2f), heading, speed * 0.57f, 0.3f, new Vector3(half * 0.7f, r * 0.4f, r * 0.3f), gone > kind.TailFrom ? births : 0f);
                SetSize(tail, r / kind.LastRadius);
            }
            // Flames stand on the ground, so the middle of one is a little over it.
            if (front != null) Lay(front, new Vector3(at.X, ground + 0.22f, at.Z) - heading * 0.1f, heading, new Vector3(half, 0.02f, 0.55f), births);
            if (path == null) return;
            float burning = births * Math.Min(1f, gone / 2f);
            if (kind.Round) Lay(path, from + Vector3.Up * 0.2f, way, new Vector3(start + gone, 1f, start + gone), burning);
            else
            {
                Lane middle = lanes[lanes.Count / 2];
                Vector3 first = new Vector3(from.X, middle.FirstGround, from.Z), last = new Vector3(middle.At.X, ground, middle.At.Z);
                Vector3 along = last - first;
                Lay(path, (first + last) * 0.5f + Vector3.Up * 0.2f, along.Length > 0.1f ? along : way, new Vector3(HalfAt(share * 0.6f), 0.02f, Math.Max(0.1f, along.Length * 0.5f)), burning);
            }
        }

        // An emitter whose particles go along with the cloud: `along` m/s forward and `up` m/s upwards.
        void Throw(Part part, Vector3 at, Vector3 heading, float along, float up, Vector3 extent, float births)
        {
            Lay(part, at, heading, extent, births);
            float length = (float)Math.Sqrt(along * along + up * up);
            part.Entity.Transform.Rotation = Leaning(heading, (float)Math.Atan2(along, up) * 57.29578f);
            part.Emitter.SpeedMin = length * 0.75f;
            part.Emitter.SpeedMax = length * 1.25f;
            part.Emitter.Spread = part.Spread * up / length;   // the spread is meant for the upward part only
        }

        void Lay(Part part, Vector3 at, Vector3 heading, Vector3 extent, float births)
        {
            Transform place = part.Entity.Transform;
            place.Position = at - from;   // the effect's top stands at `from`, not turned and not scaled
            place.Rotation = Quaternion.LookRotation(heading);
            place.Scale = extent;
            part.Emitter.Rate = part.Rate * births;
        }

        static void SetSize(Part part, float times)
        {
            part.Emitter.SizeMin = part.SizeMin * times;
            part.Emitter.SizeMax = part.SizeMax * times;
        }

        // ---------------------------------------------------------------- the effect's pieces

        Part Find(string name)
        {
            Entity child = effect.FindChild(name);
            if (child == null || !child.HasComponent<ParticleEmitter>()) return null;
            ParticleEmitter emitter = child.ParticleEmitter;
            return new Part { Entity = child, Emitter = emitter, Rate = emitter.Rate, SizeMin = emitter.SizeMin, SizeMax = emitter.SizeMax, Spread = emitter.Spread };
        }

        // Stops every emitter (they loop, and the effect ends when none runs) and gives it back its own numbers.
        void PutBack()
        {
            if (effect == null || !effect.IsAlive) return;
            foreach (Lane lane in lanes) PutBack(lane.Puffs);
            foreach (Part part in new[] { top, embers, tail, front, path }) PutBack(part);
        }

        static void PutBack(Part part)
        {
            if (part == null || !part.Entity.IsAlive) return;
            part.Emitter.Stop();
            part.Emitter.Rate = part.Rate;
            part.Emitter.Spread = part.Spread;
            SetSize(part, 1f);
        }

        // ---------------------------------------------------------------- small maths

        // +Y tipped over towards `heading` by this many degrees; more and more = rolling forward.
        static Quaternion Leaning(Vector3 heading, float degrees)
        {
            return Quaternion.LookRotation(heading) * Quaternion.AngleAxis(-degrees, new Vector3(1f, 0f, 0f));
        }

        static Vector3 Turned(float degrees)
        {
            double angle = degrees * Math.PI / 180.0;
            return new Vector3((float)Math.Sin(angle), 0f, (float)Math.Cos(angle));
        }

        static Vector3 Side(Vector3 forward) { return Vector3.Cross(forward, Vector3.Up).Normalized; }

        static Vector3 Flat(Vector3 direction)
        {
            Vector3 flat = MechMath.Flat(direction);
            return flat.Length > 1e-3f ? flat.Normalized : new Vector3(0f, 0f, -1f);
        }

        // The engine turns a particle's colour from sRGB into linear; the shader should get `value` itself.
        static Color Grey(float value)
        {
            float screen = (float)Math.Pow(Math.Max(0.002f, value), 1.0 / 2.2);
            return new Color(screen, screen, screen);
        }

        static float Mix(float from, float to, float t) { return from + (to - from) * t; }
    }
}
