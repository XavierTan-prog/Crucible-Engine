/*************************************************************************
* \file:         LevelHud.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          24 December 2026
* \version       1.0
* \brief         The level, the EXP bar and the Upgrade menu with its three
*                cards. On the root of Prefabs/UI/Level HUD, which
*                MechPlayer.Progress.cs puts in the scene.
*
* \details
*    The layout is the prefab's and can be changed in the UI Editor. This
*    script finds the pieces by name and fills them in; a missing one is
*    skipped:
*
*        Level Box / Level Text, Exp Text, Exp Bar Back / Exp Bar Fill
*                  / Passive Text: the worn passives, one lit up while its
*                                  special moment lasts
*        Upgrade Menu / Cards / Cards Title, Card 1, Card 2, Card 3
*                                each: Stripe, Key, Card Title, Card Detail,
*                                Overlay, Purchased
*                     / No Cards: the line before the first choice
*                     / the pull tab and the box: UpgradeTab.cs
*
*    Cards never open by themselves, a fight is no time to read them. Each
*    level gives a point (PlayerProgress.cs) and the bar goes on filling. The
*    pull tab at the right edge counts the points and names the key. The
*    player presses it (levelUpInput, Player/LevelUp, C) and then spends a
*    point with the key on a card (Player/UpgradeCard1 to 3: 1, 2, 3). That
*    closes the menu, also with points left: the next card is another press.
*    The same key puts it away without choosing, and the point stays. On a
*    pad the D-pad's left, up and right pick the three cards while the menu
*    is open, and do nothing else then (CardsTakePress).
*
*    Without points the same key shows the cards of the last choice, to look
*    at: no numbers, the taken one lit up and marked PURCHASED, the others
*    dark. Before the first choice there is one line of text. A level that
*    comes while this is open changes it to the new cards when the orb lands.
*
*    The menu slides out and all the way back; pressing the key on the way
*    turns it round. In another menu all of this is gone at once, as this
*    canvas would be drawn over it, and the cards slide out again after it.
*    Death closes them.
*
*    A passive chosen with every slot full turns the three cards into the
*    worn passives, to pick the one that goes. There the menu's key goes back
*    to the cards instead of closing.
*
*    A new point shows on the tab when the orb brings it (LevelReady.cs), but
*    it is there from the start: the key works while the words are still up,
*    and shows the new cards. Tab and menu turn gold when the orb lands.
*
*    The fight goes on meanwhile (Level Rules, Pause On Level Up), so the
*    menu stands at the right edge and not in the middle.
*
* \history
*    -v1.0 First version.
*    -v1.1 The cards open with a key instead of by themselves; a full bar
*          plays the animation of LevelReady.cs.
*    -v1.2 The bar no longer waits for the key: it shows the way to the next
*          level all the time, and the badge on it the points to spend.
*    -v1.3 The cards slide in from past the screen's edge and back out, and
*          the line under them that named the key is gone: the box shows it.
*    -v1.4 The points and the key moved from the EXP bar to the pull tab, and
*          the cards stand in one box that slides out with it.
*    -v1.5 Unique passives: their cards, which one to replace, and their names
*          over the EXP bar.
*    -v1.6 The menu also opens without points and shows the last choice.
*    -v1.7 The cards are picked with actions, so their keys can be changed.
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

        // Player/UpgradeCard1 to 3 (1, 2, 3), by their ids in Game.inputactions, which a rename keeps.
        static readonly ulong[] CardActionIds = { 0xc16b0e942fd8735aUL, 0xe82f47a1c09b5d36UL, 0x93d0b57e264fa1c8UL };

        // The small movements, in seconds. The big animation is LevelReady's.
        const float LevelPopSeconds = 0.3f;
        const float CardsSlideSeconds = 0.35f;   // the whole way, in or out
        const float CardsReadyAt = 0.5f;       // how far in they have to be before one can be picked: nobody has read them earlier

        static readonly Color ExpColour = new Color(0.25f, 0.7f, 1f);
        static readonly Color ReadyColour = new Color(1f, 0.82f, 0.25f);
        static readonly Color BoostColour = new Color(0.25f, 0.7f, 1f);
        static readonly Color PassiveColour = new Color(1f, 0.3f, 0.35f);
        static readonly Color RepairColour = new Color(0.3f, 0.95f, 0.45f);
        static readonly Color TakenOverlay = new Color(1f, 0.82f, 0.25f, 0.16f);        // over the last choice's cards
        static readonly Color NotTakenOverlay = new Color(0.03f, 0.035f, 0.05f, 0.65f);

        sealed class CardPieces
        {
            public Entity Root, Purchased;
            public UIText Title, Detail, Key;
            public UIImage Stripe, Overlay;
        }

        Entity box, cardsRoot, noCards;
        UIText levelText, expText, titleText, passiveText;
        UIRect barFill;
        UIImage barImage;
        UpgradeTab tab;
        float levelFont;
        InputAction levelUp;
        readonly InputAction[] pickCard = new InputAction[PlayerProgress.CardCount];   // the key of each card
        float cardKeyFont;
        InputActionMap playerMap;    // the pause menu switches it off (PauseMenu.cs)
        LevelReady ready;            // the big animation, on this entity
        float barWidth;
        readonly CardPieces[] pieces = new CardPieces[PlayerProgress.CardCount];

        bool boxShown = true, cardsShown;
        bool wantsCards;             // the player opened the cards, and has not chosen or put them away
        float cardsIn;               // 0 = past the edge, 1 = open
        bool cardsSpent;             // one was chosen: these go all the way out before new ones come in
        int shownLevel = -1, shownExp = -1;
        int shownWorn = -1, shownActive;    // PlayerProgress.WornVersion, and a bit for each lit name
        UpgradeCard shownReplacing;
        bool shownToPick;                   // the cards in the menu are on offer, not the last choice
        string keyName = "";
        bool namedForPad;                   // the keys shown now are the pad's
        static int openFrame = -10;         // the last frame with the cards open

        // Left to right, as the cards stand.
        static readonly KeyCode[] PadCardKeys = { KeyCode.GamepadDpadLeft, KeyCode.GamepadDpadUp, KeyCode.GamepadDpadRight };
        static readonly string[] PadCardNames = { "Left", "Up", "Right" };

        /// <summary>The cards are open and this D-pad press is theirs, not the part's or the ability's on that button.</summary>
        public static bool CardsTakePress
        {
            get
            {
                if (Math.Abs(Time.FrameCount - openFrame) > 1) return false;   // this script may update before or after the caller
                foreach (KeyCode key in PadCardKeys) if (Input.IsDown(key)) return true;
                return false;
            }
        }
        int knownLevel = -1;         // Level the last time; more now = a level up. -1 = nothing known yet
        float levelPopAt = -10f;     // when the level last changed
        bool settled;                // its small movement is over

        public override void OnCreate()
        {
            box = Entity.FindChild("Level Box");
            levelText = Text(box, "Level Text");
            expText = Text(box, "Exp Text");
            passiveText = Text(box, "Passive Text");
            tab = new UpgradeTab(Entity);
            Entity back = Child(box, "Exp Bar Back"), fill = Child(box, "Exp Bar Fill");
            UIRect backRect = back != null ? back.GetComponent<UIRect>() : null;
            barFill = fill != null ? fill.GetComponent<UIRect>() : null;
            barImage = fill != null ? fill.GetComponent<UIImage>() : null;
            barWidth = backRect != null ? backRect.Size.X : 0f;

            if (levelText != null) levelFont = levelText.FontSize;

            cardsRoot = Entity.FindChild("Cards");
            titleText = Text(cardsRoot, "Cards Title");
            noCards = Child(cardsRoot, "No Cards");
            for (int i = 0; i < pieces.Length; i++)
            {
                Entity root = Child(cardsRoot, "Card " + (i + 1)), stripe = Child(root, "Stripe"), overlay = Child(root, "Overlay");
                pieces[i] = new CardPieces
                {
                    Root = root, Title = Text(root, "Card Title"), Detail = Text(root, "Card Detail"), Key = Text(root, "Key"),
                    Stripe = stripe != null ? stripe.GetComponent<UIImage>() : null,
                    Overlay = overlay != null ? overlay.GetComponent<UIImage>() : null, Purchased = Child(root, "Purchased")
                };
            }
            if (box == null || cardsRoot == null) Log.Warning("LevelHud: the prefab needs a 'Level Box' and an 'Upgrade Menu' with 'Cards'.");

            if (levelUpInput != null)
            {
                levelUp = levelUpInput.Action;
                playerMap = levelUp.ActionMap;
                if (!playerMap.IsValid) playerMap = null;   // asked once: it makes a list of all maps each time
            }
            else Log.Warning("LevelHud: 'levelUpInput' has no action set on Level HUD.cprefab, so no card can be chosen.");
            for (int i = 0; i < pickCard.Length; i++) pickCard[i] = InputActions.FindActionById(CardActionIds[i]);
            if (pieces[0].Key != null) cardKeyFont = pieces[0].Key.FontSize;
            ReadKeyName();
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
            tab.Show(visible);
            if (visible && MenuPad.InUse != namedForPad)
            {
                ReadKeyName();
                if (cardsShown && !cardsSpent) FillCards(mech);   // the keys on the cards
            }
            if (visible && wantsCards) openFrame = Time.FrameCount;
            RefreshAnimation(visible);   // before the cards, so a level of this frame is already on its way for them
            RefreshCards(mech, visible, deltaTime);
            if (ready != null) ready.Spent = PlayerProgress.Points == 0;   // its point can be spent before the orb is there
            if (!visible) return;
            RefreshLevel();
            RefreshPassives();
            Move();
            tab.Refresh(PointsOnTab, wantsCards, cardsIn, deltaTime);
        }

        // Points that are still on their way to the tab do not show on it yet.
        int PointsOnTab { get { return Math.Max(0, PlayerProgress.Points - (ready != null ? ready.OnTheWay : 0)); } }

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
            else if (gained > 0) { ReadKeyName(); ready.Play(gained, keyName); }
            else if (wantsCards) ready.Leave();
        }

        void ReadKeyName()
        {
            namedForPad = MenuPad.InUse;
            keyName = levelUp != null ? KeyNames.Full(PartSwapWindow.KeyLabel(levelUp, null)).ToUpperInvariant() : "";
            tab.SetKey(keyName);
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

        void RefreshPassives()
        {
            if (passiveText == null) return;
            IList<WornPassive> worn = PlayerProgress.Worn;
            int active = 0;
            for (int i = 0; i < worn.Count; i++) if (worn[i].Active) active |= 1 << i;
            if (shownWorn == PlayerProgress.WornVersion && shownActive == active) return;
            shownWorn = PlayerProgress.WornVersion;
            shownActive = active;
            string text = "";
            for (int i = 0; i < worn.Count; i++)
            {
                string name = worn[i].Passive.Name.ToUpperInvariant();
                text += (i > 0 ? "   " : "") + (worn[i].Active ? "<color=#FFD23C>" + name + "</color>" : name);
            }
            passiveText.Text = text;
        }

        // With a new level its number pops, and the bar, which starts again there, is gold for a moment.
        void Move()
        {
            if (settled) return;
            float level = MechMath.Clamp01((Time.ElapsedTime - levelPopAt) / LevelPopSeconds);
            if (levelText != null)
            {
                levelText.FontSize = levelFont * (1.3f - 0.3f * level);
                levelText.Color = Color.Lerp(ReadyColour, Color.White, level);
            }
            if (barImage != null) barImage.Color = Color.Lerp(ReadyColour, ExpColour, level);
            settled = level >= 1f;
        }

        void RefreshCards(MechPlayer mech, bool visible, float deltaTime)
        {
            bool canPress = visible && mech.GameplayInputActive;
            bool chosen = false;
            // Cards that slide out are no longer on offer, and those of the last choice never are.
            if (canPress && wantsCards && !cardsSpent && shownToPick && cardsIn >= CardsReadyAt)
                for (int i = 0; i < pickCard.Length && !chosen; i++)
                    chosen = (pickCard[i].WasPressedThisFrame() || Input.IsPressed(PadCardKeys[i])) && PlayerProgress.Choose(i, mech);

            // A choice closes them, also with points left, and with the key pressed in the same frame too.
            if (chosen) { wantsCards = false; cardsSpent = true; }
            else if (canPress && levelUp != null && levelUp.WasPressedThisFrame())
            {
                if (wantsCards && PlayerProgress.Replacing != null) PlayerProgress.StopReplacing();
                else wantsCards = !wantsCards;
            }
            if (mech == null || mech.IsDead) wantsCards = false;
            if (!wantsCards) PlayerProgress.StopReplacing();
            else if (visible && cardsShown && !cardsSpent)   // cards on their way out stay as they are
            {
                // The step between the cards and the worn passives, either way, or a point comes in while the last choice
                // is on the screen: not before the orb has landed. Cards on offer stay until there is no point at all.
                bool toPick = (shownToPick ? PlayerProgress.Points : PointsOnTab) > 0;
                if (PlayerProgress.Replacing != shownReplacing || toPick != shownToPick) FillCards(mech);
            }

            SlideCards(mech, visible, canPress && wantsCards && !cardsSpent, deltaTime);
        }

        // Moves them one frame in or out from wherever they are, so turning round halfway needs nothing extra. The tab
        // draws the way (UpgradeTab.cs).
        void SlideCards(MechPlayer mech, bool visible, bool open, float deltaTime)
        {
            float before = cardsIn;
            cardsIn = visible ? MechMath.Clamp01(cardsIn + (open ? deltaTime : -deltaTime) / CardsSlideSeconds) : 0f;
            if (cardsIn <= 0f) cardsSpent = false;   // out of sight: new ones may come in
            if (cardsIn == before) return;

            bool show = cardsIn > 0f;
            if (show == cardsShown) return;
            cardsShown = show;
            tab.ShowCards(show);
            if (show) FillCards(mech);   // after it, or a card place that stays empty would be switched on with the rest
        }

        void FillCards(MechPlayer mech)
        {
            shownReplacing = PlayerProgress.Replacing;
            shownToPick = PlayerProgress.Points > 0;
            IList<UpgradeCard> cards = shownToPick ? PlayerProgress.CardsFor(mech) : PlayerProgress.LastCards;
            if (titleText != null)
                titleText.Text = !shownToPick ? (cards.Count > 0 ? "LEVEL " + PlayerProgress.LastLevel + " UPGRADE" : "NO UPGRADE YET")
                               : shownReplacing == null ? "LEVEL " + PlayerProgress.CardLevel + ", PICK ONE"
                               : "REPLACE ONE" + (keyName.Length > 0 && keyName.Length <= 5 ? "  (" + keyName + ": BACK)" : "");
            if (noCards != null) noCards.SetActive(cards.Count == 0);
            for (int i = 0; i < pieces.Length; i++)
            {
                Fill(pieces[i], i < cards.Count ? cards[i] : null);
                if (i < cards.Count) Mark(pieces[i], shownToPick ? CardKey(i) : "", i == PlayerProgress.LastTaken);
            }
        }

        // The key that picks this card, short, as its place is only as wide as one big letter.
        string CardKey(int card)
        {
            string key = MenuPad.InUse ? PadCardNames[card] : MechHud.ShortKey(PartSwapWindow.KeyLabel(pickCard[card], null), false);
            UIText text = pieces[card].Key;
            int letters = MenuPad.InUse ? 5 : key.Length;   // Left, Up and Right in one size
            if (text != null) text.FontSize = Math.Min(cardKeyFont, Math.Max(12f, cardKeyFont * 2f / letters));
            return key;
        }

        // key: the one that picks this card, or "" on a card of the last choice, which shows whether it was the taken one.
        static void Mark(CardPieces piece, string key, bool taken)
        {
            bool last = key.Length == 0;
            if (piece.Key != null) piece.Key.Text = key;
            if (piece.Overlay != null)
            {
                piece.Overlay.Entity.SetActive(last);
                piece.Overlay.Color = taken ? TakenOverlay : NotTakenOverlay;
            }
            if (piece.Purchased != null) piece.Purchased.SetActive(last && taken);
        }

        static void Fill(CardPieces piece, UpgradeCard card)
        {
            if (piece.Root != null) piece.Root.SetActive(card != null);
            if (card == null) return;
            if (piece.Title != null) piece.Title.Text = card.Title;
            if (piece.Detail != null) piece.Detail.Text = card.Detail;
            if (piece.Stripe != null)
                piece.Stripe.Color = card.Kind == UpgradeKind.Boost ? BoostColour
                                   : card.Kind == UpgradeKind.Passive ? PassiveColour : RepairColour;
        }

        static Entity Child(Entity parent, string name) { return parent != null ? parent.FindChild(name) : null; }

        static UIText Text(Entity parent, string name)
        {
            Entity child = Child(parent, name);
            return child != null ? child.GetComponent<UIText>() : null;
        }
    }
}
