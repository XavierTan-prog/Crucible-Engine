/*************************************************************************
* \file:         LevelReady.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          25 December 2026
* \version       1.6
* \brief         The short animation of a level up: big words over the fight
*                that turn into a golden orb, which flies to the pull tab and
*                brings the point there, and a gold burst around the mech. On
*                the root of Prefabs/UI/Level HUD, next to LevelHud.cs, which
*                plays it.
*
* \details
*    The timing, in seconds after the level:
*
*        0.00   the mech flashes gold, the burst starts (the Burst prefab)
*        0.05   LEVEL UP! drops in large, lands at 0.20, bounces a little
*        0.46   under it, which key to press
*        1.45   the words shrink (Words Leave At), and the orb grows there
*        1.80   the words are gone; the orb pulls back a little
*        2.00   it flies to the tab, slow at first (Flight Seconds)
*        2.45   it lands: a ring, and the tab counts the point (UpgradeTab.cs)
*
*    The places, sizes and colours are the prefab's: "Ready Banner" (Band,
*    Line Top, Line Bottom, Ready Words, Ready Hint) and "Orb" (Orb Core, 16
*    Orb Tails, Orb Ring). The way is measured on the screen, from the words
*    to "Tab Fill", so it ends on the tab with any shape of screen, and also
*    while the menu slides out.
*
*    Nothing pauses and no control is taken. The burst follows the mech.
*
*    Another level while the words stand in the middle: they count it (x2, x3)
*    with a bounce and stay a little longer, and one orb brings all the
*    points. While they shrink: new words right after. While the orb flies:
*    new words at once, the orb goes on.
*    The menu is open, or is opened: the words turn into the orb as soon as
*    they have landed, so nothing lies over the cards for long.
*
* \history
*    -v1.0 First version.
*    -v1.1 LEVEL UP! instead of LEVEL READY!: the level comes by itself now.
*    -v1.2 The words stand on the EXP bar and fade there.
*    -v1.3 They come in large in the middle again, and then go to the bar.
*    -v1.4 They turn into an orb that flies to the pull tab.
*    -v1.5 The orb also comes while the menu is open.
*    -v1.6 WordsUp: the text about a found rune waits for the words.
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    public sealed class LevelReady : EntityScript
    {
        [Min(0.5f)] [Tooltip("When the words turn into the orb, seconds after the level")] public float wordsLeaveAt = 1.45f;
        [Min(0.1f)] [Tooltip("How long the orb flies to the pull tab, in seconds")] public float flightSeconds = 0.45f;
        [Tooltip("The effect around the mech (Prefabs/VFX/Level Ready). Empty = none")] public Prefab burst;
        [Min(0.1f)] [Tooltip("1 = made for the player's mech, rings 3.8 m wide each way")] public float burstSize = 1f;
        [Min(0f)] [Tooltip("How strongly the mech lights up gold for a moment. 0 = not at all")] public float mechFlash = 0.9f;

        const string Words = "LEVEL UP!";     // several levels at once add x2, x3
        const float Landed = 0.20f;            // from here on the words may leave
        const float BounceSeconds = 0.22f, BounceSize = 0.07f;
        const float FlashEnds = 0.42f;         // the mech's gold light, seconds after the level

        // The orb, in seconds after the words begin to leave.
        const float WordsGoneAt = 0.35f, OrbFrom = 0.18f, OrbFull = 0.37f, FliesAt = 0.55f;
        const float RingSeconds = 0.4f;
        const float SpentSeconds = 0.15f;      // how fast an orb fades that has nothing to bring
        const float SmallestWords = 0.08f;     // what they shrink to
        const float BackX = -34f, BackY = 12f; // how far it pulls back
        const float BendAlong = 0.575f, BendUp = -136f;   // the bend of its way: this part of the way across, and this much higher
        const float TailStep = 0.007f, TailShrinks = 0.045f, TailAlpha = 0.34f;   // each copy is later and smaller than the one before
        const int TailCount = 16;

        Entity banner, orb, burstEntity;
        UIText words, hint;
        UIImage band, lineTop, lineBottom;
        UIRect wordsRect, topRect, bottomRect, tabRect;
        Vector2 lineSize;
        float wordsFont, bandAlpha, lineAlpha;
        Color wordsColour;
        readonly UIRect[] orbRects = new UIRect[TailCount + 1];     // 0 = the orb, then its tail
        readonly UIImage[] orbImages = new UIImage[TailCount + 1];
        UIRect ringRect;
        UIImage ringImage;
        Vector2 orbSize, ringSize;

        // Where the words and the tab's number are, in reference pixels from the screen's top left corner. These are
        // the places on a 16:9 screen.
        Vector2 from = new Vector2(960f, 232f), to = new Vector2(1899f, 365f);
        static readonly Vector2 NumberOnTab = new Vector2(25f, 31f);   // from the tab's top left corner

        static LevelReady active;
        bool playing;            // the words are up
        bool shrinking;          // they are turning into the orb
        float time;              // since they came
        float leaveWhen;         // the time they leave at; another level moves it back
        bool leaveNow;           // the menu is open: as soon as they have landed
        int counted;             // levels the words stand for
        int queued;              // levels that came while they shrank: the next words are for these
        string keyName = "";

        bool flying;             // the orb is there, or about to grow
        float orbTime;           // since the words began to leave
        float orbSeen;           // 1, or less when it has nothing to bring any more
        int carried;             // levels it brings
        float ringTime = 10f;    // since it landed
        float sinceLevel = 10f;  // seconds since the newest level, for the mech's flash
        float sinceBounce = 10f; // the bounce of a counted level

        /// <summary>The words are in the middle of the screen now, in this scene's level display.</summary>
        public static bool WordsUp { get { return active != null && active.Entity.IsAlive && active.playing; } }

        /// <summary>Points that are still on their way to the tab, as words or as the orb.</summary>
        public int OnTheWay { get { return counted + queued + carried; } }

        /// <summary>The player has already spent the last point, so the orb fades on its way and does not land.</summary>
        public bool Spent { get; set; }

        // Nothing left to draw, and the mech's light is out again.
        bool Over { get { return !playing && !flying && ringTime >= RingSeconds && sinceLevel >= FlashEnds; } }

        public override void OnCreate()
        {
            active = this;
            banner = Entity.FindChild("Ready Banner");
            orb = Entity.FindChild("Orb");
            if (banner == null || orb == null) Log.Warning("LevelReady: the level display needs a 'Ready Banner' and an 'Orb', or a part of the level up is missing.");
            words = Piece<UIText>(banner, "Ready Words");
            hint = Piece<UIText>(banner, "Ready Hint");
            band = Piece<UIImage>(banner, "Band");
            lineTop = Piece<UIImage>(banner, "Line Top");
            lineBottom = Piece<UIImage>(banner, "Line Bottom");
            wordsRect = Piece<UIRect>(banner, "Ready Words");
            topRect = Piece<UIRect>(banner, "Line Top");
            bottomRect = Piece<UIRect>(banner, "Line Bottom");
            tabRect = Piece<UIRect>(Entity, "Tab Fill");
            for (int i = 0; i <= TailCount; i++)
            {
                string name = i == 0 ? "Orb Core" : "Orb Tail " + i;
                orbRects[i] = Piece<UIRect>(orb, name);
                orbImages[i] = Piece<UIImage>(orb, name);
            }
            ringRect = Piece<UIRect>(orb, "Orb Ring");
            ringImage = Piece<UIImage>(orb, "Orb Ring");
            // What the prefab says is what the animation comes to rest at.
            if (words != null) { wordsFont = words.FontSize; wordsColour = words.Color; }
            if (band != null) bandAlpha = band.Color.A;
            if (lineTop != null) lineAlpha = lineTop.Color.A;
            if (topRect != null) lineSize = topRect.Size;
            if (orbRects[0] != null) orbSize = orbRects[0].Size;
            if (ringRect != null) ringSize = ringRect.Size;
            Show(false, false);
        }

        /// <summary>A level up, for this many new levels.</summary>
        public void Play(int levels, string key)
        {
            sinceLevel = 0f;
            keyName = key;
            if (shrinking) queued += levels;
            else if (playing)
            {
                counted += levels;
                sinceBounce = 0f;
                leaveWhen = Math.Max(leaveWhen, time + wordsLeaveAt - Landed);   // time to read the new number
                if (words != null) words.Text = Say(counted);
            }
            else StartWords(levels);
            Draw();
            Show(playing, flying || ringTime < RingSeconds);

            MechPlayer mech = MechPlayer.Active;
            StopBurst();   // the one before: only the newest is moved along with the mech
            if (mech != null && burst != null) burstEntity = Effect.Play(burst, mech.Feet, Quaternion.Identity, burstSize);
        }

        void StartWords(int levels)
        {
            playing = true;
            shrinking = leaveNow = false;
            time = 0f;
            sinceBounce = 10f;
            counted = levels;
            leaveWhen = wordsLeaveAt;
            if (words != null) words.Text = Say(counted);
            if (hint != null) hint.Text = "Press " + keyName + " to open the Upgrade menu";
        }

        /// <summary>The menu is open: the words turn into the orb now. Called every frame it is.</summary>
        public void Leave() { leaveNow = playing; }

        /// <summary>Everything off at once: a menu, or the mech is gone. The tab then has all the points.</summary>
        public void Stop()
        {
            if (Over) return;
            playing = shrinking = flying = false;
            counted = queued = carried = 0;
            sinceLevel = sinceBounce = ringTime = 10f;
            Show(false, false);
            MechPlayer mech = MechPlayer.Active;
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
            ringTime += deltaTime;
            if (flying)
            {
                orbTime += deltaTime;
                orbSeen = MechMath.Clamp01(orbSeen + (Spent ? -deltaTime : deltaTime) / SpentSeconds);
                MeasureEnd();   // the tab moves with the menu
                if (orbTime >= FliesAt + flightSeconds)
                {
                    flying = false;
                    carried = 0;
                    ringTime = Spent ? 10f : 0f;
                }
            }
            if (playing)
            {
                time += deltaTime;
                if (shrinking)
                {
                    if (orbTime >= WordsGoneAt)
                    {
                        playing = shrinking = false;
                        int next = queued;
                        queued = 0;
                        if (next > 0) StartWords(next);
                    }
                }
                // One orb at a time: words that have to hurry wait for the one before.
                else if (!flying && time >= Landed && (leaveNow || time >= leaveWhen))
                {
                    MeasureStart();
                    MeasureEnd();
                    shrinking = flying = true;
                    orbTime = 0f;
                    orbSeen = 1f;
                    carried = counted;
                    counted = 0;
                }
            }
            Draw();
            Show(playing, flying || ringTime < RingSeconds);
            if (mech != null) mech.ReadyFlash = mechFlash * (sinceLevel < 0.05f ? sinceLevel / 0.05f : 1f - Between(sinceLevel, 0.05f, FlashEnds));
        }

        // Not part of Stop: after a pause the burst may finish.
        void StopBurst()
        {
            if (burstEntity != null && Effect.IsPlaying(burstEntity)) Effect.Stop(burstEntity);
            burstEntity = null;
        }

        // Both read where a piece was drawn last frame, and keep the place they had if it was not.
        void MeasureStart()
        {
            Vector2 min, max;
            float scale;
            if (Measure(wordsRect, out min, out max, out scale)) from = (min + max) * (0.5f / scale);
        }

        void MeasureEnd()
        {
            Vector2 min, max;
            float scale;
            if (Measure(tabRect, out min, out max, out scale)) to = min * (1f / scale) + NumberOnTab;
        }

        // scale: screen pixels in a reference pixel.
        static bool Measure(UIRect rect, out Vector2 min, out Vector2 max, out float scale)
        {
            min = max = Vector2.Zero;
            scale = 1f;
            if (rect == null || !rect.GetScreenRect(out min, out max)) return false;
            scale = (max.X - min.X) / Math.Max(1f, rect.Size.X);
            return scale > 0f;
        }

        void Draw()
        {
            if (playing) DrawWords();
            DrawOrb();
            if (ringImage != null)
            {
                float grown = MechMath.Clamp01(ringTime / RingSeconds), left = 1f - grown;
                ringImage.Color = new Color(1f, 1f, 1f, flying ? 0f : (float)Math.Pow(left, 1.3));
                if (ringRect != null)
                {
                    ringRect.Position = to;
                    ringRect.Size = ringSize * MechMath.Lerp(0.25f, 1.7f, 1f - left * left * left);
                }
            }
        }

        void DrawWords()
        {
            float leaving = shrinking ? orbTime : 0f;
            float small = MechMath.Clamp01(leaving / WordsGoneAt);
            small = small * small * small;   // slow at first

            float landing = Part(0.05f, Landed);
            float size = MechMath.Lerp(1.75f, 1f, landing * landing * landing) + BounceSize * (float)Math.Sin(Part(Landed, Landed + BounceSeconds) * Math.PI);
            size *= 1f + BounceSize * (float)Math.Sin(MechMath.Clamp01(sinceBounce / BounceSeconds) * Math.PI);
            size *= MechMath.Lerp(1f, SmallestWords, small);
            if (words != null)
            {
                float seen = Part(0.05f, 0.12f) * (1f - Between(leaving, WordsGoneAt * 0.7f, WordsGoneAt));
                Color colour = Color.Lerp(Color.White, wordsColour, Math.Min(Part(0.05f, 0.5f), 1f - 0.8f * small));   // white as they come and go
                words.FontSize = Math.Max(1f, wordsFont * size);
                words.Color = WithAlpha(colour, wordsColour.A * seen);
            }

            // The band, the lines and the key are gone soon after the words begin to leave.
            float out25 = 1f - MechMath.Clamp01(leaving / 0.25f), out07 = 1f - MechMath.Clamp01(leaving / 0.07f);
            // No word about the key when the menu is open already.
            if (hint != null) hint.Color = new Color(1f, 1f, 1f, leaveNow ? 0f : Part(0.36f, 0.46f) * out07);
            float back = Part(0f, 0.15f) * out25;
            Fade(band, bandAlpha * back);
            Fade(lineTop, lineAlpha * back);
            Fade(lineBottom, lineAlpha * back);
            float sweep = Part(0.18f, 0.62f);
            Vector2 line = new Vector2(lineSize.X * (1f - (1f - sweep) * (1f - sweep)), lineSize.Y);   // slowing down
            if (topRect != null) topRect.Size = line;
            if (bottomRect != null) bottomRect.Size = line;
        }

        void DrawOrb()
        {
            float there = flying ? orbSeen : 0f;   // when only the ring is left, it is gone
            float grown = Between(orbTime, OrbFrom, OrbFull);
            float size = grown * (1f + 0.35f * (float)Math.Sin(grown * Math.PI));   // a little too large on the way
            size *= MechMath.Lerp(1.4f, 0.8f, (orbTime - FliesAt) / flightSeconds);
            size *= 1f - 0.12f * (float)Math.Sin(Between(orbTime, WordsGoneAt, FliesAt) * Math.PI);
            for (int i = 0; i <= TailCount; i++)
            {
                if (orbRects[i] == null || orbImages[i] == null) continue;
                float alpha = i == 0 ? there : orbTime > FliesAt ? there * TailAlpha * (1f - i / (TailCount + 1f)) : 0f;
                orbImages[i].Color = new Color(1f, 1f, 1f, alpha);
                orbRects[i].Size = orbSize * (size * (1f - i * TailShrinks));
                orbRects[i].Position = OrbPlace(i == 0 ? orbTime : Math.Max(FliesAt, orbTime - i * TailStep));
            }
        }

        // Where the orb is at a time: it pulls back softly, then flies along a curve, slow at first and fast at the end.
        Vector2 OrbPlace(float at)
        {
            float back = Between(at, WordsGoneAt, FliesAt), rest = 2f - 2f * back;
            back = back < 0.5f ? 4f * back * back * back : 1f - rest * rest * rest * 0.5f;
            Vector2 start = from + new Vector2(BackX, BackY) * back;
            Vector2 bend = new Vector2(from.X + (to.X - from.X) * BendAlong, from.Y + BendUp);
            float way = (float)Math.Pow(MechMath.Clamp01((at - FliesAt) / flightSeconds), 2.1), left = 1f - way;
            return start * (left * left) + bend * (2f * way * left) + to * (way * way);
        }

        bool bannerShown = true, orbShown = true;   // as in the prefab

        void Show(bool middle, bool flight)
        {
            if (banner != null && middle != bannerShown) banner.SetActive(middle);
            if (orb != null && flight != orbShown) orb.SetActive(flight);
            bannerShown = middle;
            orbShown = flight;
        }

        static string Say(int levels) { return levels > 1 ? Words + " x" + levels : Words; }

        // How far the words' time is between two moments, 0 to 1.
        float Part(float start, float end) { return Between(time, start, end); }

        static float Between(float now, float start, float end) { return MechMath.Clamp01((now - start) / (end - start)); }

        static Color WithAlpha(Color colour, float alpha) { return new Color(colour.R, colour.G, colour.B, alpha); }

        static void Fade(UIImage image, float alpha) { if (image != null) image.Color = WithAlpha(image.Color, alpha); }

        static T Piece<T>(Entity parent, string name) where T : class
        {
            Entity child = parent != null ? parent.FindChild(name) : null;
            return child != null ? child.GetComponent<T>() : null;
        }
    }
}
