/*************************************************************************
* \file:         DifficultyBar.cs
* \brief         The difficulty bar in the top right (Risk of Rain 2's): the
*                mission's time, the enemy level, and a strip of coloured
*                tiers sliding past a marker. Goes on the Difficulty Bar
*                canvas (Prefabs/UI/Difficulty Bar).
*
* \details
*    LevelManager spawns the prefab in its Difficulty Bar field, so a level
*    needs nothing else; clear that field for a level without the bar. It
*    reads LevelManager.Active.Difficulty (DifficultyClock.cs) and changes
*    nothing.
*
*    The layout is the prefab's. This script finds its pieces by name and
*    skips a missing one:
*
*        Panel/ Time, Level, Tier, Strip/ Segment 1 .. Segment N/ Name
*                                         Marker
*
*    A segment is one tier in view. It is cut off at the strip's ends (the
*    UI has no clipping), so N must be at least tiersShown + 2, rounded up.
*    The last tier never ends: it fills the rest of the strip.
*
*    Hidden while loading, while the pause menu is open, and when the
*    level's Scale With Time is off.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class DifficultyBar : EntityScript
    {
        [Min(0.5f), Tooltip("How many tiers fit across the strip")]
        public float tiersShown = 2.5f;
        [Min(0f), Tooltip("Where the marker stands: 0 = the strip's left end, 1 = its right end")]
        public float markerAt = 0.3f;
        [Tooltip("One per tier, Easy first (DifficultyClock.TierNames); the last is used for any after it")]
        public Color[] tierColours =
        {
            new Color(0.30f, 0.72f, 0.38f),   // Easy
            new Color(0.80f, 0.74f, 0.22f),   // Medium
            new Color(0.90f, 0.52f, 0.16f),   // Hard
            new Color(0.86f, 0.32f, 0.16f),   // Very Hard
            new Color(0.76f, 0.16f, 0.18f),   // Insane
            new Color(0.58f, 0.12f, 0.36f),   // Impossible
            new Color(0.44f, 0.16f, 0.62f),   // Unstoppable
        };

        sealed class Segment
        {
            public Entity Entity;
            public UIRect Rect;
            public UIImage Image;
            public UIText Name;
            public int Tier = -1;
            public bool Shown = true, Named = true;
        }

        readonly List<Segment> segments = new List<Segment>();
        Entity panel;
        UIText time, level, tier;
        UIRect strip, marker;
        bool shown = true;
        int shownSecond = -1, shownLevel = -1, shownTier = -1;

        public bool IsShown { get { return shown; } }

        public override void OnCreate()
        {
            panel = Entity.FindChild("Panel");
            if (panel == null) { Log.Warning("DifficultyBar: no 'Panel' under " + Entity.Name); return; }
            time = Text(panel, "Time");
            level = Text(panel, "Level");
            tier = Text(panel, "Tier");
            Entity stripEntity = panel.FindChild("Strip");
            strip = stripEntity != null ? stripEntity.GetComponent<UIRect>() : null;
            if (strip != null)
            {
                Entity m = stripEntity.FindChild("Marker");
                marker = m != null ? m.GetComponent<UIRect>() : null;
                for (int i = 1; ; i++)
                {
                    Entity e = stripEntity.FindChild("Segment " + i);
                    if (e == null) break;
                    segments.Add(new Segment { Entity = e, Rect = e.GetComponent<UIRect>(), Image = e.GetComponent<UIImage>(), Name = Text(e, "Name") });
                }
            }
            Show(false);
        }

        static UIText Text(Entity under, string name)
        {
            Entity e = under.FindChild(name);
            return e != null ? e.GetComponent<UIText>() : null;
        }

        public override void OnUpdate(float deltaTime)
        {
            LevelManager manager = LevelManager.Active;
            Show(manager != null && manager.scaleWithTime && !manager.Paused);
            if (!shown) return;

            DifficultyState now = manager.Difficulty;
            int second = (int)manager.ElapsedGameSeconds;
            if (time != null && second != shownSecond)
            {
                shownSecond = second;
                time.Text = (second / 60).ToString("00") + ":" + (second % 60).ToString("00");
            }
            if (level != null && now.Level != shownLevel) { shownLevel = now.Level; level.Text = "Enemy Lv. " + now.Level; }
            if (tier != null && now.Tier != shownTier)
            {
                shownTier = now.Tier;
                tier.Text = now.TierName.ToUpperInvariant();
                tier.Color = Color.Lerp(ColourOf(now.Tier), Color.White, 0.5f);   // readable on the dark panel
            }
            Slide(now.TierProgress);
        }

        void Show(bool on)
        {
            if (panel == null || shown == on) return;
            shown = on;
            panel.SetActive(on);
        }

        // progress: 0 = the start of Easy, 1 = the start of Medium, 2.5 = halfway through Hard ...
        void Slide(float progress)
        {
            if (strip == null || segments.Count == 0) return;
            float width = strip.Size.X, height = strip.Size.Y;
            float tierWidth = width / Math.Max(0.5f, tiersShown);
            float markerX = width * MechMath.Clamp01(markerAt);
            if (marker != null) marker.Position = new Vector2(markerX, marker.Position.Y);

            int last = DifficultyClock.TierNames.Length - 1;
            int first = Math.Max(0, (int)Math.Floor(progress - markerX / tierWidth));
            first = Math.Min(first, last);
            for (int i = 0; i < segments.Count; i++)
            {
                Segment s = segments[i];
                int t = first + i;
                float left = Math.Max(0f, markerX + (t - progress) * tierWidth);
                float right = t == last ? width : Math.Min(width, markerX + (t + 1 - progress) * tierWidth);
                bool inView = t <= last && right - left > 0.5f && s.Rect != null;
                // Switched back on before it is written: a switched-off component takes no changes.
                if (s.Shown != inView) { s.Shown = inView; s.Entity.SetActive(inView); }
                if (!inView) continue;
                s.Rect.Position = new Vector2(left, 0f);
                s.Rect.Size = new Vector2(right - left, height);
                if (s.Tier != t)
                {
                    s.Tier = t;
                    if (s.Image != null) s.Image.Color = ColourOf(t);
                    if (s.Name != null) s.Name.Text = DifficultyClock.TierNames[t].ToUpperInvariant();
                }
                if (s.Name == null) continue;
                // The name sits in the middle of the part in view, and goes when it no longer fits.
                bool named = right - left >= DifficultyClock.TierNames[t].Length * s.Name.FontSize * 0.68f + 6f;
                if (s.Named != named) { s.Named = named; s.Name.Entity.SetActive(named); }
            }
        }

        Color ColourOf(int t)
        {
            if (tierColours == null || tierColours.Length == 0) return Color.White;
            return tierColours[Math.Max(0, Math.Min(tierColours.Length - 1, t))];
        }
    }
}
