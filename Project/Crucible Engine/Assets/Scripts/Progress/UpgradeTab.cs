/*************************************************************************
* \file:         UpgradeTab.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          25 December 2026
* \version       1.2
* \brief         The Upgrade menu's box and the pull tab on it: one piece at
*                the right edge of the screen that slides out and back.
*                LevelHud.cs owns it and says what it shows.
*
* \details
*    The layout is Level HUD.cprefab's
*    "Upgrade Menu", which stands there in its open place:
*
*        Halo Tab, Halo Menu       the gold light around it, closed and open
*        Cards                     the box: Box Fill, four Box Lines, the cards
*        Tab Fill, Tab Flash, three Tab Lines
*        Arrows, Arrows Glow       << closed, >> open
*        Points Badge / Badge Number
*        Level Up Key / Key Frame, Key Name
*
*    Closed, all of it stands further right by the width of the box, so only
*    the tab is on the screen. It is always there. Without points tab and
*    menu are grey, and the closed tab shows only the arrows. With points they
*    are gold, with the points' number. The key shows with points, and in grey
*    while the menu is open without any, as it also closes it. It is gone
*    while the key does nothing.
*
*    The lines are drawn one by one, along the outside of tab and box, and
*    none lies on another: they are see-through while the tab is grey, and a
*    corner drawn twice would show.
*
* \history
*    -v1.0 First version.
*    -v1.1 Gold only with points, also while the menu is open.
*    -v1.2 No key while it does nothing.
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    public sealed class UpgradeTab
    {
        const float GoldSeconds = 0.2f;        // from grey to gold and back
        const float PopSeconds = 0.3f, PopSize = 0.75f;   // a new number comes in larger by this
        const float FlashAlpha = 0.75f;
        const float PulseSeconds = 1.4f;       // the light around it, while points wait
        const float PressSeconds = 0.18f, PressSize = 0.14f;   // the key's box gives way when the key is pressed
        const float ArrowsHigher = 3f;         // the arrows of the grey tab stand in its middle
        // The key's box gets wider with the key's name. Names like SPACE fit the tab. Longer ones, like BACKSPACE, could
        // not be read there: their box keeps its right end and reaches out of the tab to the left.
        const int LettersOnTab = 5;
        const float WiderPerLetter = 6f, WidestOnTab = 40f, WiderPerLetterOutside = 8f, WidestKey = 130f;

        static readonly Color Grey = new Color(0.588f, 0.612f, 0.667f, 0.55f), GoldLine = new Color(1f, 0.788f, 0.235f);
        static readonly Color GreyArrows = new Color(0.882f, 0.894f, 0.922f, 0.6f), Gold = new Color(1f, 0.82f, 0.25f);
        static readonly Color NewDisc = new Color(1f, 0.961f, 0.824f);   // the disc in the moment the number changes
        static readonly Color GreyKey = new Color(0.72f, 0.74f, 0.79f, 0.85f);   // the key's box, menu open without points
        static readonly Color DarkText = new Color(0.114f, 0.086f, 0.031f);

        readonly Entity root, badge, key, cards;
        readonly UIRect rootRect, arrowsRect, arrowsGlowRect, badgeRect, numberRect, keyRect, frameRect, keyNameRect;
        readonly UIImage haloTab, haloMenu, flash, arrows, arrowsGlow, disc, keyImage, frameImage;
        readonly UIImage[] lines;
        readonly UIText number, keyName;
        readonly Vector2 openPlace, arrowsSize, arrowsPlace, badgeSize, numberSize, keySize, keyPlace;
        readonly float closedWay, numberFont, keyFont;
        readonly Color keyColour;

        bool shown, cardsShown;
        float gold;                    // 0 = grey, 1 = gold
        float keySeen;                 // 0 = no key on the tab, 1 = there
        int points;
        bool wasOpen;
        float sinceNumber = 10f;       // seconds since the number last went up
        float sincePress = 10f;
        bool keyShown;
        Vector2 keyWide;               // the key's box, as wide as the name in it needs
        bool drawn;                    // grey, closed and at rest: nothing to draw again

        public UpgradeTab(Entity hud)
        {
            root = hud.FindChild("Upgrade Menu");
            if (root == null) Log.Warning("UpgradeTab: the level display needs an 'Upgrade Menu', or there is no pull tab and no cards.");
            badge = Child("Points Badge");
            key = Child("Level Up Key");
            cards = Child("Cards");
            rootRect = Rect(root);
            haloTab = Image("Halo Tab");
            haloMenu = Image("Halo Menu");
            flash = Image("Tab Flash");
            arrows = Image("Arrows");
            arrowsGlow = Image("Arrows Glow");
            arrowsRect = Rect(Child("Arrows"));
            arrowsGlowRect = Rect(Child("Arrows Glow"));
            disc = Image("Points Badge");
            keyImage = Image("Level Up Key");
            frameImage = Image("Key Frame");
            badgeRect = Rect(badge);
            keyRect = Rect(key);
            frameRect = Rect(Child("Key Frame"));
            number = Text("Badge Number");
            numberRect = Rect(Child("Badge Number"));
            keyName = Text("Key Name");
            keyNameRect = Rect(Child("Key Name"));
            string[] names = { "Tab Line Top", "Tab Line Left", "Tab Line Bottom", "Box Line Top", "Box Line Upper", "Box Line Lower", "Box Line Bottom" };
            lines = new UIImage[names.Length];
            for (int i = 0; i < names.Length; i++) lines[i] = Image(names[i]);

            if (rootRect != null) openPlace = rootRect.Position;
            UIRect box = Rect(cards);
            closedWay = box != null ? box.Size.X : 0f;
            if (arrowsRect != null) { arrowsSize = arrowsRect.Size; arrowsPlace = arrowsRect.Position; }
            if (badgeRect != null) badgeSize = badgeRect.Size;
            if (numberRect != null) numberSize = numberRect.Size;
            if (number != null) numberFont = number.MaxFontSize;   // it fits itself to its box, up to this size
            if (keyRect != null) { keySize = keyWide = keyRect.Size; keyPlace = keyRect.Position; }
            if (keyName != null) keyFont = keyName.MaxFontSize;
            if (keyImage != null) keyColour = keyImage.Color;
            if (root != null) root.SetActive(false);   // Show brings it in
        }

        /// <summary>The name of the key that opens the menu.</summary>
        public void SetKey(string name)
        {
            if (keyName != null) keyName.Text = name;
            int more = Math.Max(0, name.Length - 1);
            float wide = name.Length <= LettersOnTab ? Math.Min(WidestOnTab, keySize.X + WiderPerLetter * more)
                                                     : Math.Min(WidestKey, keySize.X + WiderPerLetterOutside * more);
            keyWide = new Vector2(wide, keySize.Y);
            if (keyRect != null) keyRect.Position = new Vector2(keyPlace.X - Math.Max(0f, wide - WidestOnTab) * 0.5f, keyPlace.Y);
            drawn = false;
        }

        public void Show(bool show)
        {
            if (show == shown) return;
            shown = show;
            if (root != null) root.SetActive(show);
            if (!show) return;
            // Switching the whole on brings back every part that was on when it went off. The parts are never switched
            // while it is off: the engine would note them as off without a thing to switch off, and then they come
            // back with the whole and cannot be switched off any more. So what changed meanwhile is done here.
            Switch(badge, points > 0);
            Switch(key, keyShown);
            Switch(cards, cardsShown);
        }

        /// <summary>The box with the cards. Off while the menu is closed: it is past the edge, so there is nothing to draw.</summary>
        public void ShowCards(bool show)
        {
            cardsShown = show;
            if (shown) Switch(cards, show);
        }

        /// <summary>
        /// One frame. waiting: the points to show. open: the player wants the menu. usable: its key works now. slide: how
        /// far out it is, 0 to 1, evenly in time.
        /// </summary>
        public void Refresh(int waiting, bool open, bool usable, float slide, float deltaTime)
        {
            sinceNumber += deltaTime;
            sincePress += deltaTime;
            if (waiting != points)
            {
                if (waiting > points) sinceNumber = 0f;
                points = waiting;
                if (number != null) number.Text = points.ToString();
                Switch(badge, points > 0);
                drawn = false;
            }
            if (open != wasOpen) { wasOpen = open; sincePress = 0f; drawn = false; }

            bool golden = points > 0;
            gold = MechMath.Clamp01(gold + (golden ? deltaTime : -deltaTime) / GoldSeconds);
            keySeen = MechMath.Clamp01(keySeen + (usable && (golden || open) ? deltaTime : -deltaTime) / GoldSeconds);
            bool rests = !golden && !open && gold <= 0f && keySeen <= 0f && slide <= 0f && sinceNumber >= PopSeconds;
            if (rests && drawn) return;
            drawn = rests;
            Draw(open, slide);
        }

        void Draw(bool open, float slide)
        {
            // Out: fast, then slowing down. Back: the same way, so it picks up speed.
            float left = 1f - slide, away = left * left * left, there = 1f - away;
            if (rootRect != null) rootRect.Position = new Vector2(openPlace.X + closedWay * away, openPlace.Y);

            Color line = Color.Lerp(Grey, GoldLine, gold);
            foreach (UIImage image in lines) if (image != null) image.Color = line;

            float gone = MechMath.Clamp01(sinceNumber / PopSeconds);   // 0 = the number has just changed
            if (flash != null) flash.Color = WithAlpha(flash.Color, FlashAlpha * (1f - gone));

            // The light: swells and fades while the menu is closed, bright for a moment after a new point, calm when open.
            float pulse = 0.5f + 0.5f * (float)Math.Cos(sinceNumber / PulseSeconds * 2.0 * Math.PI);
            pulse = MechMath.Lerp(pulse, 0.35f, there);
            float fresh = 1f - MechMath.Clamp01((sinceNumber - 0.1f) / 0.5f);
            float light = gold * MechMath.Lerp(0.45f, 1f, Math.Max(pulse, fresh));
            if (haloTab != null) haloTab.Color = new Color(1f, 1f, 1f, light * away);
            if (haloMenu != null) haloMenu.Color = new Color(1f, 1f, 1f, light * there);

            // The arrows get narrow and come out turned round in the middle of the way.
            Vector2 size = new Vector2(arrowsSize.X * Math.Max(0.06f, Math.Abs(1f - 2f * slide)), arrowsSize.Y);
            Vector2 place = new Vector2(arrowsPlace.X, arrowsPlace.Y - ArrowsHigher * (1f - keySeen));
            Turn(arrowsRect, size, place, slide >= 0.5f);
            Turn(arrowsGlowRect, size, place, slide >= 0.5f);
            if (arrows != null) arrows.Color = Color.Lerp(GreyArrows, Gold, gold);
            if (arrowsGlow != null) arrowsGlow.Color = WithAlpha(arrowsGlow.Color, gold * pulse);

            if (points > 0)
            {
                float still = 1f - gone, larger = 1f + PopSize * still * still * still;
                if (badgeRect != null) badgeRect.Size = badgeSize * larger;
                if (disc != null) disc.Color = Color.Lerp(NewDisc, Gold, gone);
                if (numberRect != null) numberRect.Size = numberSize * larger;
                if (number != null) number.MaxFontSize = numberFont * larger;
            }

            if (keySeen > 0f != keyShown) { keyShown = keySeen > 0f; Switch(key, keyShown); }
            if (!keyShown) return;
            // Filled while the menu is open: the same key closes it.
            float pressed = 1f - PressSize * (float)Math.Sin(MechMath.Clamp01(sincePress / PressSeconds) * Math.PI);
            Vector2 wide = keyWide * pressed;
            if (keyRect != null) keyRect.Size = wide;
            if (frameRect != null) frameRect.Size = wide;
            if (keyNameRect != null) keyNameRect.Size = new Vector2(Math.Max(1f, wide.X - 4f), Math.Max(1f, wide.Y - 2f));
            Color name = open ? DarkText : Color.Lerp(GreyArrows, Gold, gold), fill = open ? Color.Lerp(GreyKey, Gold, gold) : keyColour;
            if (keyName != null) { keyName.MaxFontSize = keyFont * pressed; keyName.Color = WithAlpha(name, name.A * keySeen); }
            if (keyImage != null) keyImage.Color = WithAlpha(fill, fill.A * keySeen);
            if (frameImage != null) frameImage.Color = WithAlpha(line, line.A * keySeen);
        }

        static void Switch(Entity part, bool on) { if (part != null) part.SetActive(on); }

        static void Turn(UIRect rect, Vector2 size, Vector2 place, bool round)
        {
            if (rect == null) return;
            rect.Size = size;
            rect.Position = place;
            rect.Rotation = round ? 180f : 0f;
        }

        static Color WithAlpha(Color colour, float alpha) { return new Color(colour.R, colour.G, colour.B, alpha); }

        Entity Child(string name) { return root != null ? root.FindChild(name) : null; }

        static UIRect Rect(Entity entity) { return entity != null ? entity.GetComponent<UIRect>() : null; }

        UIImage Image(string name) { Entity child = Child(name); return child != null ? child.GetComponent<UIImage>() : null; }

        UIText Text(string name) { Entity child = Child(name); return child != null ? child.GetComponent<UIText>() : null; }
    }
}
