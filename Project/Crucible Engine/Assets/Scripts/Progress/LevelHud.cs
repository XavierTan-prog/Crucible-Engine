/*************************************************************************
* \file:         LevelHud.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          24 December 2026
* \version       1.0
* \brief         The level, the EXP bar and the three level-up cards. On the
*                root of Prefabs/UI/Level HUD, which MechPlayer.Progress.cs
*                puts in the scene.
*
* \details
*    The layout is the prefab's and can be changed in the UI Editor. This
*    script finds the pieces by name and fills them in; a missing one is
*    skipped:
*
*        Level Box / Level Text, Exp Text, Exp Bar Back / Exp Bar Fill
*                  / Points Badge / Badge Ring, Badge Number
*                  / Level Up Key / Key Frame, Key Name
*        Cards / Cards Title, Card 1, Card 2, Card 3
*                                each: Stripe, Key, Card Title, Card Detail
*
*    Cards never open by themselves, a fight is no time to read them. Each
*    level gives a point (PlayerProgress.cs) and the bar goes on filling. The
*    round badge on its left end counts the points, the box on its right
*    names the key; both are gone without points. The player presses the key
*    (levelUpInput, Player/LevelUp, C) and then spends one with 1, 2 or 3.
*    That closes the cards, also with points left: the next card is another
*    press. The same key puts them away without choosing, and the point stays.
*
*    The cards are parked just past the right edge of the screen and slide in
*    and all the way out again; pressing the key on the way turns them round.
*    In a menu they are gone at once, as this canvas would be drawn over it,
*    and slide in again after it. Death closes them.
*
*    The fight goes on meanwhile (Level Rules, Pause On Level Up), so the
*    cards stand at the right edge and not in the middle.
*
* \history
*    -v1.0 First version.
*    -v1.1 The cards open with a key instead of by themselves; a full bar
*          plays the animation of LevelReady.cs.
*    -v1.2 The bar no longer waits for the key: it shows the way to the next
*          level all the time, and the badge on it the points to spend.
*    -v1.3 The cards slide in from past the screen's edge and back out, and
*          the line under them that named the key is gone: the box shows it.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class LevelHud : EntityScript
    {
        // Player/LevelUp, picked in the Inspector of Level HUD.cprefab. The key is changed in the Input Actions window.
        public InputActionReference levelUpInput;

        static readonly KeyCode[] Keys = { KeyCode.Num1, KeyCode.Num2, KeyCode.Num3 };

        // The small movements, in seconds. The big animation is LevelReady's.
        const float BadgePopSeconds = 0.25f, LevelPopSeconds = 0.3f;
        const float CardsSlideSeconds = 0.35f;   // the whole way, in or out
        const float PulseSeconds = 1.1f;       // the key's box
        const float BadgeBounce = 0.28f;       // how much larger the badge gets when the number goes up
        const float WiderPerLetter = 11f, WidestKey = 120f;   // the key's box, for names like SPACE
        const float CardsReadyAt = 0.5f;       // how far in they have to be before one can be picked: nobody has read them earlier
        const float PastTheEdge = 20f;         // between the screen's edge and the parked cards

        static readonly Color ExpColour = new Color(0.25f, 0.7f, 1f);
        static readonly Color ReadyColour = new Color(1f, 0.82f, 0.25f);
        static readonly Color RuneColour = new Color(1f, 0.55f, 0.15f);
        static readonly Color BoostColour = new Color(0.25f, 0.7f, 1f);
        static readonly Color RepairColour = new Color(0.3f, 0.95f, 0.45f);

        sealed class CardPieces
        {
            public Entity Root;
            public UIText Title, Detail;
            public UIImage Stripe;
        }

        Entity box, cardsRoot;
        UIText levelText, expText, badgeNumber, keyText, titleText;
        UIRect barFill;
        UIImage barImage;
        Entity badge, key;
        UIRect badgeRect, ringRect, keyRect, frameRect;
        UIImage keyImage, frameImage;
        Vector2 badgeSize, ringSize, keySize, keyPlace;
        Vector2 keyWide;             // the key's box, as wide as the name in it needs
        UIRect keyNameRect;
        float keyFont;
        Color keyColour;
        UIRect cardsRect;
        Vector2 cardsPlace;          // where they stand when open
        float cardsWay;              // from there to past the edge
        float levelFont, badgeFont;
        InputAction levelUp;
        InputActionMap playerMap;    // the pause menu switches it off (PauseMenu.cs)
        LevelReady ready;            // the big animation, on this entity
        float barWidth;
        readonly CardPieces[] pieces = new CardPieces[PlayerProgress.CardCount];

        bool boxShown = true, cardsShown;
        bool wantsCards;             // the player opened the cards, and has not chosen or put them away
        float cardsIn;               // 0 = parked past the edge, 1 = open
        bool cardsSpent;             // one was chosen: these go all the way out before new ones come in
        int shownLevel = -1, shownExp = -1;
        string keyName = "";
        int knownLevel = -1;         // Level the last time; more now = a level up. -1 = nothing known yet
        int shownPoints;             // the number on the badge; 0 = no badge
        bool badgeNew;               // it was not there before: it pops in instead of bouncing
        float badgeAt = -10f, levelPopAt = -10f;   // when each last changed
        bool settled;                // none of the small movements runs

        public override void OnCreate()
        {
            box = Entity.FindChild("Level Box");
            levelText = Text(box, "Level Text");
            expText = Text(box, "Exp Text");
            FindPoints();
            Entity back = Child(box, "Exp Bar Back"), fill = Child(box, "Exp Bar Fill");
            UIRect backRect = back != null ? back.GetComponent<UIRect>() : null;
            barFill = fill != null ? fill.GetComponent<UIRect>() : null;
            barImage = fill != null ? fill.GetComponent<UIImage>() : null;
            barWidth = backRect != null ? backRect.Size.X : 0f;

            if (levelText != null) levelFont = levelText.FontSize;

            cardsRoot = Entity.FindChild("Cards");
            cardsRect = cardsRoot != null ? cardsRoot.GetComponent<UIRect>() : null;
            if (cardsRect != null)
            {
                cardsPlace = cardsRect.Position;               // from the right edge, so a negative X is the gap to it
                cardsWay = cardsRect.Size.X - cardsPlace.X + PastTheEdge;
            }
            titleText = Text(cardsRoot, "Cards Title");
            for (int i = 0; i < pieces.Length; i++)
            {
                Entity root = Child(cardsRoot, "Card " + (i + 1)), stripe = Child(root, "Stripe");
                pieces[i] = new CardPieces
                {
                    Root = root, Title = Text(root, "Card Title"), Detail = Text(root, "Card Detail"),
                    Stripe = stripe != null ? stripe.GetComponent<UIImage>() : null
                };
            }
            if (box == null || cardsRoot == null) Log.Warning("LevelHud: the prefab needs a 'Level Box' and a 'Cards' under its canvas.");
            if (cardsRoot != null) cardsRoot.SetActive(false);

            if (levelUpInput != null)
            {
                levelUp = levelUpInput.Action;
                playerMap = levelUp.ActionMap;
                if (!playerMap.IsValid) playerMap = null;   // asked once: it makes a list of all maps each time
            }
            else Log.Warning("LevelHud: 'levelUpInput' has no action set on Level HUD.cprefab, so no card can be chosen.");
            ReadKeyName();
        }

        void FindPoints()
        {
            badge = Child(box, "Points Badge");
            key = Child(box, "Level Up Key");
            badgeNumber = Text(badge, "Badge Number");
            keyText = Text(key, "Key Name");
            Entity ring = Child(badge, "Badge Ring"), frame = Child(key, "Key Frame");
            badgeRect = badge != null ? badge.GetComponent<UIRect>() : null;
            ringRect = ring != null ? ring.GetComponent<UIRect>() : null;
            keyRect = key != null ? key.GetComponent<UIRect>() : null;
            frameRect = frame != null ? frame.GetComponent<UIRect>() : null;
            keyImage = key != null ? key.GetComponent<UIImage>() : null;
            frameImage = frame != null ? frame.GetComponent<UIImage>() : null;
            if (badgeRect != null) badgeSize = badgeRect.Size;
            if (ringRect != null) ringSize = ringRect.Size;
            if (keyRect != null) { keySize = keyWide = keyRect.Size; keyPlace = keyRect.Position; }
            if (keyText != null) { keyNameRect = keyText.Entity.GetComponent<UIRect>(); keyFont = keyText.MaxFontSize; }   // fits itself like the badge's number
            if (keyImage != null) keyColour = keyImage.Color;
            if (badgeNumber != null) badgeFont = badgeNumber.MaxFontSize;   // it fits itself to its box, up to this size
            if (badge != null) badge.SetActive(false);
            if (key != null) key.SetActive(false);
        }

        public override void OnUpdate(float deltaTime)
        {
            // This canvas would be drawn over the pause menu, and over the screen after the mech's death, where the
            // key it names does nothing.
            MechPlayer mech = MechPlayer.Active;
            // UI.MenuOpen alone is not enough: the missions' pause menu never sets it, it switches the Player keys off.
            bool paused = UI.MenuOpen || (playerMap != null && !playerMap.Enabled);
            bool visible = !paused && mech != null && !mech.IsDead;
            if (visible != boxShown)
            {
                boxShown = visible;
                if (box != null) box.SetActive(visible);
                if (visible) ReadKeyName();   // it may have been changed in the options
            }
            RefreshCards(mech, visible, deltaTime);
            RefreshAnimation(visible);
            if (visible && ready != null && mech.GameplayInputActive && LevelRules.Current.TestKeys && Input.IsPressed(KeyCode.O)) ready.SwitchEnding(keyName);
            if (visible) { RefreshLevel(); RefreshPoints(); Move(); }
        }

        // A level up: the big words and the burst, once for all the levels that came in this frame.
        void RefreshAnimation(bool visible)
        {
            if (ready == null) ready = Entity.GetComponent<LevelReady>();
            int now = PlayerProgress.Level;
            int gained = knownLevel >= 0 ? now - knownLevel : 0;   // none in the first frame, when a level carried over is no news
            // Not noted while hidden: the fight goes on behind the pause menu, and a level that comes there gets its
            // words after it. A smaller number always is, or starting over would swallow the next level's words.
            if (visible || knownLevel < 0 || now < knownLevel) knownLevel = now;
            if (ready == null) return;
            if (!visible) ready.Stop();
            else if (gained > 0) { ReadKeyName(); ready.Play(gained, keyName, cardsShown); }
            else if (cardsShown) ready.Leave();
        }

        void ReadKeyName()
        {
            keyName = levelUp != null ? levelUp.GetBindingDisplayString("Keyboard&Mouse").ToUpperInvariant() : "";
            if (keyText != null) keyText.Text = keyName;
            // The box grows to the right with a longer name.
            keyWide = new Vector2(Math.Min(WidestKey, keySize.X + WiderPerLetter * Math.Max(0, keyName.Length - 1)), keySize.Y);
            settled = false;   // Move draws it
        }

        // The key's box at a part of its full size, around its own middle.
        void SizeKey(float part)
        {
            Vector2 size = keyWide * part;
            if (keyRect != null)
            {
                keyRect.Size = size;
                keyRect.Position = new Vector2(keyPlace.X + (keyWide.X - size.X) * 0.5f, keyPlace.Y);   // its place is its left end
            }
            if (frameRect != null) frameRect.Size = size;
            if (keyNameRect != null) keyNameRect.Size = new Vector2(Math.Max(1f, size.X - 6f * part), Math.Max(1f, size.Y - 4f * part));
            if (keyText != null) keyText.MaxFontSize = Math.Max(keyText.MinFontSize, keyFont * part);
        }

        void RefreshLevel()
        {
            int level = PlayerProgress.Level, exp = PlayerProgress.Exp;
            if (level == shownLevel && exp == shownExp) return;
            if (shownLevel >= 0 && level > shownLevel) { levelPopAt = Time.ElapsedTime; settled = false; }
            shownLevel = level;
            shownExp = exp;
            bool highest = PlayerProgress.AtHighestLevel;
            int need = LevelRules.Current.ExpToNext(level);
            if (levelText != null) levelText.Text = "LEVEL " + level;
            if (expText != null) expText.Text = highest ? "HIGHEST LEVEL" : exp + " / " + need + " EXP";
            if (barFill != null) barFill.Size = new Vector2(barWidth * (highest ? 1f : MechMath.Clamp01((float)exp / need)), barFill.Size.Y);
        }

        // The badge with the points and the key's box.
        void RefreshPoints()
        {
            int points = PlayerProgress.Points;
            // A new point shows when the big words have come down to the bar. One that is spent goes at once.
            if (points < shownPoints || (points > shownPoints && (ready == null || !ready.WordsUp)))
            {
                if (points > shownPoints) { badgeAt = Time.ElapsedTime; badgeNew = shownPoints == 0; settled = false; }
                shownPoints = points;
                if (badge != null) badge.SetActive(points > 0);
                if (key != null) key.SetActive(points > 0);
                if (badgeNumber != null) badgeNumber.Text = points.ToString();
            }
            if (points == 0) return;
            // Filled with gold while the cards are open: the same key closes them.
            Color gold = Pulsing(ReadyColour);
            if (keyImage != null) keyImage.Color = wantsCards ? ReadyColour : keyColour;
            if (frameImage != null) frameImage.Color = gold;
            if (keyText != null) keyText.Color = wantsCards ? new Color(keyColour.R, keyColour.G, keyColour.B) : gold;
        }

        // The small movements: the badge pops in, or bounces when its number goes up; with a new level its number pops
        // and the bar, which starts again there, is gold for a moment.
        void Move()
        {
            if (settled) return;

            float popped = Since(badgeAt, BadgePopSeconds);
            float larger = 1f + BadgeBounce * (float)Math.Sin(popped * Math.PI);
            if (badgeNew) larger *= Math.Min(1f, popped * 2f);   // from nothing
            if (badgeRect != null) badgeRect.Size = badgeSize * larger;
            if (ringRect != null) ringRect.Size = ringSize * larger;
            if (badgeNumber != null) badgeNumber.MaxFontSize = Math.Max(badgeNumber.MinFontSize, badgeFont * larger);
            SizeKey(badgeNew ? larger : 1f);   // pops in with the badge, and stays calm when only the number goes up
            float level = Since(levelPopAt, LevelPopSeconds);
            if (levelText != null)
            {
                levelText.FontSize = levelFont * (1.3f - 0.3f * level);
                levelText.Color = Color.Lerp(ReadyColour, Color.White, level);
            }
            if (barImage != null) barImage.Color = Color.Lerp(ReadyColour, ExpColour, level);
            settled = popped >= 1f && level >= 1f;   // everything stands where it belongs
        }

        static float Since(float start, float seconds) { return MechMath.Clamp01((Time.ElapsedTime - start) / seconds); }

        static Color Pulsing(Color colour)
        {
            return new Color(colour.R, colour.G, colour.B, 0.85f + 0.15f * (float)Math.Sin(Time.ElapsedTime * 2.0 * Math.PI / PulseSeconds));
        }

        void RefreshCards(MechPlayer mech, bool visible, float deltaTime)
        {
            bool canPress = visible && mech.GameplayInputActive;
            bool chosen = false;
            if (canPress && wantsCards && !cardsSpent && cardsIn >= CardsReadyAt)   // cards that slide out are no longer on offer
                for (int i = 0; i < Keys.Length && !chosen; i++)
                    chosen = Input.IsPressed(Keys[i]) && PlayerProgress.Choose(i, mech);

            // A choice closes them, also with points left, and with the key pressed in the same frame too.
            if (chosen) { wantsCards = false; cardsSpent = true; }
            else if (canPress && levelUp != null && levelUp.WasPressedThisFrame()) wantsCards = !wantsCards;
            if (mech == null || mech.IsDead) wantsCards = false;
            // Without a point, as after everything started over, the key does nothing.
            if (PlayerProgress.Points == 0) { wantsCards = false; cardsSpent = true; }

            SlideCards(mech, visible, canPress && wantsCards && !cardsSpent, deltaTime);
        }

        // Moves them one frame in or out from wherever they are, so turning round halfway needs nothing extra.
        void SlideCards(MechPlayer mech, bool visible, bool open, float deltaTime)
        {
            float before = cardsIn;
            cardsIn = visible ? MechMath.Clamp01(cardsIn + (open ? deltaTime : -deltaTime) / CardsSlideSeconds) : 0f;
            if (cardsIn <= 0f) cardsSpent = false;   // out of sight: new ones may come in
            if (cardsIn == before) return;

            if (cardsRect != null)
            {
                // In: fast, then slowing down. Out: the same way back, so it picks up speed.
                float left = 1f - cardsIn;
                cardsRect.Position = new Vector2(cardsPlace.X + cardsWay * left * left * left, cardsPlace.Y);
            }
            bool show = cardsIn > 0f;
            if (show == cardsShown) return;
            cardsShown = show;
            if (show) FillCards(mech);
            if (cardsRoot != null) cardsRoot.SetActive(show);   // parked: nothing to draw
        }

        void FillCards(MechPlayer mech)
        {
            if (titleText != null) titleText.Text = "LEVEL " + PlayerProgress.CardLevel + ", PICK ONE";
            IList<UpgradeCard> cards = PlayerProgress.CardsFor(mech);
            for (int i = 0; i < pieces.Length; i++) Fill(pieces[i], i < cards.Count ? cards[i] : null);
        }

        static void Fill(CardPieces piece, UpgradeCard card)
        {
            if (piece.Root != null) piece.Root.SetActive(card != null);
            if (card == null) return;
            if (piece.Title != null) piece.Title.Text = card.Title;
            if (piece.Detail != null) piece.Detail.Text = card.Detail;
            if (piece.Stripe != null)
                piece.Stripe.Color = card.Kind == UpgradeKind.Rune ? RuneColour : card.Kind == UpgradeKind.Boost ? BoostColour : RepairColour;
        }

        static Entity Child(Entity parent, string name) { return parent != null ? parent.FindChild(name) : null; }

        static UIText Text(Entity parent, string name)
        {
            Entity child = Child(parent, name);
            return child != null ? child.GetComponent<UIText>() : null;
        }
    }
}
