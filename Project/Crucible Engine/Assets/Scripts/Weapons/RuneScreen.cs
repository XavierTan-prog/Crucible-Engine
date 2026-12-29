/*************************************************************************
* \file:         RuneScreen.cs
* \date          29 December 2026
* \version       2.2
* \brief         The golem screen: the four weapons, the torso's rune slots
*                between them with arrows to what each slot feeds, and the
*                spare runes. Runes are moved here, and the two hands or the
*                two shoulders change places. RuneHud.cs owns it.
*
* \details
*    Another layout needs no code: every place and size is read from
*    Rune HUD.cprefab, so pieces can be moved in the UI Editor.
*
*        Screen / Panel / Title, Torso, Torso Outline, Links, Slots,
*                 Weapon Shoulder L, Weapon Shoulder R, Weapon Arm L,
*                 Weapon Arm R, Swap Shoulders, Swap Hands, Detail,
*                 Spares Title, Spares, Keys, Held
*
*      - a weapon's arrows end at the side of its tile that is nearer to the
*        slot, spread evenly;
*      - Slots is the box the slots' middles are in: a Place of -1 and 1 in
*        the layout asset (RuneLayout.cs) are its edges;
*      - Spares is the row of the spare runes, which move closer together
*        when there are more than fit;
*      - the size of a slot and of a spare is that of Rune Tile.cprefab and
*        Rune Spare.cprefab.
*
*    The direct children of Panel have to be anchored to its top left corner
*    with their pivot there, since their Position is read as that corner.
*    Held is the exception, its Position is its middle.
*    The numbers that are not a rect are fields of RuneHud.
*
*    The arrows (RuneArrows.cs) have the colour of the rune in the slot and
*    move while it works on a weapon. A battery's arrow goes to the slots it
*    powers. It is only there with a battery, or in grey from an empty slot
*    that is for nothing else. While a rune is picked up, only the slot it
*    is over shows its arrows, with what the rune would do from there. All
*    other arrows are faint, and over no slot all of them are. Each slot
*    says in words what the rune would do in it (MechPlayer.SideText).
*
*    The rune slot or weapon that is pointed at shows its links: what feeds
*    it and what it feeds, each to the end (battery, rune, weapon), stay as
*    they are and all else steps back (FindLinks). That is the tile under the
*    mouse, or the chosen one with keys or a pad. A spare rune has no links.
*
*    What can be chosen is counted on: the slots, the spares, the empty
*    place that makes a rune a spare (these are the places of
*    MechPlayer.RuneSlots.cs), and then the four weapons. What is picked up
*    stays where it is until it is put down. So whatever closes the screen
*    meanwhile, nothing can be lost.
*
*    A swap of two sides waits until the golem has finished its attack
*    (MechPlayer.SwapSides.cs); its button says so. Closing the screen
*    cancels it.
*
*    1 and 2 are also keys of the Upgrade menu, which waits outside while the
*    mouse is free (LevelHud.cs), so only one of the two listens to them.
*
*    The mouse is free while this is open, as in the part swap: the golem
*    can walk and dash, but does not attack or turn the camera, and the fight
*    goes on. So the walking keys, the left stick and pad B are the golem's,
*    and tiles are chosen with the mouse, the arrow keys, the D-pad or the
*    right stick.
*
* \history
*    -v1.0 First version.
*    -v1.1 The golem can walk and dash while this is open.
*    -v2.0 Beside the fight instead of over it, with weapons, arrows in the
*          runes' colours and the swap of two sides. Places are the prefab's.
*    -v2.1 What is pointed at shows its links.
*    -v2.2 A rune that is picked up lights only the arrows of the slot it is
*          over.
*
**************************************************************************/
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Crucible.Scripts
{
    public sealed class RuneScreen
    {
        static readonly Color PlainFrame = new Color(0.27f, 0.31f, 0.3f), ChosenFrame = Color.White, HeldFrame = new Color(1f, 0.82f, 0.25f);
        static readonly Color PlainText = Color.White, QuietText = new Color(0.66f, 0.71f, 0.69f), StrongText = new Color(0.45f, 1f, 0.6f);
        const float DimAlpha = 0.35f;                       // a slot where the held rune does nothing, and what steps back
        const float StickPushed = 0.5f, StickBack = 0.3f;   // two numbers, or a stick held near one would flicker

        // A slot or a spare rune.
        sealed class Tile
        {
            public Entity Root;
            public UIRect Rect;
            public UIImage Frame, Icon;
            public UIButton Button;
            public UIText Name, NameBelow, Boost, Idle;
            public Vector2 Centre, Size;      // in the panel
        }

        sealed class Weapon
        {
            public MechSocket Socket;
            public Entity Root, Shade;        // Shade lies over all of the tile while it steps back
            public UIImage Frame, Icon;
            public UIButton Button;
            public UIText Key, Name, Boost;
            public RuneIcons Runes;
            public Vector2 Centre, Size;
            public bool Shown;                // this torso has the place
        }

        sealed class Swap
        {
            public MechSocket Left, Right;
            public KeyCode Number, Pad;
            public string PadName;
            public string Label;              // the prefab's text
            public Entity Root;
            public UIButton Button;
            public UIImage Frame;
            public UIText Text, Key;
            public bool Shown;
        }

        // One arrow before it is drawn.
        sealed class Way
        {
            public int Slot, Weapon, ToSlot;   // Weapon or ToSlot is -1
            public Color Colour;
            public bool Live;
            public bool Linked;                // with what is pointed at
        }

        readonly RuneHud hud;
        readonly Entity screen, slotRoot, spareRoot, spareTitle;
        readonly UIRect panelRect, slotRect, spareRect, heldRect;
        readonly UIImage detailIcon, heldIcon;
        readonly UIText torsoText, detailTitle, detailText, keysText, heldName;
        readonly RuneArrows arrows;
        readonly InputAction toggle;
        readonly InputActionMap playerMap;    // the pause menu switches it off (PauseMenu.cs)
        readonly List<Tile> slots = new List<Tile>(), spares = new List<Tile>();
        readonly Weapon[] weapons;
        readonly Swap[] swaps;
        readonly List<Way> ways = new List<Way>();
        readonly Dictionary<int, Color> links = new Dictionary<int, Color>();   // place and frame colour of what is linked with the tile pointed at, and that tile. Empty = nothing steps back

        bool lockMouse;              // the screen has closed, and the mouse goes back to looking around
        bool warned;
        int slotCount, places;       // the slots, and all places for a rune: slots, spares, one empty place
        int chosen = -1;             // -1 = nothing yet
        int held = -1;               // the place of the rune or weapon that is picked up, or -1
        WeaponEffect heldRune;
        MechWeapon heldWeapon;
        int dragFrom = -1;           // the place the mouse button went down on, picking up what is there
        int waitingSwap = -1;        // which of the swaps waits for the golem to be free
        int swapUnderMouse = -1, swapped = -1;   // swapped: the detail box says so until something else is looked at
        bool byMouse;                // the mouse chose, not keys or a pad
        bool mouseLeft;              // it did, and is no longer over that tile
        bool pad;                    // the last thing used was a gamepad: which keys are named
        bool stickUsed;              // the stick has to come back before it counts again
        int shownRunes, shownLoadout;                      // MechPlayer.RunesVersion and LoadoutVersion
        bool dirty;                  // Mark has something to do even if the next numbers are the same
        bool holdsRune;              // a rune is picked up, not a weapon
        int markedChosen, markedPointed, markedHeld, markedWaiting, markedSwap;
        bool markedPad;

        public bool IsOpen { get; private set; }

        /// <summary>The mouse is free because of this screen: also in the frame after it closed, until Update locks it again.</summary>
        public bool HasMouse { get { return IsOpen || lockMouse; } }

        public RuneScreen(RuneHud owner)
        {
            hud = owner;
            screen = owner.Entity.FindChild("Screen");
            panelRect = RuneHud.Piece<UIRect>(screen, "Panel");
            slotRoot = Child("Slots");
            slotRect = RuneHud.Piece<UIRect>(screen, "Slots");
            spareRoot = Child("Spares");
            spareRect = RuneHud.Piece<UIRect>(screen, "Spares");
            spareTitle = Child("Spares Title");
            torsoText = RuneHud.Piece<UIText>(screen, "Torso");
            detailIcon = RuneHud.Piece<UIImage>(screen, "Detail Icon");
            detailTitle = RuneHud.Piece<UIText>(screen, "Detail Title");
            detailText = RuneHud.Piece<UIText>(screen, "Detail Text");
            keysText = RuneHud.Piece<UIText>(screen, "Keys");
            heldRect = RuneHud.Piece<UIRect>(screen, "Held");
            heldIcon = RuneHud.Piece<UIImage>(screen, "Held Icon");
            heldName = RuneHud.Piece<UIText>(screen, "Held Name");
            arrows = new RuneArrows(Child("Links"), owner.arrowSpeed, owner.batteryArrow);
            weapons = new[]
            {
                FindWeapon(MechSocket.ShoulderL, "Weapon Shoulder L"), FindWeapon(MechSocket.ShoulderR, "Weapon Shoulder R"),
                FindWeapon(MechSocket.ArmL, "Weapon Arm L"), FindWeapon(MechSocket.ArmR, "Weapon Arm R")
            };
            swaps = new[]
            {
                FindSwap(MechSocket.ArmL, MechSocket.ArmR, "Swap Hands", KeyCode.Num1, KeyCode.GamepadRT, "RT"),
                FindSwap(MechSocket.ShoulderL, MechSocket.ShoulderR, "Swap Shoulders", KeyCode.Num2, KeyCode.GamepadRB, "RB")
            };
            if (owner.runeScreenInput == null) { Log.Warning("RuneScreen: 'runeScreenInput' has no action set on Rune HUD.cprefab, so the screen cannot be opened."); return; }
            toggle = owner.runeScreenInput.Action;
            playerMap = toggle.ActionMap;
            if (!playerMap.IsValid) playerMap = null;
        }

        /// <summary>The key or button that opens the screen, as the player has set it, or "" if there is none.</summary>
        public string KeyName(bool gamepad)
        {
            if (toggle == null) return "";
            return toggle.GetBindingDisplayString(gamepad ? "Gamepad" : "Keyboard&Mouse").ToUpperInvariant().Replace("GAMEPAD", "");
        }

        // ---------------------------------------------------------------- open and closed

        /// <summary>Once a frame.</summary>
        public void Update(MechPlayer mech)
        {
            // This canvas would be drawn over the pause menu. That menu gives the mouse back only if it was locked
            // before, so with this screen open it stays free after it, until the lines below lock it.
            if (UI.MenuOpen || (playerMap != null && !playerMap.Enabled))
            {
                if (IsOpen) Close(mech);
                return;
            }
            if (lockMouse) { lockMouse = false; Input.SetMouseLocked(true); }

            bool pressed = toggle != null && toggle.WasPressedThisFrame();
            if (!IsOpen)
            {
                if (pressed && CanOpen(mech)) Open(mech);
                return;
            }
            if (pressed || mech == null || mech.IsDead || Input.IsMouseLocked) { Close(mech); return; }

            // A rune came in, so the tiles changed since the player saw them. What is pressed in this one frame does not count.
            if (IsOld(mech)) Refresh(mech);
            else Choose(mech);
            if (!IsOpen) return;
            if (waitingSwap >= 0 && mech.SwapSides(swaps[waitingSwap].Left, swaps[waitingSwap].Right)) { swapped = waitingSwap; waitingSwap = -1; }
            if (IsOld(mech)) Refresh(mech);   // the choice moved something
            Mark(mech);
            MoveHeld();
            arrows.Move();
        }

        // Asks for the locked mouse as well: a part swap that opened in this very frame has just freed it.
        bool CanOpen(MechPlayer mech)
        {
            return mech != null && !mech.IsDead && mech.GameplayInputActive && Input.IsMouseLocked
                && !LoadingScreen.IsLoading && !MechInputClaims.IsClaimed(toggle) && HasPieces();
        }

        // Asked once: after that, what it found is there.
        bool HasPieces()
        {
            if (slots.Count > 0 && spares.Count > 0) return true;
            if (warned) return false;
            RuneRules rules = RuneRules.Current;
            if (panelRect != null && slotRect != null && spareRect != null && arrows.Works)
            {
                Tile slot = MakeTile(rules.Tile, slotRoot), spare = MakeTile(rules.Spare, spareRoot);
                if (slot != null && spare != null) { slots.Add(slot); spares.Add(spare); return true; }
            }
            warned = true;
            Log.Warning("RuneScreen: Rune HUD.cprefab needs a 'Screen' with 'Panel', 'Links', 'Slots' and 'Spares', and Assets/Data/Rune Rules.asset a Tile, a Spare and a Link, so the golem screen does not open.");
            return false;
        }

        void Open(MechPlayer mech)
        {
            IsOpen = true;
            pad = RuneHud.Pad;
            held = dragFrom = waitingSwap = swapUnderMouse = swapped = -1;
            chosen = pad ? 0 : -1;   // a mouse chooses by itself, a pad needs a place to start from
            byMouse = mouseLeft = false;
            stickUsed = Input.GamepadRightStick.Length > StickBack;   // held since the fight: not a choice
            Refresh(mech);
            Mark(mech);
            MoveHeld();
            screen.SetEnabled<UIRect>(true);
            Input.SetMouseLocked(false);
            mech.PlayRuneScreenSound(true);
        }

        // The mouse is locked a frame later (Update). Locked at once, a key that closes this screen and is
        // also set for an ability would do both in this same frame.
        void Close(MechPlayer mech)
        {
            IsOpen = false;
            held = dragFrom = waitingSwap = -1;
            lockMouse = true;
            screen.SetEnabled<UIRect>(false);
            if (mech != null) mech.PlayRuneScreenSound(false);
        }

        // ---------------------------------------------------------------- choosing

        // Mouse, keys and gamepad all work at any time, the last one used counts.
        void Choose(MechPlayer mech)
        {
            for (int i = 0; i < swaps.Length; i++)
            {
                Swap swap = swaps[i];
                if (!swap.Shown) continue;
                bool number = Input.IsPressed(swap.Number), button = Input.IsPressed(swap.Pad);
                if (number || button) pad = button;
                if (!number && !button && (swap.Button == null || !swap.Button.WasClicked)) continue;
                waitingSwap = waitingSwap == i ? -1 : i;   // again: not after all
                held = -1;
                return;
            }

            UseMouse(mech);

            Vector2 way = Direction();
            if (way.Length > 0f) { Look(Next(way)); byMouse = mouseLeft = false; }

            bool enter = Input.IsPressed(KeyCode.Enter) || Input.IsPressed(KeyCode.KPEnter);
            if (enter || Input.IsPressed(KeyCode.GamepadA))
            {
                pad = !enter;
                if (held < 0) Take(mech, chosen); else Place(mech, chosen);
            }

            // Not pad B, it is the dash. A pad puts a rune back with A on its own place, and closes with the screen's button.
            if (!Input.IsPressed(KeyCode.Backspace) && !Input.IsPressed(KeyCode.MouseRight)) return;
            pad = false;
            if (held >= 0) held = -1; else Close(mech);
        }

        void Look(int place)
        {
            if (place != chosen) swapped = -1;
            chosen = place;
        }

        // One click picks something up and the next one puts it down. Letting go on another tile than the one it was
        // picked up from puts it down as well, so dragging works too.
        void UseMouse(MechPlayer mech)
        {
            int over = TileUnderMouse();
            swapUnderMouse = -1;
            for (int i = 0; i < swaps.Length; i++)
                if (swaps[i].Shown && IsOver(swaps[i].Button)) swapUnderMouse = i;
            // Only when it moves, or lying over a tile it would win from the keys every frame.
            if (over >= 0 && Input.MouseDelta.Length > 0f) { Look(over); pad = false; byMouse = true; }
            if (over >= 0 && Input.IsPressed(KeyCode.MouseLeft)) { Look(over); byMouse = true; }
            // The choice stays when the mouse leaves the tile, so its text can still be read. Only its links are gone.
            mouseLeft = byMouse && over != chosen;

            if (Input.IsPressed(KeyCode.MouseLeft))
            {
                pad = false;
                if (held >= 0) { Place(mech, over); dragFrom = -1; }
                else { Take(mech, over); dragFrom = held; }
            }
            else if (Input.IsReleased(KeyCode.MouseLeft))
            {
                if (held >= 0 && held == dragFrom && over != dragFrom) Place(mech, over);
                dragFrom = -1;
            }
        }

        static bool IsOver(UIButton button)
        {
            return button != null && (button.State == UIState.Hovered || button.State == UIState.Pressed);
        }

        int TileUnderMouse()
        {
            for (int i = 0; i < places + weapons.Length; i++)
                if (IsThere(i) && IsOver(i < places ? TileOf(i).Button : weapons[i - places].Button)) return i;
            return -1;
        }

        // The tiles of the runes come first, then the weapons.
        Tile TileOf(int place) { return place < slotCount ? slots[place] : spares[place - slotCount]; }

        bool IsThere(int place) { return place < places ? place < slotCount || slotCount > 0 : weapons[place - places].Shown; }

        Vector2 CentreOf(int place) { return place < places ? TileOf(place).Centre : weapons[place - places].Centre; }

        // An empty place gives nothing to hold. -1 = beside all tiles.
        void Take(MechPlayer mech, int place)
        {
            held = -1;
            heldRune = null;
            heldWeapon = null;
            if (place < 0) return;
            if (place < places) heldRune = mech.RuneAt(place);
            else heldWeapon = mech.WeaponIn(weapons[place - places].Socket);
            if (heldRune == null && heldWeapon == null) return;
            held = place;
            waitingSwap = -1;
        }

        // On its own place, beside all tiles (-1) or where it does not fit it just stays where it was.
        void Place(MechPlayer mech, int place)
        {
            if (heldRune != null)
            {
                if (place >= 0 && place < places) mech.MoveRune(held, place);
            }
            else if (place >= places)
            {
                int swap = SwapBetween(held - places, place - places);
                if (swap >= 0) waitingSwap = swap;
            }
            held = -1;
        }

        // The swap that these two weapon tiles stand for, or -1: a hand does not fit a shoulder.
        int SwapBetween(int a, int b)
        {
            MechSocket one = weapons[a].Socket, other = weapons[b].Socket;
            for (int i = 0; i < swaps.Length; i++)
                if (swaps[i].Shown && ((swaps[i].Left == one && swaps[i].Right == other) || (swaps[i].Left == other && swaps[i].Right == one))) return i;
            return -1;
        }

        // The direction that was just pressed, y down, or zero.
        Vector2 Direction()
        {
            Vector2 stick = Input.GamepadRightStick;
            bool pushed = !stickUsed && stick.Length > StickPushed;
            if (stick.Length > StickPushed) stickUsed = true;
            else if (stick.Length < StickBack) stickUsed = false;

            var way = new Vector2(Step(KeyCode.Left, KeyCode.Right), Step(KeyCode.Up, KeyCode.Down));
            if (way.Length > 0f) { pad = false; return way; }

            way = new Vector2(Step(KeyCode.GamepadDpadLeft, KeyCode.GamepadDpadRight), Step(KeyCode.GamepadDpadUp, KeyCode.GamepadDpadDown));
            if (way.Length <= 0f && pushed)
                way = Math.Abs(stick.X) > Math.Abs(stick.Y) ? new Vector2(Math.Sign(stick.X), 0f) : new Vector2(0f, -Math.Sign(stick.Y));
            if (way.Length > 0f) pad = true;
            return way;
        }

        static float Step(KeyCode less, KeyCode more)
        {
            return (Input.IsPressed(more) ? 1f : 0f) - (Input.IsPressed(less) ? 1f : 0f);
        }

        // The nearest tile that way, so any layout works. The distance to the side counts double, or a tile that is
        // hardly further that way but far off to the side would win. With nothing chosen yet, the first tile there is.
        int Next(Vector2 way)
        {
            int best = chosen;
            float least = float.MaxValue;
            for (int i = 0; i < places + weapons.Length; i++)
            {
                if (!IsThere(i)) continue;
                if (chosen < 0) return i;
                Vector2 to = CentreOf(i) - CentreOf(chosen);
                float ahead = Vector2.Dot(to, way), aside = Math.Abs(to.X * way.Y - to.Y * way.X);
                if (i == chosen || ahead < 1f || ahead + 2f * aside >= least) continue;
                least = ahead + 2f * aside;
                best = i;
            }
            return best;
        }

        // ---------------------------------------------------------------- the tiles

        bool IsOld(MechPlayer mech) { return mech.RunesVersion != shownRunes || mech.LoadoutVersion != shownLoadout; }

        void Refresh(MechPlayer mech)
        {
            RuneLayout layout = mech.Runes;   // first: it empties the slots if the layout is another one. null = this torso has none
            shownRunes = mech.RunesVersion;
            shownLoadout = mech.LoadoutVersion;
            int spareCount = mech.SpareRunes.Count, before = places;
            slotCount = mech.RuneSlotCount;
            places = slotCount + spareCount + 1;
            // The weapons are counted on after the spares, so their numbers move with those.
            if (chosen >= before && before > 0) chosen += places - before;
            else chosen = Math.Min(chosen, places - 1);
            if (held >= before && before > 0)
            {
                if (dragFrom == held) dragFrom += places - before;
                held += places - before;
            }
            // Not there any more. A weapon stays in hand when only a rune came in.
            if (held >= 0 && !(heldRune != null ? ReferenceEquals(mech.RuneAt(held), heldRune)
                                                : held >= places && ReferenceEquals(mech.WeaponIn(weapons[held - places].Socket), heldWeapon))) held = -1;

            PartData torso = mech.EquippedPart(MechSocket.Torso);
            SetText(torsoText, torso != null ? torso.Name : "", QuietText);
            Vector2 corner = slotRect.Position, half = slotRect.Size * 0.5f;
            for (int i = 0; i < slotCount; i++)
            {
                Tile tile = TileAt(slots, RuneRules.Current.Tile, slotRoot, i);
                Vector2 place = layout.Slots[i].Place;
                Put(tile, new Vector2(half.X * (1f + place.X), half.Y * (1f + place.Y)), corner, tile.Size);
            }
            for (int i = slotCount; i < slots.Count; i++) slots[i].Root.SetEnabled<UIRect>(false);

            // They get narrower when there are more than fit.
            float width = spares[0].Size.X, step = Math.Min(width + hud.spareGap, (spareRect.Size.X + hud.spareGap) / (spareCount + 1));
            int shown = slotCount > 0 ? spareCount + 1 : 0;   // without slots there are no runes at all
            for (int i = 0; i < shown; i++)
            {
                Tile tile = TileAt(spares, RuneRules.Current.Spare, spareRoot, i);
                Put(tile, new Vector2(step * i + (step - hud.spareGap) * 0.5f, tile.Size.Y * 0.5f), spareRect.Position, new Vector2(step - hud.spareGap, tile.Size.Y));
            }
            for (int i = shown; i < spares.Count; i++) spares[i].Root.SetEnabled<UIRect>(false);
            if (spareTitle != null) spareTitle.SetEnabled<UIRect>(shown > 0);

            foreach (Weapon weapon in weapons) FillWeapon(mech, weapon);
            foreach (Swap swap in swaps)
            {
                swap.Shown = swap.Root != null && mech.CanSwapSides(swap.Left, swap.Right);
                if (swap.Root != null) swap.Root.SetEnabled<UIRect>(swap.Shown);
            }
            if (waitingSwap >= 0 && !swaps[waitingSwap].Shown) waitingSwap = -1;
            if (chosen >= 0 && !IsThere(chosen)) chosen = -1;
            dirty = true;
        }

        void FillWeapon(MechPlayer mech, Weapon tile)
        {
            tile.Shown = tile.Root != null && mech.HasSocket(tile.Socket);
            if (tile.Root != null) tile.Root.SetEnabled<UIRect>(tile.Shown);
            if (!tile.Shown) return;
            MechWeapon weapon = mech.WeaponIn(tile.Socket);
            SetText(tile.Name, weapon != null ? weapon.Name : "No weapon", weapon != null ? PlainText : QuietText);
            Texture picture = weapon != null ? weapon.Def.Icon : null;
            if (tile.Icon != null)
            {
                tile.Icon.Entity.SetEnabled<UIRect>(picture != null);   // without a picture it would be a white box
                if (picture != null) tile.Icon.Texture = picture;
            }
            var runes = new List<WeaponEffect>();
            float power = 1f;
            if (weapon != null)
                foreach (FittedRune fitted in mech.RunesAt(tile.Socket)) { runes.Add(fitted.Rune); power = Math.Max(power, fitted.Power); }
            tile.Runes.Show(runes);
            SetText(tile.Boost, Percent(power), StrongText);
        }

        // "+50%" for a rune that a battery powers, nothing for a plain one.
        static string Percent(float power)
        {
            return power > 1f ? "+" + ((power - 1f) * 100f).ToString("0.#", CultureInfo.InvariantCulture) + "%" : "";
        }

        // ---------------------------------------------------------------- what changes with the choice

        // The frames, the words at the slots, the arrows, the detail box and the keys.
        void Mark(MechPlayer mech)
        {
            holdsRune = held >= 0 && heldRune != null;
            // A held rune has links only over a slot, a held weapon none.
            int pointed = mouseLeft || (held >= 0 && (!holdsRune || chosen >= slotCount)) ? -1 : chosen;
            if (!dirty && markedChosen == chosen && markedPointed == pointed && markedHeld == held && markedPad == pad && markedWaiting == waitingSwap && markedSwap == swapUnderMouse * 10 + swapped) return;
            dirty = false;
            markedChosen = chosen;
            markedPointed = pointed;
            markedHeld = held;
            markedPad = pad;
            markedWaiting = waitingSwap;
            markedSwap = swapUnderMouse * 10 + swapped;

            WeaponEffect rune = holdsRune ? heldRune : null;
            FindWays(mech);
            FindLinks(pointed);
            for (int i = 0; i < slotCount; i++) MarkSlot(mech, i, rune);
            for (int i = slotCount; i < places && slotCount > 0; i++)
            {
                Tile tile = TileOf(i);
                ShowRune(tile, mech.RuneAt(i), i == held || StepsBack(i) ? DimAlpha : 1f);
                WeaponEffect there = mech.RuneAt(i);
                SetText(tile.Name, there != null ? there.Name : "Empty", Faded(there != null ? PlainText : QuietText, StepsBack(i)));
                tile.Frame.Color = Faded(FrameOf(i, false, PlainFrame), StepsBack(i));
            }
            for (int i = 0; i < weapons.Length; i++)
            {
                if (!weapons[i].Shown) continue;
                bool fits = held >= places && SwapBetween(held - places, i) >= 0;
                if (weapons[i].Frame != null) weapons[i].Frame.Color = FrameOf(places + i, fits, StrongText);
                if (weapons[i].Shade != null) weapons[i].Shade.SetEnabled<UIRect>(StepsBack(places + i));
                SetText(weapons[i].Key, KeyOf(mech, weapons[i].Socket), PlainText);
            }
            for (int i = 0; i < swaps.Length; i++)
            {
                Swap swap = swaps[i];
                if (!swap.Shown) continue;
                SetText(swap.Text, waitingSwap == i ? "Waiting" : swap.Label, waitingSwap == i ? HeldFrame : PlainText);
                SetText(swap.Key, pad ? swap.PadName : i == 0 ? "1" : "2", PlainText);
                if (swap.Frame != null) swap.Frame.Color = waitingSwap == i ? HeldFrame : swapUnderMouse == i ? ChosenFrame : PlainFrame;
            }
            ShowArrows();
            Explain(mech);
            string key = KeyName(pad), close = key.Length > 0 ? key + ": close" : "";
            SetText(keysText, pad ? "D-pad: choose    A: pick up, put down    " + close : "Drag, or click twice: move    Right click: put back    " + close, QuietText);
        }

        Color FrameOf(int place, bool useful, Color bright)
        {
            Color link;
            if (place != held && place != chosen && links.TryGetValue(place, out link)) return link;
            return place == held ? HeldFrame : place == chosen ? ChosenFrame : useful ? bright : PlainFrame;
        }

        // While a rune is held only the weapons do: every slot and spare is a place it can go to.
        bool StepsBack(int place) { return links.Count > 0 && !links.ContainsKey(place) && (!holdsRune || place >= places); }

        static Color Faded(Color colour, bool faded) { return faded ? new Color(colour.R, colour.G, colour.B, colour.A * DimAlpha) : colour; }

        // While a rune is held, the slot says what that rune would do in it, in its colour only where it is now. A grey
        // ring means that it works there.
        void MarkSlot(MechPlayer mech, int slot, WeaponEffect rune)
        {
            Tile tile = slots[slot];
            WeaponEffect there = mech.RuneAt(slot);
            bool works = rune != null && mech.RuneWorks(slot, rune), useless = rune != null && !works;
            RuneSlot data = mech.Runes.Slots[slot];
            string words = rune != null ? mech.SideText(slot, rune) : data.Name;
            Color colour = rune == null ? PlainText : works && slot == markedPointed ? RuneRules.Current.LookOf(rune).Colour : QuietText;
            bool back = StepsBack(slot);
            // Away from the middle, where the arrows between two slots are.
            bool below = data.Place.Y > 0f && tile.NameBelow != null;
            SetText(tile.Name, below ? "" : words, Faded(colour, back));
            SetText(tile.NameBelow, below ? words : "", Faded(colour, back));
            // Across the middle, where the circle is wide enough for it, so the rune under it is faint.
            bool idle = rune == null && there != null && !mech.RuneWorks(slot, there);
            ShowRune(tile, there, slot == held || useless || back || idle ? DimAlpha : 1f);
            SetText(tile.Idle, idle ? "No effect" : "", Faded(PlainText, back));
            SetText(tile.Boost, !idle && there != null && !(there is BatteryRune) ? Percent(mech.RunePower(slot)) : "", Faded(StrongText, back));
            tile.Frame.Color = Faded(FrameOf(slot, works, colour), back || (useless && slot != chosen && slot != held));
        }

        static void ShowRune(Tile tile, WeaponEffect rune, float alpha)
        {
            if (tile.Icon == null) return;
            tile.Icon.Entity.SetEnabled<UIRect>(rune != null);
            if (rune != null) RuneIcons.Paint(tile.Icon, rune, alpha);
        }

        // ---------------------------------------------------------------- the arrows

        // The rune in this slot, as the arrows show it: a held one is in the slot it is over and no longer in its own.
        WeaponEffect ShownIn(MechPlayer mech, int slot)
        {
            if (holdsRune && slot == markedPointed) return heldRune;
            return holdsRune && slot == held ? null : mech.RuneAt(slot);
        }

        void FindWays(MechPlayer mech)
        {
            ways.Clear();
            for (int i = 0; i < slotCount; i++)
            {
                WeaponEffect rune = ShownIn(mech, i);
                RuneSlot slot = mech.Runes.Slots[i];
                Color colour = rune != null ? RuneRules.Current.LookOf(rune).Colour : Color.White;
                // An empty slot that reaches no weapon is there for a battery only.
                if (rune is BatteryRune || (rune == null && (slot.Sockets == null || slot.Sockets.Length == 0)))
                {
                    for (int other = 0; other < slotCount; other++)
                    {
                        if (other == i || !slot.Powers(other)) continue;
                        WeaponEffect powered = ShownIn(mech, other);
                        ways.Add(new Way { Slot = i, Weapon = -1, ToSlot = other, Colour = colour, Live = rune != null && powered != null && !(powered is BatteryRune) });
                    }
                    continue;
                }
                for (int w = 0; w < weapons.Length; w++)
                    if (weapons[w].Shown && slot.Reaches(weapons[w].Socket))
                        ways.Add(new Way { Slot = i, Weapon = w, ToSlot = -1, Colour = colour, Live = rune != null && mech.WeaponIn(weapons[w].Socket) != null });
            }
        }

        // What the tile at this place gets something from and what it gives something to. -1 = no tile.
        void FindLinks(int place)
        {
            links.Clear();
            if (place < 0 || (place >= slotCount && place < places)) return;
            Follow(place, true, false);
            Follow(place, false, false);
            if (links.Count > 0) links[place] = ChosenFrame;
        }

        // onwards: the way the arrows point, else against it. The grey arrows of the tile itself count too, they show
        // what an empty slot would feed. Further on only what works now.
        void Follow(int place, bool onwards, bool liveOnly)
        {
            foreach (Way way in ways)
            {
                int end = way.Weapon >= 0 ? places + way.Weapon : way.ToSlot;
                if ((onwards ? way.Slot : end) != place || way.Linked || (liveOnly && !way.Live)) continue;   // Linked: two batteries can point at each other
                way.Linked = true;
                int next = onwards ? end : way.Slot;
                links[next] = way.Live ? way.Colour : QuietText;
                Follow(next, onwards, true);
            }
        }

        void ShowArrows()
        {
            arrows.Begin();
            // The linked ones last, so they are drawn over the others.
            bool some = links.Count > 0 || holdsRune;
            if (some) AddArrows(false, true);
            AddArrows(true, some);
            arrows.End();
        }

        // some: only the linked arrows are bright. Otherwise all are plain ones and count as wanted.
        void AddArrows(bool linked, bool some)
        {
            foreach (Way way in ways)
            {
                if (some && way.Linked != linked) continue;
                Tile from = slots[way.Slot];
                bool battery = way.ToSlot >= 0;
                Vector2 to = battery ? slots[way.ToSlot].Centre : EndAt(way);
                Vector2 along = (to - from.Centre).Normalized;
                if (battery) to -= along * (slots[way.ToSlot].Size.X * 0.5f + hud.arrowGap);
                arrows.Add(from.Centre + along * (from.Size.X * 0.5f + hud.arrowGap), to, way.Colour, way.Live, battery || way.Linked, linked ? 1f : DimAlpha);
            }
        }

        // Where an arrow meets a weapon: on the side of the tile that faces the slot. Several on the same side share it
        // evenly, in the order of their slots, so they do not cross.
        Vector2 EndAt(Way way)
        {
            Weapon tile = weapons[way.Weapon];
            Vector2 from = slots[way.Slot].Centre, half = tile.Size * 0.5f;
            bool beside = IsBeside(tile, from);
            float mine = beside ? from.Y : from.X;
            int before = 0, all = 0;
            foreach (Way other in ways)
            {
                if (other.Weapon != way.Weapon) continue;
                Vector2 start = slots[other.Slot].Centre;
                if (IsBeside(tile, start) != beside) continue;
                all++;
                float theirs = beside ? start.Y : start.X;
                if (theirs < mine || (theirs == mine && other.Slot < way.Slot)) before++;
            }
            float share = 2f * (before + 1) / (all + 1) - 1f;   // -1 to 1 along the side
            if (beside) return tile.Centre + new Vector2((half.X + hud.arrowGap) * Math.Sign(from.X - tile.Centre.X), half.Y * share);
            return tile.Centre + new Vector2(half.X * share, (half.Y + hud.arrowGap) * Math.Sign(from.Y - tile.Centre.Y));
        }

        static bool IsBeside(Weapon tile, Vector2 slot) { return Math.Abs(slot.X - tile.Centre.X) > tile.Size.X * 0.5f; }

        // ---------------------------------------------------------------- the texts

        void Explain(MechPlayer mech)
        {
            int swap = waitingSwap >= 0 ? waitingSwap : swapUnderMouse >= 0 && swapUnderMouse != swapped ? swapUnderMouse : -1;
            if (held >= places && chosen >= places && swap < 0) swap = SwapBetween(held - places, chosen - places);
            if (swap >= 0)
            {
                Say(null, swaps[swap].Label, SwapResult(mech, swaps[swap]) + (waitingSwap >= 0 ? "\nWaits until the attack is over." : ""));
                return;
            }
            if (swapped >= 0)
            {
                Swap done = swaps[swapped];
                Say(null, "Swapped", Worn(mech, done.Left) + "\n" + Worn(mech, done.Right));
                return;
            }
            if (held >= places) { Say(null, heldWeapon.Name, "Put it on the other side to swap the two."); return; }
            if (held < 0 && chosen >= places)
            {
                MechWeapon weapon = mech.WeaponIn(weapons[chosen - places].Socket);
                Say(null, weapon != null ? weapon.Name : "No weapon", Worn(mech, weapons[chosen - places].Socket));
                return;
            }

            WeaponEffect there = chosen < places ? mech.RuneAt(chosen) : null, rune = held >= 0 ? heldRune : there;
            if (rune == null)
            {
                if (slotCount == 0) Say(null, "No rune slots", "This torso has none. Weapons can still change sides.");
                else Say(null, "Arrows show what a rune feeds", "Point at a slot or a weapon to see only its arrows. Move a rune to another slot to feed other weapons.");
                return;
            }
            bool inSlot = chosen >= 0 && chosen < slotCount;
            bool works = inSlot && mech.RuneWorks(chosen, rune);
            string title = rune.Name + (inSlot ? ": " + mech.SideText(chosen, rune) : chosen >= slotCount && chosen < places ? ": spare" : "");
            IList<MechWeapon> fed = works && !(rune is BatteryRune) ? mech.WeaponsFed(chosen) : new List<MechWeapon>();
            string words = rune.Explain(works ? mech.RunePower(chosen) : 1f, fed);
            if (chosen >= slotCount && chosen < places) words += " A spare rune has no effect.";
            if (held >= 0 && held != chosen && there != null) words += " Changes places with " + there.Name + ".";
            Say(rune, title, words);
        }

        // "CRYSTAL SWORD goes to Right Click: Overcharge", a line for each of the two.
        string SwapResult(MechPlayer mech, Swap swap)
        {
            string left = Moves(mech, swap.Left, swap.Right), right = Moves(mech, swap.Right, swap.Left);
            return left + (left.Length > 0 && right.Length > 0 ? "\n" : "") + right;
        }

        string Moves(MechPlayer mech, MechSocket from, MechSocket to)
        {
            MechWeapon weapon = mech.WeaponIn(from);
            return weapon != null ? weapon.Name + " goes to " + KeyOf(mech, to) + ": " + mech.RunesText(to) : "";
        }

        string Worn(MechPlayer mech, MechSocket socket)
        {
            MechWeapon weapon = mech.WeaponIn(socket);
            return KeyOf(mech, socket) + ": " + (weapon != null ? weapon.Name + ", " + mech.RunesText(socket) : "no weapon");
        }

        void Say(WeaponEffect rune, string title, string words)
        {
            if (detailIcon != null)
            {
                detailIcon.Entity.SetEnabled<UIRect>(rune != null);
                if (rune != null) RuneIcons.Paint(detailIcon, rune);
            }
            SetText(detailTitle, title, rune != null ? RuneRules.Current.LookOf(rune).Colour : PlainText);
            SetText(detailText, words, PlainText);
        }

        // The input that fires this place, as it is bound now, in words that fit a tile.
        static string KeyOf(MechPlayer mech, MechSocket socket)
        {
            switch (socket)
            {
                case MechSocket.ShoulderL: return Words(PartSwapWindow.KeyLabel(mech.shoulderLeftInput, "Q"));
                case MechSocket.ShoulderR: return Words(PartSwapWindow.KeyLabel(mech.shoulderRightInput, "E"));
                case MechSocket.ArmL: return Words(PartSwapWindow.KeyLabel(mech.fireLeftInput, "MouseLeft"));
                default: return Words(PartSwapWindow.KeyLabel(mech.fireRightInput, "MouseRight"));
            }
        }

        static string Words(string key)
        {
            if (key == null) return "No key";
            return key.Replace("MouseLeft", "Left Click").Replace("MouseRight", "Right Click").Replace("Gamepad", "");
        }

        // ---------------------------------------------------------------- what is picked up

        // At the mouse, or beside the chosen tile when that is chosen with keys or a pad.
        void MoveHeld()
        {
            if (heldRect == null) return;
            heldRect.Entity.SetEnabled<UIRect>(held >= 0);
            if (held < 0) return;
            Texture picture = heldWeapon != null ? heldWeapon.Def.Icon : null;
            if (heldIcon != null)
            {
                heldIcon.Entity.SetEnabled<UIRect>(heldWeapon == null || picture != null);
                if (heldWeapon == null) RuneIcons.Paint(heldIcon, heldRune);
                else if (picture != null) { heldIcon.Texture = picture; heldIcon.Color = Color.White; }
            }
            SetText(heldName, heldWeapon != null && picture == null ? heldWeapon.Name : "", PlainText);

            Vector2 at = CentreOf(chosen >= 0 ? chosen : held), mouse;
            if (!pad && MouseInPanel(out mouse)) at = mouse;
            heldRect.Position = at + hud.heldOffset;
        }

        // The mouse is measured in the window, and in the Editor the game is only a part of that. The camera knows which
        // part: a point on the ray through the mouse is on the game's screen where the mouse is.
        bool MouseInPanel(out Vector2 place)
        {
            place = Vector2.Zero;
            Camera camera = Camera.Main;
            Ray ray;
            Vector2 at;
            if (camera == null || !camera.ScreenPointToRay(Input.MousePosition, out ray) || !camera.WorldToScreenPoint(ray.GetPoint(10f), out at)) return false;
            place = at * (1f / RuneFlight.Scale) - panelRect.Position;
            return true;
        }

        // ---------------------------------------------------------------- the pieces

        static Tile TileAt(List<Tile> list, Prefab prefab, Entity parent, int index)
        {
            while (list.Count <= index) list.Add(MakeTile(prefab, parent));
            return list[index];
        }

        // centre: in the box the tile is in, whose corner is there in the panel.
        static void Put(Tile tile, Vector2 centre, Vector2 corner, Vector2 size)
        {
            tile.Centre = corner + centre;
            tile.Rect.Position = centre;
            tile.Rect.Size = size;
            tile.Root.SetEnabled<UIRect>(true);
        }

        // null if the prefab is missing or lacks what every tile needs. HasPieces asks once, after that they are there.
        static Tile MakeTile(Prefab prefab, Entity parent)
        {
            Entity root = prefab != null && parent != null ? prefab.Instantiate(parent) : null;
            if (root == null) return null;
            var tile = new Tile
            {
                Root = root, Rect = root.GetComponent<UIRect>(), Frame = root.GetComponent<UIImage>(), Button = root.GetComponent<UIButton>(),
                Icon = RuneHud.Piece<UIImage>(root, "Tile Icon"), Name = RuneHud.Piece<UIText>(root, "Tile Name"),
                NameBelow = RuneHud.Piece<UIText>(root, "Tile Name Below"), Boost = RuneHud.Piece<UIText>(root, "Tile Boost"),
                Idle = RuneHud.Piece<UIText>(root, "Tile Idle")
            };
            if (tile.Rect == null || tile.Frame == null || tile.Button == null) return null;
            tile.Size = tile.Rect.Size;
            return tile;
        }

        // A weapon the prefab does not have is never shown.
        Weapon FindWeapon(MechSocket socket, string name)
        {
            Entity root = Child(name);
            var weapon = new Weapon { Socket = socket, Root = root };
            UIRect rect = root != null ? root.GetComponent<UIRect>() : null;
            if (rect == null) { weapon.Root = null; return weapon; }
            weapon.Size = rect.Size;
            weapon.Centre = rect.Position + rect.Size * 0.5f;
            weapon.Frame = root.GetComponent<UIImage>();
            weapon.Button = root.GetComponent<UIButton>();
            weapon.Icon = RuneHud.Piece<UIImage>(root, "Weapon Icon");
            weapon.Key = RuneHud.Piece<UIText>(root, "Weapon Key");
            weapon.Name = RuneHud.Piece<UIText>(root, "Weapon Name");
            weapon.Boost = RuneHud.Piece<UIText>(root, "Weapon Boost");
            weapon.Runes = new RuneIcons(root.FindChild("Weapon Runes"), hud.iconGap);
            weapon.Shade = root.FindChild("Weapon Shade");
            return weapon;
        }

        Swap FindSwap(MechSocket left, MechSocket right, string name, KeyCode number, KeyCode button, string buttonName)
        {
            Entity root = Child(name);
            UIText text = RuneHud.Piece<UIText>(root, "Swap Text");
            return new Swap
            {
                Left = left, Right = right, Number = number, Pad = button, PadName = buttonName, Root = root,
                Button = root != null ? root.GetComponent<UIButton>() : null, Frame = root != null ? root.GetComponent<UIImage>() : null,
                Text = text, Key = RuneHud.Piece<UIText>(root, "Swap Key"), Label = text != null ? text.Text : name
            };
        }

        static void SetText(UIText text, string words, Color colour)
        {
            if (text == null) return;
            text.Text = words;
            text.Color = colour;
        }

        Entity Child(string name) { return screen != null ? screen.FindChild(name) : null; }
    }
}
