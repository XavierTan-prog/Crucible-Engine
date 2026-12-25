/*************************************************************************
* \file:         LevelReady.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          24 December 2026
* \version       1.3
* \brief         The short animation of a level up: big words over the fight
*                that move down onto the EXP bar, and a gold burst around the
*                mech. On the root of Prefabs/UI/Level HUD, next to
*                LevelHud.cs, which plays it.
*
* \details
*    The timing, in seconds after the level:
*
*        0.00   the mech flashes gold, the burst starts (the Burst prefab)
*        0.05   LEVEL UP! drops in large, lands at 0.20, bounces a little
*        0.46   under it, which key to press
*        1.45   the words glide down to the EXP bar and shrink (Words Leave At)
*        1.95   the badge with the point and the key's box pop in (LevelHud.cs)
*        2.00   the words stand on the bar and bounce a little (Glide Seconds)
*        2.60   they fade away slowly, gone at 5.00 (Hold On Bar, Fade Seconds)
*
*    Keep Until Opened is the other ending: they stay on the bar until the
*    player opens the cards, and fade then. Levels that come meanwhile are
*    counted there. With Test Keys on (Level Rules), O switches between the two.
*
*    The places, sizes and colours are the prefab's: "Ready Banner" (Band,
*    Line Top, Line Bottom, Ready Words, Ready Hint) for the middle of the
*    screen, "Bar Words" for the bar. The words are two texts because the
*    outline and the glow do not shrink with the letters. On the way both are
*    in the same place at the same size, and the small one takes over.
*
*    Nothing pauses and no control is taken. The burst follows the mech.
*
*    Another level while the words are in the middle or on their way: they
*    count it (x2, x3) with a bounce and go on from where they are. Once they
*    stand on the bar, a new level gets new words in the middle.
*    The cards open: the words go down at once, and a level that comes while
*    they are open shows on the bar only, so nothing lies over the cards.
*
* \history
*    -v1.0 First version.
*    -v1.1 LEVEL UP! instead of LEVEL READY!: the level comes by itself now.
*    -v1.2 The words stand on the EXP bar and fade there.
*    -v1.3 They come in large in the middle again, and then go to the bar.
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    public sealed class LevelReady : EntityScript
    {
        [Min(0.5f)] [Tooltip("When the words leave the middle, seconds after the level")] public float wordsLeaveAt = 1.45f;
        [Min(0.1f)] [Tooltip("How long they take from there to the EXP bar, in seconds")] public float glideSeconds = 0.55f;
        [Min(0f)] [Tooltip("How long they stand on the bar before they fade, in seconds")] public float holdOnBar = 0.6f;
        [Min(0.1f)] [Tooltip("How long they take to fade away, in seconds")] public float fadeSeconds = 2.4f;
        [Tooltip("On: the words stay on the bar until the player opens the cards, and only then fade")] public bool keepUntilOpened = false;
        [Tooltip("The effect around the mech (Prefabs/VFX/Level Ready). Empty = none")] public Prefab burst;
        [Min(0.1f)] [Tooltip("1 = made for the player's mech, rings 3.8 m wide each way")] public float burstSize = 1f;
        [Min(0f)] [Tooltip("How strongly the mech lights up gold for a moment. 0 = not at all")] public float mechFlash = 0.9f;

        const string Words = "LEVEL UP!";     // several levels at once add x2, x3
        const float Landed = 0.20f;            // from here on the words may leave
        const float BounceSeconds = 0.22f, BounceSize = 0.07f, BarBounceSize = 0.10f;
        const float FlashEnds = 0.42f;         // the mech's gold light, seconds after the level
        const float BadgeEarly = 0.05f;        // the badge comes this long before the words are there
        const float FadeInSeconds = 0.1f;      // on the bar, for words that come there directly
        const float HurrySeconds = 0.15f;      // the old words' fade when new ones are about to come down

        Entity banner, burstEntity;
        UIText words, hint, barWords;
        UIImage band, lineTop, lineBottom;
        UIRect wordsRect, topRect, bottomRect, barRect;
        Vector2 wordsPlace, barPlace, lineSize;
        float wordsFont, barFont, bandAlpha, lineAlpha;
        Color wordsColour, barColour;

        // From the words' place in the middle to the one on the bar, in reference pixels. Measured when they leave,
        // because the bar hangs on a corner of the screen; this is it on a 16:9 screen.
        Vector2 way = new Vector2(-737f, 639f);

        bool playing;            // the words are in the middle or on their way
        float time;              // since they came
        float leaveWhen;         // the time they leave at; another level moves it back
        bool leaveNow;           // the cards are open: as soon as they have landed
        float glide;             // how far on their way, 0 to 1
        int counted;             // levels the words stand for

        float barHold, barSeen;  // the words on the bar: seconds until they fade, and how visible they are
        int barCounted;
        bool kept;               // they stay until the cards open (Keep Until Opened)
        float sinceLevel = 10f;  // seconds since the newest level, for the mech's flash
        float sinceBounce = 10f, bounceSize;   // the bounce of a counted level, and of the words landing on the bar

        /// <summary>The words are not at the EXP bar yet, so the badge there waits.</summary>
        public bool WordsUp { get { return playing && (1f - glide) * glideSeconds > BadgeEarly; } }

        // Nothing left to draw, and the mech's light is out again.
        bool Over { get { return !playing && !kept && barSeen <= 0f && barHold <= 0f && sinceLevel >= FlashEnds; } }

        public override void OnCreate()
        {
            banner = Entity.FindChild("Ready Banner");
            Entity small = Entity.FindChild("Bar Words");
            if (banner == null || small == null) Log.Warning("LevelReady: the level display needs a 'Ready Banner' and 'Bar Words', or some of the words are missing.");
            words = Piece<UIText>("Ready Words");
            hint = Piece<UIText>("Ready Hint");
            band = Piece<UIImage>("Band");
            lineTop = Piece<UIImage>("Line Top");
            lineBottom = Piece<UIImage>("Line Bottom");
            wordsRect = Piece<UIRect>("Ready Words");
            topRect = Piece<UIRect>("Line Top");
            bottomRect = Piece<UIRect>("Line Bottom");
            barWords = small != null ? small.GetComponent<UIText>() : null;
            barRect = small != null ? small.GetComponent<UIRect>() : null;
            // What the prefab says is what the animation comes to rest at.
            if (words != null) { wordsFont = words.FontSize; wordsColour = words.Color; }
            if (wordsRect != null) wordsPlace = wordsRect.Position;
            if (barWords != null) { barFont = barWords.FontSize; barColour = barWords.Color; }
            if (barRect != null) barPlace = barRect.Position;
            if (band != null) bandAlpha = band.Color.A;
            if (lineTop != null) lineAlpha = lineTop.Color.A;
            if (topRect != null) lineSize = topRect.Size;
            Show(false, false);
        }

        /// <summary>A level up, for this many new levels. onBar: the cards are open, so the words come on the EXP bar only.</summary>
        public void Play(int levels, string keyName, bool onBar)
        {
            sinceLevel = 0f;
            if (playing || kept || onBar) Bounce(BounceSize);
            if (playing)
            {
                counted += levels;
                if (glide <= 0f) leaveWhen = Math.Max(leaveWhen, time + wordsLeaveAt - Landed);   // time to read the new number
            }
            else if (kept || onBar)
            {
                barCounted = kept || barHold > 0f ? barCounted + levels : levels;
                if (!kept) barHold = FadeInSeconds + holdOnBar;
                if (barWords != null) barWords.Text = Say(barCounted);
            }
            else
            {
                playing = true;
                leaveNow = false;
                time = glide = 0f;
                counted = levels;
                leaveWhen = wordsLeaveAt;
                barHold = 0f;   // words that still stand on the bar make room
                if (hint != null) hint.Text = "Press " + keyName + " when you want your upgrade";
            }
            if (playing && words != null) words.Text = Say(counted);
            if (playing && glide > 0f && barWords != null) barWords.Text = Say(counted);
            Draw();
            Show(playing, true);

            MechPlayer mech = MechPlayer.Active;
            StopBurst();   // the one before: only the newest is moved along with the mech
            if (mech != null && burst != null) burstEntity = Effect.Play(burst, mech.Feet, Quaternion.Identity, burstSize);
        }

        /// <summary>The cards are open: the words go down to the bar now, and those kept there fade.</summary>
        public void Leave()
        {
            if (playing) leaveNow = true;
            kept = false;
        }

        /// <summary>For trying both endings (LevelHud.cs, a test key). Says on the bar which one is on now.</summary>
        public void SwitchEnding(string keyName)
        {
            keepUntilOpened = !keepUntilOpened;
            Log.Info("LevelReady: keepUntilOpened is now " + keepUntilOpened + ".");
            if (playing) return;   // the words on their way show it soon enough
            kept = false;
            barCounted = 0;
            barHold = 1f;
            if (barWords != null) barWords.Text = keepUntilOpened ? "STAYS UNTIL " + keyName : "FADES BY ITSELF";
        }

        /// <summary>Everything off at once: a menu, or the mech is gone. Words that are kept wait on the bar for the end of the menu.</summary>
        public void Stop()
        {
            if (Over) return;
            MechPlayer mech = MechPlayer.Active;
            bool wait = kept || (playing && keepUntilOpened && !leaveNow);
            if (wait && mech != null && !mech.IsDead)
            {
                if (!playing) return;   // on the bar already, and that is hidden in a menu
                barCounted = counted;
                if (barWords != null) barWords.Text = Say(barCounted);
                playing = false;
                glide = barHold = 0f;
                kept = true;
                barSeen = 1f;
                sinceLevel = sinceBounce = 10f;
                Draw();
                Show(false, true);
                mech.ReadyFlash = 0f;
                return;
            }
            playing = kept = false;
            glide = barHold = barSeen = 0f;
            sinceLevel = sinceBounce = 10f;
            Show(false, false);
            if (mech != null) mech.ReadyFlash = 0f;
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
            if (Over) return;

            sinceLevel += deltaTime;
            sinceBounce += deltaTime;
            bool leaving = playing && (leaveNow || time + deltaTime >= leaveWhen) && time >= Landed;
            if (glide <= 0f) MoveBarWords(deltaTime, leaving);
            if (playing)
            {
                time += deltaTime;
                if (glide > 0f) glide += deltaTime / Math.Max(0.01f, glideSeconds);
                else if (leaving && barSeen <= 0f)
                {
                    MeasureWay();
                    glide = Math.Max(0.001f, deltaTime / Math.Max(0.01f, glideSeconds));
                    if (barWords != null) barWords.Text = Say(counted);
                }
                if (glide >= 1f)   // on the bar: the small words stay, the rest is over
                {
                    playing = false;
                    glide = 0f;
                    barSeen = 1f;
                    barHold = holdOnBar;
                    barCounted = counted;
                    kept = keepUntilOpened && !leaveNow;
                    if (sinceBounce >= BounceSeconds) Bounce(BarBounceSize);
                }
            }
            Draw();
            Show(playing, playing || kept || barSeen > 0f || barHold > 0f);
            if (mech != null) mech.ReadyFlash = mechFlash * (sinceLevel < 0.05f ? sinceLevel / 0.05f : 1f - Between(sinceLevel, 0.05f, FlashEnds));
        }

        void Bounce(float size) { sinceBounce = 0f; bounceSize = size; }

        // Not part of Stop: after a pause the burst may finish.
        void StopBurst()
        {
            if (burstEntity != null && Effect.IsPlaying(burstEntity)) Effect.Stop(burstEntity);
            burstEntity = null;
        }

        // The words that stand on the bar, not those on their way: visible, then fading.
        void MoveBarWords(float deltaTime, bool hurry)
        {
            if (kept || barHold > 0f)
            {
                if (!kept) barHold -= deltaTime;
                barSeen = Math.Min(1f, barSeen + deltaTime / FadeInSeconds);
            }
            else barSeen = Math.Max(0f, barSeen - deltaTime / Math.Max(0.01f, hurry ? HurrySeconds : fadeSeconds));
        }

        // Both texts still stand in their own places here, and were drawn there last frame.
        void MeasureWay()
        {
            Vector2 min, max, barMin, barMax;
            if (wordsRect == null || barRect == null || !wordsRect.GetScreenRect(out min, out max) || !barRect.GetScreenRect(out barMin, out barMax)) return;
            float scale = (max.X - min.X) / Math.Max(1f, wordsRect.Size.X);   // screen pixels in a reference pixel
            if (scale <= 0f || barMax.X <= barMin.X) return;                  // never laid out
            way = (barMin + barMax - min - max) * (0.5f / scale);             // from middle to middle
        }

        void Draw()
        {
            float left = MechMath.Clamp01(glide), gone = left * left * (3f - 2f * left);   // starts and ends softly
            float bump = bounceSize * (float)Math.Sin(MechMath.Clamp01(sinceBounce / BounceSeconds) * Math.PI);

            float landing = Part(0.05f, Landed);
            float size = wordsFont * (Mix(1.75f, 1f, landing * landing * landing) + BounceSize * (float)Math.Sin(Part(Landed, Landed + BounceSeconds) * Math.PI));
            size = Mix(size, barFont, gone) * (1f + bump);
            if (words != null)
            {
                // They only go once the small words in the same place are solid, so the letters never look thin.
                float seen = Part(0.05f, 0.12f) * (1f - Between(left, 0.6f, 1f));
                Color colour = Color.Lerp(Color.White, wordsColour, Part(0.05f, 0.5f));
                words.FontSize = Math.Max(1f, size);
                words.Color = new Color(colour.R, colour.G, colour.B, wordsColour.A * seen);
            }
            if (wordsRect != null) wordsRect.Position = wordsPlace + way * gone;
            if (barWords != null)
            {
                bool moving = glide > 0f;
                barWords.FontSize = Math.Max(1f, moving ? size : barFont * (playing ? 1f : 1f + bump));
                barWords.Color = new Color(barColour.R, barColour.G, barColour.B, barColour.A * (moving ? Between(left, 0.3f, 0.6f) : barSeen));
                if (barRect != null) barRect.Position = moving ? barPlace - way * (1f - gone) : barPlace;
            }
            if (!playing) return;

            // The band, the lines and the key stay in the middle and are gone soon after the words leave.
            float out25 = 1f - MechMath.Clamp01(left * glideSeconds / 0.25f), out07 = 1f - MechMath.Clamp01(left * glideSeconds / 0.07f);
            if (hint != null) hint.Color = new Color(1f, 1f, 1f, Part(0.36f, 0.46f) * out07);
            float back = Part(0f, 0.15f) * out25;
            Fade(band, bandAlpha * back);
            Fade(lineTop, lineAlpha * back);
            Fade(lineBottom, lineAlpha * back);
            float sweep = Part(0.18f, 0.62f);
            Vector2 line = new Vector2(lineSize.X * (1f - (1f - sweep) * (1f - sweep)), lineSize.Y);   // slowing down
            if (topRect != null) topRect.Size = line;
            if (bottomRect != null) bottomRect.Size = line;
        }

        bool bannerShown = true, barShown = true;   // as in the prefab

        void Show(bool middle, bool bar)
        {
            if (banner != null && middle != bannerShown) banner.SetActive(middle);
            if (barWords != null && bar != barShown) barWords.Entity.SetActive(bar);
            bannerShown = middle;
            barShown = bar;
        }

        static string Say(int levels) { return levels > 1 ? Words + " x" + levels : Words; }

        // How far the words' time is between two moments, 0 to 1.
        float Part(float from, float to) { return Between(time, from, to); }

        static float Between(float now, float from, float to) { return MechMath.Clamp01((now - from) / (to - from)); }

        static float Mix(float from, float to, float t) { return from + (to - from) * t; }

        static void Fade(UIImage image, float alpha)
        {
            if (image == null) return;
            Color colour = image.Color;
            image.Color = new Color(colour.R, colour.G, colour.B, alpha);
        }

        T Piece<T>(string name) where T : class
        {
            Entity child = banner != null ? banner.FindChild(name) : null;
            return child != null ? child.GetComponent<T>() : null;
        }
    }
}
