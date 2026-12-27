/* Start Header ************************************************************************/
/*!
\file       GroundMark.cs
\brief      A mark a heavy blow leaves on the ground (cracks and a scorch), drawn by a Projected
            material on a Cube used as a volume, so it lies on the ground as it is. Goes on the
            mark prefab's entity, beside its MeshRenderer and MaterialParams.

            Hitting the same place again does not pile marks up: GroundMark.Place looks for a
            mark of the same prefab there and makes that one fresh again (and no smaller than the new blow).
            There are never more than `Most` marks: the oldest goes first.

            What the material is told, through MaterialParams:
              Emissive Scale = how solid the mark is, 0..1 (it fades in at once, stays, fades out)
              Custom x       = the heat of the blow: 1 as it lands, 0 a moment later (the cracks glow)
            The volume is as wide as the blow (the script sets that) and as tall as the prefab's
            own Y scale: ground within half of that above or below the blow takes the mark.

            Decoration only: each machine keeps its own marks, and nothing of them is sent.
*/
/* End Header **************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class GroundMark : EntityScript
    {
        /// <summary>How long a mark stays at full strength after the last blow on it, seconds.</summary>
        public float holdSeconds = 4f;
        /// <summary>How long it then takes to fade away, seconds.</summary>
        public float fadeSeconds = 2.5f;
        /// <summary>How long the cracks glow after a blow, seconds.</summary>
        public float heatSeconds = 0.6f;
        /// <summary>How solid the mark is at full strength, 0..1.</summary>
        public float opacity = 1f;
        /// <summary>The most marks alive at once on this machine; a new one beyond it replaces the oldest.</summary>
        public static int Most = 12;
        /// <summary>A blow this near an existing mark's middle (as a share of the mark's radius) refreshes it.</summary>
        public static float SamePlace = 0.6f;

        // One mark: kept here, not on the script, because a spawned prefab's script only starts a
        // frame later and a second blow can land before that.
        sealed class Mark
        {
            public Entity Entity;
            public ulong Prefab;         // the prefab it was made from, 0 = put in the scene by hand
            public float Radius;
            public float Thickness;
            public float Age;            // seconds since the last blow on it
        }

        static readonly List<Mark> live = new List<Mark>();      // oldest blow first
        static int turnCounter;

        Mark mine;
        MaterialParams numbers;

        /// <summary>The marks alive now.</summary>
        public static int Count { get { Prune(); return live.Count; } }

        /// <summary>
        /// A blow landed at `point` (on the ground) with this radius: the mark of that prefab there is made fresh,
        /// or a new one is spawned from `prefab`. Returns the mark's entity, or null.
        /// </summary>
        public static Entity Place(Prefab prefab, Vector3 point, float blowRadius)
        {
            if (!(blowRadius > 0.01f)) return null;
            Prune();
            Mark near = Nearest(prefab, point, blowRadius);
            if (near != null)
            {
                Refresh(near, blowRadius);
                return near.Entity;
            }
            if (prefab == null) return null;
            while (live.Count >= Math.Max(1, Most)) RemoveOldest();
            // Each mark is turned its own way, so that two side by side are not the same picture.
            float turn = (turnCounter++ * 137.5f) % 360f;
            Entity spawned = prefab.Instantiate(point, Quaternion.AngleAxis(turn, Vector3.Up));
            if (spawned == null) return null;
            Mark mark = new Mark { Entity = spawned, Prefab = prefab.Id, Radius = 0f, Thickness = Math.Max(0.1f, spawned.Transform.Scale.Y) };
            live.Add(mark);
            Refresh(mark, blowRadius);
            return spawned;
        }

        static Mark Nearest(Prefab prefab, Vector3 point, float blowRadius)
        {
            Mark best = null;
            float bestDistance = float.MaxValue;
            foreach (Mark mark in live)
            {
                if (prefab != null && mark.Prefab != 0 && mark.Prefab != prefab.Id) continue;   // cracks of another look
                Vector3 offset = mark.Entity.Transform.WorldPosition - point;
                float flat = (float)Math.Sqrt(offset.X * offset.X + offset.Z * offset.Z);
                if (Math.Abs(offset.Y) > mark.Thickness || flat > WithinOf(mark.Radius, blowRadius)) continue;
                if (flat < bestDistance) { bestDistance = flat; best = mark; }
            }
            return best;
        }

        static void Refresh(Mark mark, float blowRadius)
        {
            mark.Age = 0f;
            if (blowRadius > mark.Radius)
            {
                mark.Radius = blowRadius;
                mark.Entity.Transform.Scale = new Vector3(2f * blowRadius, mark.Thickness, 2f * blowRadius);
            }
            // Counts as the newest again, so that it is the last to be replaced.
            live.Remove(mark);
            live.Add(mark);
        }

        /// <summary>How near (metres, flat) a blow must be to a mark of markRadius to count as the same place.</summary>
        public static float WithinOf(float markRadius, float blowRadius)
        {
            return Math.Max(0f, SamePlace) * Math.Max(markRadius, blowRadius);
        }

        /// <summary>How solid a mark is `age` seconds after its last blow: 1 through the hold, then down to 0.</summary>
        public static float StrengthAt(float age, float holdSeconds, float fadeSeconds)
        {
            if (age <= holdSeconds) return 1f;
            if (!(fadeSeconds > 0f)) return 0f;
            float left = 1f - (age - holdSeconds) / fadeSeconds;
            return left > 0f ? left * left : 0f;      // eases out: most of the fade is early
        }

        /// <summary>How hot the cracks are `age` seconds after a blow: 1 down to 0 over heatSeconds.</summary>
        public static float HeatAt(float age, float heatSeconds)
        {
            if (!(heatSeconds > 0f) || age >= heatSeconds) return 0f;
            float left = 1f - age / heatSeconds;
            return left * left;
        }

        static Mark Find(Entity entity)
        {
            foreach (Mark mark in live)
                if (mark.Entity != null && mark.Entity.Index == entity.Index && mark.Entity.Generation == entity.Generation) return mark;
            return null;
        }

        public override void OnCreate()
        {
            numbers = Entity.GetComponent<MaterialParams>();
            Attach();
            Show();
        }

        // Finds this entity's mark (Place made it), or makes one for a mark put in a scene by hand.
        void Attach()
        {
            mine = Find(Entity);
            if (mine != null) return;
            Vector3 scale = Entity.Transform.Scale;
            mine = new Mark { Entity = Entity, Radius = Math.Max(0.05f, scale.X * 0.5f), Thickness = Math.Max(0.1f, scale.Y) };
            live.Add(mine);
        }

        void Show()
        {
            if (numbers == null || mine == null) return;
            numbers.EmissiveScale = Math.Max(0f, Math.Min(1f, opacity)) * StrengthAt(mine.Age, holdSeconds, fadeSeconds);
            numbers.Custom = new Vector3(HeatAt(mine.Age, heatSeconds), 0f, 0f);
        }

        public override void OnUpdate(float deltaTime)
        {
            if (mine == null || !live.Contains(mine)) return;      // replaced by a newer mark: already on its way out
            mine.Age += deltaTime;
            Show();
            if (mine.Age >= holdSeconds + Math.Max(0f, fadeSeconds))
            {
                live.Remove(mine);
                Destroy(Entity, 0f);
            }
        }

        public override void OnDestroy()
        {
            if (mine != null) live.Remove(mine);
        }

        static void RemoveOldest()
        {
            if (live.Count == 0) return;
            Mark oldest = live[0];
            live.RemoveAt(0);
            if (oldest.Entity != null && oldest.Entity.IsAlive) Destroy(oldest.Entity, 0f);
        }

        // Marks whose entity went some other way (a scene change) are forgotten.
        static void Prune()
        {
            for (int i = live.Count - 1; i >= 0; i--)
                if (live[i].Entity == null || !live[i].Entity.IsAlive) live.RemoveAt(i);
        }
    }
}
