/*************************************************************************
* \file:         OverchargeAura.cs
* \date          28 December 2026
* \version       1.1
* \brief         The arcs that run over the mech while a weapon with the
*                Overcharge rune is close to its bolt, and the streaks that
*                run up into the orb when it is called.
*
* \details
*    An arc is a bent line of a few straight Beams. It lives for about a
*    tenth of a second, then another one starts somewhere else on the mech:
*    on a shell around its body, now and then over the ground.
*
*    The pieces are made once, one arc a frame from the moment a weapon with
*    the rune is worn, and then only switched on and off. Made at the eighth
*    hit instead, all at once, they would cost a hitch in the middle of a
*    fight. A Beam that is off draws nothing.
*
*    They hang on an entity of their own (the Aura prefab) that is moved to
*    the feet every frame. As children of the mech they would go into its
*    wreck and take part in its glow and fade. Points are in the mech's
*    frame: the feet are 0, forward is -Z.
*
*    The Aura prefab also has three specks far below the ground with the
*    materials of the cracks, the ring and the arcs. The engine loads a shader
*    when an object first uses its material, in view or not, and draws with
*    the default one until it is built. Without the specks the first bolt
*    showed its cracks as a solid red box for a frame.
*
* \history
*    -v1.0 First version.
*    -v1.1 An arc no longer thins to a hair before it goes.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class OverchargeAura
    {
        const int Pieces = 5;                      // straight beams in one arc
        const int Streaks = 6, StreakPieces = 2;

        // Lengths in metres, times in seconds.
        const float LongFew = 1.2f, LongMost = 2.2f;                                   // an arc's length at the start and at full strength
        const float ShellSide = 1.5f, ShellFront = 1.4f, Lowest = 0.5f, Highest = 3.1f;   // the shell around the mech they run on
        const float GroundShare = 0.15f;                                               // this many run over the ground instead
        const float Front = 0.55f;                                                     // cosine: ahead of the mech all do, or they would cover the aim
        const float LifeMin = 0.09f, LifeMax = 0.18f;
        const float LastFrom = 0.06f, LastTo = 0.5f, Flicker = 0.05f;                  // after the last hit they go out one by one
        const float StreakSeconds = 0.13f, StreakSpread = 0.06f;                       // the last is in the orb before it leaves
        const float LampFull = 8f;

        sealed class Line
        {
            public Beam[] Beams;
            public Vector3[] Points;
            public Vector3[] Home;      // a last arc: the shape it flickers around. A streak: its start, bend and end
            public float Age, Life, Width, NextFlicker;
            public bool On, Last;
        }

        static readonly Random random = new Random();
        readonly List<Line> arcs = new List<Line>(), streaks = new List<Line>();
        Entity root;
        Light lamp;
        float level;      // follows the wanted strength, so a jump in the count is not a jump in the light
        float turn;       // where around the mech the last arc started
        float height;     // of the orb the streaks run to
        bool ending;      // the bolt was called: no new arcs until the old ones are gone

        /// <summary>Every frame. rune: null = no weapon has it now. want: 0..1, how strong the arcs should be.</summary>
        public void Update(OverchargeRune rune, float want, Vector3 feet, Vector3 forward, bool alive, float deltaTime)
        {
            if (root != null && !root.IsAlive) Forget();   // the scene went away
            if (rune != null) Fill(rune);
            if (root == null) return;
            root.Transform.Position = feet;   // a root entity, so this is its place in the world
            if (forward.Length > 0.01f) root.Transform.Rotation = Quaternion.LookRotation(forward);

            if (!alive)
            {
                foreach (Line line in arcs) Hide(line);
                foreach (Line line in streaks) Hide(line);
                ending = false;
                want = level = 0f;
            }
            level += Math.Max(-6f * deltaTime, Math.Min(6f * deltaTime, want - level));

            int living = 0;
            foreach (Line arc in arcs)
            {
                if (!arc.On) continue;
                arc.Age += deltaTime;
                if (arc.Age >= arc.Life) { Hide(arc); continue; }
                living++;
                if (arc.Last && (arc.NextFlicker -= deltaTime) <= 0f) { arc.NextFlicker = Flicker; Jag(arc); }
                Draw(arc, arc.Last ? 1f : Fade(arc));
            }
            if (ending && living == 0) ending = false;
            if (!ending && level > 0.01f && rune != null)
            {
                int most = Math.Min(arcs.Count, (int)Math.Round(rune.ArcsFew + (rune.ArcsMost - rune.ArcsFew) * level));
                foreach (Line arc in arcs)
                {
                    if (living >= most) break;
                    if (arc.On) continue;
                    Shape(arc, rune.ArcWidth);
                    if (living < most - 2) arc.Age = (float)random.NextDouble() * arc.Life * 0.6f;   // several start at once: or all would end together
                    Draw(arc, Fade(arc));
                    living++;
                }
            }
            foreach (Line streak in streaks) StepStreak(streak, deltaTime);
            if (lamp != null) lamp.Intensity = living == 0 ? 0f : LampFull * Math.Max(level, 0.3f) * Mix(0.6f, 1f) * Math.Min(1f, living / 5f);
        }

        /// <summary>The last hit: no new arcs, those alive go out one by one, and streaks run up into the orb.</summary>
        public void Release(OverchargeRune rune)
        {
            if (root == null || !root.IsAlive) return;
            ending = true;
            height = rune.OrbHeight;
            var alive = new List<Line>();
            foreach (Line arc in arcs) if (arc.On) alive.Insert(random.Next(alive.Count + 1), arc);   // in any order
            for (int i = 0; i < alive.Count; i++)
            {
                Line arc = alive[i];
                arc.Age = 0f;
                arc.Life = LastFrom + (LastTo - LastFrom) * i / Math.Max(1, alive.Count - 1);
                arc.Last = true;
                arc.Home = (Vector3[])arc.Points.Clone();
                arc.NextFlicker = Flicker * (float)random.NextDouble();
            }
            for (int i = 0; i < streaks.Count; i++)
            {
                Line streak = streaks[i];
                Hide(streak);   // one of a bolt just before this may still run
                float a = (i + Mix(-0.3f, 0.3f)) / streaks.Count * 6.2832f;
                var side = new Vector3((float)Math.Sin(a) * ShellSide, 0f, -(float)Math.Cos(a) * ShellFront);
                streak.Home = new[] { side * 0.8f + Vector3.Up * Mix(0.3f, 1.5f), side + Vector3.Up * (height * 0.65f), Vector3.Up * height };
                streak.Age = -StreakSpread * i / Math.Max(1, streaks.Count - 1);
                streak.Life = StreakSeconds;
                streak.Width = rune.ArcWidth * 0.8f;
                streak.On = true;
            }
        }

        /// <summary>The mech is going away.</summary>
        public void Clear()
        {
            if (root != null && root.IsAlive) Entity.Destroy(root);   // with the pieces, its children
            Forget();
        }

        void Forget()
        {
            root = null;
            lamp = null;
            arcs.Clear();
            streaks.Clear();
            level = 0f;
            ending = false;
        }

        // Makes the next line that is still missing.
        void Fill(OverchargeRune rune)
        {
            if (rune.Aura == null || rune.Arc == null) return;
            if (root == null)
            {
                root = rune.Aura.Instantiate();
                if (root == null) return;
                Entity bulb = root.FindChild("Lamp");
                lamp = bulb != null && bulb.HasComponent<Light>() ? bulb.Light : null;
                if (lamp != null) lamp.Intensity = 0f;
            }
            if (arcs.Count < rune.ArcsMost) arcs.Add(NewLine(rune.Arc, Pieces));
            else if (streaks.Count < Streaks) streaks.Add(NewLine(rune.Arc, StreakPieces));
        }

        Line NewLine(Prefab piece, int pieces)
        {
            var line = new Line { Beams = new Beam[pieces], Points = new Vector3[pieces + 1] };
            for (int i = 0; i < pieces; i++) line.Beams[i] = Beam.Of(piece.Instantiate(root));   // null if it has no Beam: Draw and Hide skip it
            return line;
        }

        // A new arc, at a random place on the shell or over the ground.
        void Shape(Line arc, float width)
        {
            turn = (turn + 2.4f) % 6.2832f;   // radians: each starts well away from the one before
            float g = turn + Mix(-0.4f, 0.4f), size = LongFew + (LongMost - LongFew) * level * Mix(0.55f, 1f);
            if (Math.Cos(g) > Front && random.NextDouble() < 0.7) g += (float)Math.PI;
            int n = arc.Points.Length - 1;
            if (random.NextDouble() < GroundShare || Math.Cos(g) > Front)
            {
                float a = g, r = Mix(0.5f, 0.9f);
                for (int i = 0; i <= n; i++)
                {
                    arc.Points[i] = At(a, r, r, 0.06f + (i == 0 ? 0.5f : (float)random.NextDouble() * 0.1f));
                    r += size * 0.8f / n;
                    a += Mix(-0.22f, 0.22f);
                }
            }
            else
            {
                float round = (random.Next(2) == 0 ? -1f : 1f) * size / 1.5f * Mix(0.5f, 1f), low = Mix(Lowest, Highest), up = Mix(-0.7f, 0.7f) * size;
                for (int i = 0; i <= n; i++)
                {
                    float u = i / (float)n, jag = i > 0 && i < n ? Mix(-0.13f, 0.13f) : 0f;
                    float y = Math.Min(Highest + 0.2f, Math.Max(0.08f, low + up * u + jag * 1.2f)), h = (y - 2.1f) / 2.6f;
                    float k = (float)Math.Sqrt(Math.Max(0.3f, 1f - h * h)) + jag;   // the shell is narrower at the feet and the head
                    arc.Points[i] = At(g + round * u, ShellSide * k, ShellFront * k, y);
                }
            }
            arc.Age = 0f;
            arc.Life = Mix(LifeMin, LifeMax);
            arc.Width = width * Mix(0.7f, 1.2f) * (0.75f + 0.25f * level);
            arc.Last = false;
            arc.On = true;
        }

        // Angle 0 is straight ahead.
        static Vector3 At(float angle, float side, float front, float y)
        {
            return new Vector3((float)Math.Sin(angle) * side, y, -(float)Math.Cos(angle) * front);
        }

        // Around its first shape, or it would wander off. A point on the ground stays on it.
        static void Jag(Line arc)
        {
            for (int i = 1; i < arc.Points.Length; i++)
                arc.Points[i] = arc.Home[i] + new Vector3(Mix(-0.09f, 0.09f), arc.Home[i].Y < 0.2f ? 0f : Mix(-0.09f, 0.09f), Mix(-0.09f, 0.09f));
        }

        // The head runs up a bent way (Home: start, bend, orb) and the tail follows 0.45 of the way behind.
        static void StepStreak(Line streak, float deltaTime)
        {
            if (!streak.On) return;
            streak.Age += deltaTime;
            if (streak.Age < 0f) return;   // it starts a bit later than the first
            float head = streak.Age / streak.Life * 1.45f;
            if (head >= 1.45f) { Hide(streak); return; }
            float to = Math.Min(1f, head), from = Math.Max(0f, head - 0.45f);
            for (int i = 0; i < streak.Points.Length; i++)
            {
                float u = to + (from - to) * i / (streak.Points.Length - 1), v = 1f - u;   // point 0 is the head, the wide end
                streak.Points[i] = streak.Home[0] * (v * v) + streak.Home[1] * (2f * v * u) + streak.Home[2] * (u * u);
            }
            Draw(streak, 1f);
        }

        static float Fade(Line arc)
        {
            float gone = arc.Age / arc.Life;
            return 1f - 0.6f * gone * gone;
        }

        // Thinner towards the end, in steps: a script can't set a Beam's End Width, only its Width.
        static void Draw(Line line, float strength)
        {
            for (int i = 0; i < line.Beams.Length; i++)
            {
                Beam beam = line.Beams[i];
                if (beam == null) continue;
                beam.Start = line.Points[i];
                beam.LocalEnd = line.Points[i + 1];
                beam.Width = line.Width * strength * (1f - 0.75f * i / line.Beams.Length);
                if (!beam.On) beam.On = true;
            }
        }

        static void Hide(Line line)
        {
            if (!line.On) return;
            line.On = false;
            foreach (Beam beam in line.Beams) if (beam != null) beam.On = false;
        }

        static float Mix(float a, float b) { return a + (b - a) * (float)random.NextDouble(); }
    }
}
