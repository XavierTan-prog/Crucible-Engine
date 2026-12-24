/*************************************************************************
* \file:         LevelReady.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          24 December 2026
* \version       1.1
* \brief         The short animation of a level up: big words over
*                the fight and a gold burst around the mech. On the root of
*                Prefabs/UI/Level HUD, next to LevelHud.cs, which plays it.
*
* \details
*    Built after the clip Hugo approved. In seconds after the level:
*
*        0.00   the mech flashes gold, the burst starts (the Burst prefab)
*        0.05   LEVEL UP! drops in large, lands at 0.20, bounces a little
*        0.46   under it, which key to press
*        1.45   both go: the words shrink into the badge on the EXP bar (Words Leave At)
*        1.74   the badge shows the new point (LevelHud.cs)
*
*    Speed, sizes and strengths are fields of this script. The places and
*    colours are the prefab's, under "Ready Banner":
*
*        Band, Line Top, Line Bottom, Ready Words, Ready Hint
*
*    Nothing pauses and no control is taken. The burst follows the mech.
*    Levels that come close together start it again instead of queueing up,
*    and the words count them.
*
* \history
*    -v1.0 First version.
*    -v1.1 LEVEL UP! instead of LEVEL READY!: the level comes by itself now.
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    public sealed class LevelReady : EntityScript
    {
        [Min(0.1f)] [Tooltip("2 = the words come and go twice as fast")] public float speed = 1f;
        [Min(0.5f)] [Tooltip("When the words start to leave, seconds after the level")] public float wordsLeaveAt = 1.45f;
        [Min(0.1f)] [Tooltip("1 = as large as in the prefab")] public float wordsSize = 1f;
        [Tooltip("The effect around the mech (Prefabs/VFX/Level Ready). Empty = none")] public Prefab burst;
        [Min(0.1f)] [Tooltip("1 = made for the player's mech, rings 3.8 m wide each way")] public float burstSize = 1f;
        [Min(0f)] [Tooltip("How strongly the mech lights up gold for a moment. 0 = not at all")] public float mechFlash = 0.9f;

        const string Words = "LEVEL UP!";     // the big words; several levels at once add x2, x3
        const float LeaveSeconds = 0.35f;      // the words' way to the badge
        const float GoneAfter = 0.29f;         // of that, when they can't be seen any more

        Entity banner, burstEntity;
        UIText words, hint;
        UIImage band, lineTop, lineBottom;
        UIRect wordsRect, topRect, bottomRect;
        Vector2 wordsPlace, lineSize;
        float wordsFont, bandAlpha, lineAlpha;
        Color wordsColour;

        // Where the words shrink to, from their own place: the badge on the EXP bar's left end. Right for a 16:9
        // screen; on another shape it is a little off, by when the words are nearly gone.
        static readonly Vector2 WayToBar = new Vector2(-917f, 672f);

        bool playing;
        float time;
        int counted;             // levels the words stand for

        /// <summary>The big words are still there, so the badge by the bar waits.</summary>
        public bool WordsUp { get { return playing && time < wordsLeaveAt + GoneAfter; } }

        public override void OnCreate()
        {
            banner = Entity.FindChild("Ready Banner");
            if (banner == null) { Log.Warning("LevelReady: no 'Ready Banner' under the level display, so no words are shown."); return; }
            words = Piece<UIText>("Ready Words");
            hint = Piece<UIText>("Ready Hint");
            band = Piece<UIImage>("Band");
            lineTop = Piece<UIImage>("Line Top");
            lineBottom = Piece<UIImage>("Line Bottom");
            wordsRect = Piece<UIRect>("Ready Words");
            topRect = Piece<UIRect>("Line Top");
            bottomRect = Piece<UIRect>("Line Bottom");
            // What the prefab says is what the animation comes to rest at.
            if (words != null) { wordsFont = words.FontSize; wordsColour = words.Color; }
            if (wordsRect != null) wordsPlace = wordsRect.Position;
            if (band != null) bandAlpha = band.Color.A;
            if (lineTop != null) lineAlpha = lineTop.Color.A;
            if (topRect != null) lineSize = topRect.Size;
            banner.SetActive(false);
        }

        /// <summary>Plays it from the start for this many new levels. In the middle of the one before, its levels are counted in.</summary>
        public void Play(int levels, string keyName)
        {
            counted = playing && time < wordsLeaveAt ? counted + levels : levels;
            playing = true;
            time = 0f;
            if (words != null) words.Text = counted > 1 ? Words + " x" + counted : Words;
            if (hint != null) hint.Text = "Press " + keyName + " when you want your upgrade";
            Draw();
            if (banner != null) banner.SetActive(true);

            MechPlayer mech = MechPlayer.Active;
            StopBurst();   // the one before: only the newest is moved along with the mech
            if (mech != null && burst != null) burstEntity = Effect.Play(burst, mech.Feet, Quaternion.Identity, burstSize);
        }

        /// <summary>The cards are open: the words leave now. Those that have not landed yet don't come at all.</summary>
        public void Leave()
        {
            if (!playing || time >= wordsLeaveAt) return;
            if (time < 0.2f) Stop();
            else time = wordsLeaveAt;
        }

        /// <summary>Everything off at once: a menu, or the mech is gone.</summary>
        public void Stop()
        {
            if (!playing) return;
            playing = false;
            if (banner != null) banner.SetActive(false);
            if (MechPlayer.Active != null) MechPlayer.Active.ReadyFlash = 0f;
        }

        public override void OnUpdate(float deltaTime)
        {
            // The burst goes where the mech goes, and ends with it. Otherwise it ends by itself.
            MechPlayer mech = MechPlayer.Active;
            if (mech == null || mech.IsDead) StopBurst();
            else if (burstEntity != null)
            {
                if (Effect.IsPlaying(burstEntity)) burstEntity.Transform.WorldPosition = mech.Feet;
                else burstEntity = null;   // over: the same copy may be played again by someone else
            }
            if (!playing) return;
            time += deltaTime * speed;
            if (time >= wordsLeaveAt + LeaveSeconds) { Stop(); return; }
            Draw();
            if (mech != null) mech.ReadyFlash = mechFlash * (time < 0.05f ? time / 0.05f : 1f - Part(0.05f, 0.42f));
        }

        // Not part of Stop: opening the cards early ends the words, and the burst may finish.
        void StopBurst()
        {
            if (burstEntity != null && Effect.IsPlaying(burstEntity)) Effect.Stop(burstEntity);
            burstEntity = null;
        }

        void Draw()
        {
            float leaving = Part(wordsLeaveAt, wordsLeaveAt + LeaveSeconds);
            if (words != null)
            {
                float landing = Part(0.05f, 0.20f), bounce = Part(0.20f, 0.42f), away = leaving * leaving;   // speeding up on the way out
                float size = Mix(1.75f, 1f, landing * landing * landing) + 0.07f * (float)Math.Sin(bounce * Math.PI);
                size *= Mix(1f, 0.2f, away);
                words.FontSize = Math.Max(1f, wordsFont * wordsSize * size);
                float seen = Part(0.05f, 0.12f) * (1f - Part(wordsLeaveAt + 0.17f, wordsLeaveAt + 0.31f));
                Color colour = Color.Lerp(Color.White, wordsColour, Part(0.05f, 0.5f));
                words.Color = new Color(colour.R, colour.G, colour.B, wordsColour.A * seen);
                if (wordsRect != null) wordsRect.Position = new Vector2(wordsPlace.X + WayToBar.X * away, wordsPlace.Y + WayToBar.Y * away);
            }
            if (hint != null) hint.Color = new Color(1f, 1f, 1f, Part(0.36f, 0.46f) * (1f - Part(wordsLeaveAt - 0.03f, wordsLeaveAt + 0.07f)));

            float back = Part(0f, 0.15f) * (1f - Part(wordsLeaveAt, wordsLeaveAt + 0.25f));
            Fade(band, bandAlpha * back);
            Fade(lineTop, lineAlpha * back);
            Fade(lineBottom, lineAlpha * back);
            float sweep = Part(0.18f, 0.62f);
            Vector2 line = new Vector2(lineSize.X * (1f - (1f - sweep) * (1f - sweep)), lineSize.Y);   // slowing down
            if (topRect != null) topRect.Size = line;
            if (bottomRect != null) bottomRect.Size = line;
        }

        // How far the animation is between two moments, 0 to 1.
        float Part(float from, float to) { return MechMath.Clamp01((time - from) / (to - from)); }

        static float Mix(float from, float to, float t) { return from + (to - from) * t; }

        static void Fade(UIImage image, float alpha)
        {
            if (image == null) return;
            Color colour = image.Color;
            image.Color = new Color(colour.R, colour.G, colour.B, alpha);
        }

        T Piece<T>(string name) where T : class
        {
            Entity child = banner.FindChild(name);
            return child != null ? child.GetComponent<T>() : null;
        }
    }
}
