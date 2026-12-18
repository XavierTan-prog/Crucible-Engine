/*************************************************************************
* \file:         Curve.cs
* \brief         A value that changes over time, drawn and edited as a graph
*                in the Inspector (Unity's AnimationCurve, simplified).
*                Part of Crucible.ScriptCore.dll.
*
* \details
*    A field of this type shows a small graph; click it to edit the
*    points, or pick a preset (flat, rise, fall, ease, sine, bump...).
*
*        public Curve Strength = Curve.Constant(1f);
*        ...
*        float k = Strength.Evaluate(age, lifetime);   // time in seconds
*
*    Points are (time 0..1, value) pairs sorted by time; the value between
*    them is a straight line, or a smooth one with Smooth. Period is how
*    many seconds the time axis covers (or the lifetime passed in, with
*    PeriodIsLifetime); past the end Wrap holds the last value, loops or
*    goes back and forth.
*
*    The Editor draws the same graph with the same maths (C++ copy in
*    Editor/src/ImGui/CurveWidget.cpp). Keep the two in step.
**************************************************************************/
using System;

namespace Crucible
{
    /// <summary>What a Curve does past the end of its period.</summary>
    public enum CurveWrap
    {
        Clamp,      // holds the last value
        Loop,       // starts again
        PingPong    // goes back to the start, then forward again
    }

    [Serializable]
    public class Curve
    {
        public Vector2[] Points = { new Vector2(0f, 1f), new Vector2(1f, 1f) };
        public bool Smooth = true;
        public CurveWrap Wrap = CurveWrap.Clamp;
        public float Period = 1f;                     // seconds covered by time 0..1
        public bool PeriodIsLifetime;                 // the period is the lifetime given to Evaluate

        /// <summary>The value at `seconds`; `lifetime` is the period when PeriodIsLifetime.</summary>
        public float Evaluate(float seconds, float lifetime = 0f)
        {
            float period = PeriodIsLifetime && lifetime > 0f ? lifetime : Period;
            float t = period > 0f ? seconds / period : 1f;
            return EvaluateNormalized(WrapTime(t, Wrap));
        }

        /// <summary>The value at time t (0..1 along the graph, clamped).</summary>
        public float EvaluateNormalized(float t)
        {
            Vector2[] p = Points;
            if (p == null || p.Length == 0) return 0f;
            if (p.Length == 1 || t <= p[0].X) return p[0].Y;
            int last = p.Length - 1;
            if (t >= p[last].X) return p[last].Y;
            int i = 0;
            while (i < last - 1 && t > p[i + 1].X) i++;
            float span = p[i + 1].X - p[i].X;
            float u = span > 1e-6f ? (t - p[i].X) / span : 0f;
            if (!Smooth) return p[i].Y + (p[i + 1].Y - p[i].Y) * u;
            // A smooth line (cubic Hermite): each point's slope runs from its left neighbour to its
            // right one, measured in time, so uneven spacing still curves evenly.
            float m1 = Slope(p, i, last) * span, m2 = Slope(p, i + 1, last) * span;
            float u2 = u * u, u3 = u2 * u;
            return (2f * u3 - 3f * u2 + 1f) * p[i].Y + (u3 - 2f * u2 + u) * m1 + (-2f * u3 + 3f * u2) * p[i + 1].Y + (u3 - u2) * m2;
        }

        static float Slope(Vector2[] p, int i, int last)
        {
            int a = i > 0 ? i - 1 : i, b = i < last ? i + 1 : i;
            float dx = p[b].X - p[a].X;
            return dx > 1e-6f ? (p[b].Y - p[a].Y) / dx : 0f;
        }

        public static float WrapTime(float t, CurveWrap wrap)
        {
            if (float.IsNaN(t)) return 0f;
            switch (wrap)
            {
                case CurveWrap.Loop: return t - (float)Math.Floor(t);
                case CurveWrap.PingPong: { float f = t * 0.5f - (float)Math.Floor(t * 0.5f); return 1f - Math.Abs(f * 2f - 1f); }
                default: return t < 0f ? 0f : t > 1f ? 1f : t;
            }
        }

        // ---- ready-made curves for field initialisers (the Inspector has the same as presets)

        public static Curve Constant(float value) { return Make(false, new Vector2(0f, value), new Vector2(1f, value)); }
        public static Curve Linear(float from, float to) { return Make(false, new Vector2(0f, from), new Vector2(1f, to)); }
        /// <summary>From `from` to `to`, starting and ending gently (smoothstep).</summary>
        public static Curve EaseInOut(float from, float to)
        {
            float d = to - from;
            return Make(true, new Vector2(0f, from), new Vector2(.25f, from + .15625f * d), new Vector2(.5f, from + .5f * d),
                        new Vector2(.75f, from + .84375f * d), new Vector2(1f, to));
        }
        /// <summary>One full sine wave from 0 up to 1, down to -1 and back (Loop it for a weave).</summary>
        public static Curve Sine()
        {
            return Make(true, new Vector2(0f, 0f), new Vector2(.25f, 1f), new Vector2(.5f, 0f), new Vector2(.75f, -1f), new Vector2(1f, 0f));
        }

        /// <summary>One full cosine wave: 1, 0, -1, 0, 1. As a turn rate (Loop) it weaves evenly left and right.</summary>
        public static Curve Cosine()
        {
            return Make(true, new Vector2(0f, 1f), new Vector2(.25f, 0f), new Vector2(.5f, -1f), new Vector2(.75f, 0f), new Vector2(1f, 1f));
        }

        public static Curve Make(bool smooth, params Vector2[] points)
        {
            var copy = new Vector2[points.Length];
            Array.Copy(points, copy, points.Length);
            return new Curve { Points = copy, Smooth = smooth };
        }
    }
}
