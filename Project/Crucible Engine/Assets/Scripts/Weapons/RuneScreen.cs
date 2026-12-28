/*************************************************************************
* \file:         RuneScreen.cs
* \date          27 December 2026
* \version       1.1
* \brief         The rune slot screen: the torso's slots, what each is linked
*                to, and the spare runes. Runes are moved here with the mouse,
*                the keys or a gamepad. RuneHud.cs owns it.
*
* \details
*    The fixed pieces are Rune HUD.cprefab's:
*
*        Screen / Dim, Panel
*        Panel  / Title, Torso, Links, Weapons, Spares Title, Tiles,
*                 Detail, Keys
*
*    Torsos have different slots, and the number of runes is open, so the
*    tiles (Rune Tile.cprefab) and the lines (Rune Link.cprefab) are made
*    here when they are needed and then kept. A slot's place comes from the
*    layout asset (RuneLayout.cs), the rest from the numbers below. Links,
*    Weapons and Tiles are empty and in this order in the prefab, so that the
*    lines are drawn under all tiles.
*
*    Blue lines go from a slot to the weapons that get its rune, orange ones
*    from a slot to the slots its power-up rune works on. A line is bright
*    while a rune uses it.
*
*    The places are counted as in MechPlayer.RuneSlots.cs: the slots, the
*    spares, and last the empty place that makes a rune a spare. A rune that
*    is picked up stays where it is until it is put down. So whatever closes
*    the screen meanwhile, no rune can be lost.
*
*    The mouse is free while this is open, as in the part swap: the mech
*    can walk and dash, but does not attack or turn the camera, and the fight
*    goes on. So the walking keys, the left stick and pad B are the mech's,
*    and tiles are chosen with the mouse, the arrow keys, the D-pad or the
*    right stick.
*
* \history
*    -v1.0 First version.
*    -v1.1 The mech can walk and dash while this is open.
*
**************************************************************************/
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Crucible.Scripts
{
    public sealed class RuneScreen
    {
        // Where the tiles are: their middles, in pixels from the panel's top left corner, y down. The panel is 1200 x 800.
        static readonly Vector2 WeaponSize = new Vector2(250f, 120f), SlotSize = new Vector2(170f, 150f);
        const float LeftWeapons = 165f, RightWeapons = 1035f, ShoulderRow = 170f, ArmRow = 390f;
        const float SlotsX = 600f, SlotsY = 285f, SlotStepX = 175f, SlotStepY = 100f;   // the steps are for a Place of 1
        const float SparesLeft = 55f, SparesWidth = 1090f, SparesY = 577f;
        const float SpareWidth = 170f, SpareHeight = 110f, SpareGap = 14f;   // six fit, more make them narrower

        const float WeaponLine = 5f, PowerLine = 8f;
        static readonly Color WeaponLink = new Color(0.35f, 0.7f, 1f), PowerLink = new Color(1f, 0.6f, 0.2f);
        const float UnusedWeaponLink = 0.3f, UnusedPowerLink = 0.35f;        // alpha

        static readonly Color PlainFrame = new Color(0.25f, 0.28f, 0.36f), ChosenFrame = Color.White, HeldFrame = new Color(1f, 0.82f, 0.25f);
        static readonly Color EmptyText = new Color(0.6f, 0.62f, 0.68f);

        const float StickPushed = 0.5f, StickBack = 0.3f;   // two numbers, or a stick held near one would flicker

        sealed class Tile
        {
            public Entity Root;
            public UIRect Rect;
            public UIImage Frame;
            public UIButton Button;
            public UIText Place, Rune, Detail;
            public Vector2 Centre;
        }

        sealed class Line
        {
            public Entity Root;
            public UIRect Rect;
            public UIImage Image;
        }

        readonly Entity screen, tileRoot, weaponRoot, linkRoot;
        readonly UIText torsoText, detailText, keysText;
        readonly InputAction toggle;
        readonly InputActionMap playerMap;    // the pause menu switches it off (PauseMenu.cs)
        readonly List<Tile> tiles = new List<Tile>(), weapons = new List<Tile>();
        readonly List<Line> lines = new List<Line>();

        bool lockMouse;              // the screen has closed, and the mouse goes back to looking around
        bool warned;
        int places;                  // how many of the tiles are in use
        int chosen;
        int held = -1;               // the place of the rune that is picked up, or -1
        WeaponEffect heldRune;
        int dragFrom = -1;           // the place the mouse button went down on, picking up its rune
        bool pad;                    // the last thing used was a gamepad: which keys the bottom line names
        bool stickUsed;              // the stick has to come back before it counts again
        int shownRunes, shownLoadout;                      // MechPlayer.RunesVersion and LoadoutVersion
        bool marked;                 // the frames and the texts at the bottom are up to date for the next three
        int markedChosen, markedHeld;
        bool markedPad;

        public bool IsOpen { get; private set; }

        /// <summary>The mouse is free because of this screen: also in the frame after it closed, until Update locks it again.</summary>
        public bool HasMouse { get { return IsOpen || lockMouse; } }

        public RuneScreen(Entity hud, InputActionReference input)
        {
            screen = hud.FindChild("Screen");
            tileRoot = Child("Tiles");
            weaponRoot = Child("Weapons");
            linkRoot = Child("Links");
            torsoText = Text(screen, "Torso");
            detailText = Text(screen, "Detail");
            keysText = Text(screen, "Keys");
            if (input == null) { Log.Warning("RuneScreen: 'runeScreenInput' has no action set on Rune HUD.cprefab, so the screen cannot be opened."); return; }
            toggle = input.Action;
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
            if (pressed || mech == null || mech.IsDead || mech.RuneSlotCount == 0 || Input.IsMouseLocked) { Close(mech); return; }

            // A rune came in, so the tiles changed since the player saw them. What is pressed in this one frame does not count.
            if (IsOld(mech)) Refresh(mech);
            else Choose(mech);
            if (!IsOpen) return;
            if (IsOld(mech)) Refresh(mech);   // the choice moved a rune
            Mark(mech);
        }

        // Asks for the locked mouse as well: a part swap that opened in this very frame has just freed it.
        bool CanOpen(MechPlayer mech)
        {
            return mech != null && !mech.IsDead && mech.GameplayInputActive && Input.IsMouseLocked && mech.RuneSlotCount > 0
                && !LoadingScreen.IsLoading && !MechInputClaims.IsClaimed(toggle) && HasPieces();
        }

        // Makes the first tile and line, which shows whether the prefabs are what they should be.
        bool HasPieces()
        {
            if (tiles.Count > 0 && lines.Count > 0) return true;
            if (!warned && screen != null && tileRoot != null && weaponRoot != null && linkRoot != null)
            {
                Tile tile = MakeTile(tileRoot);
                Line line = MakeLine();
                if (tile != null && line != null) { tiles.Add(tile); lines.Add(line); return true; }
            }
            if (!warned) Log.Warning("RuneScreen: Rune HUD.cprefab needs a 'Screen' with 'Links', 'Weapons' and 'Tiles', and Assets/Data/Rune Rules.asset a Tile and a Link, so the slot screen does not open.");
            warned = true;
            return false;
        }

        void Open(MechPlayer mech)
        {
            IsOpen = true;
            held = dragFrom = -1;
            chosen = 0;
            pad = InputActions.CurrentControlScheme == "Gamepad";
            stickUsed = Input.GamepadRightStick.Length > StickBack;   // held since the fight: not a choice
            Refresh(mech);
            Mark(mech);
            screen.SetEnabled<UIRect>(true);
            Input.SetMouseLocked(false);
            mech.PlayRuneScreenSound(true);
        }

        // The mouse is locked a frame later (Update). Locked at once, a key that closes this screen and is
        // also set for an ability would do both in this same frame.
        void Close(MechPlayer mech)
        {
            IsOpen = false;
            held = dragFrom = -1;
            lockMouse = true;
            screen.SetEnabled<UIRect>(false);
            if (mech != null) mech.PlayRuneScreenSound(false);
        }

        // ---------------------------------------------------------------- choosing

        // Mouse, keys and gamepad all work at any time, the last one used counts.
        void Choose(MechPlayer mech)
        {
            UseMouse(mech);

            Vector2 way = Way();
            if (way.Length > 0f) chosen = Next(way);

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

        // One click picks a rune up and the next one puts it down. Letting go on another tile than the one it was picked
        // up from puts it down as well, so dragging works too.
        void UseMouse(MechPlayer mech)
        {
            int over = TileUnderMouse();
            // Only when it moves, or lying over a tile it would win from the keys every frame.
            if (over >= 0 && Input.MouseDelta.Length > 0f) { chosen = over; pad = false; }

            if (Input.IsPressed(KeyCode.MouseLeft))
            {
                pad = false;
                if (over >= 0) chosen = over;
                if (held >= 0) { Place(mech, over); dragFrom = -1; }
                else { Take(mech, over); dragFrom = held; }
            }
            else if (Input.IsReleased(KeyCode.MouseLeft))
            {
                if (held >= 0 && held == dragFrom && over != dragFrom) Place(mech, over);
                dragFrom = -1;
            }
        }

        int TileUnderMouse()
        {
            for (int i = 0; i < places; i++)
            {
                UIState state = tiles[i].Button.State;
                if (state == UIState.Hovered || state == UIState.Pressed) return i;
            }
            return -1;
        }

        // An empty place gives nothing to hold.
        void Take(MechPlayer mech, int place)
        {
            heldRune = mech.RuneAt(place);
            held = heldRune != null ? place : -1;
        }

        // On its own place or beside all tiles (-1) the rune just stays where it was.
        void Place(MechPlayer mech, int place)
        {
            if (place >= 0) mech.MoveRune(held, place);
            held = -1;
        }

        // The direction that was just pressed, y down, or zero.
        Vector2 Way()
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

        // The nearest tile that way, so any arrangement of slots works. The distance to the side counts double, or a tile
        // that is hardly further that way but far off to the side would win.
        int Next(Vector2 way)
        {
            int best = chosen;
            float least = float.MaxValue;
            for (int i = 0; i < places; i++)
            {
                Vector2 to = tiles[i].Centre - tiles[chosen].Centre;
                float ahead = Vector2.Dot(to, way), aside = Math.Abs(to.X * way.Y - to.Y * way.X);
                if (i == chosen || ahead < 1f || ahead + 2f * aside >= least) continue;
                least = ahead + 2f * aside;
                best = i;
            }
            return best;
        }

        // ---------------------------------------------------------------- what it shows

        bool IsOld(MechPlayer mech) { return mech.RunesVersion != shownRunes || mech.LoadoutVersion != shownLoadout; }

        void Refresh(MechPlayer mech)
        {
            RuneLayout layout = mech.Runes;   // first: it empties the slots if the layout is another one
            shownRunes = mech.RunesVersion;
            shownLoadout = mech.LoadoutVersion;
            int slots = mech.RuneSlotCount, spares = mech.SpareRunes.Count;
            places = slots + spares + 1;
            chosen = Math.Min(chosen, places - 1);
            if (held >= 0 && !ReferenceEquals(mech.RuneAt(held), heldRune)) held = -1;   // it is not there any more
            marked = false;

            SetText(torsoText, layout.Torso.Name, Color.White);
            for (int i = 0; i < slots; i++)
            {
                Tile tile = TileAt(tiles, tileRoot, i);
                Vector2 place = layout.Slots[i].Place;
                Put(tile, new Vector2(SlotsX + SlotStepX * place.X, SlotsY + SlotStepY * place.Y), SlotSize);
                WeaponEffect rune = mech.RuneAt(i);
                SetText(tile.Place, layout.Slots[i].Name.ToUpperInvariant(), Color.White);
                FillRune(tile, rune, rune == null ? "" : mech.RuneWorks(i, rune) ? Strength(rune, mech.RunePower(i)) : "no effect here");
            }

            float step = Math.Min(SpareWidth + SpareGap, (SparesWidth + SpareGap) / (spares + 1)), width = step - SpareGap;
            for (int i = 0; i <= spares; i++)
            {
                Tile tile = TileAt(tiles, tileRoot, slots + i);
                Put(tile, new Vector2(SparesLeft + step * i + width * 0.5f, SparesY), new Vector2(width, SpareHeight));
                SetText(tile.Place, "", Color.White);
                FillRune(tile, mech.RuneAt(slots + i), "");
            }
            for (int i = places; i < tiles.Count; i++) tiles[i].Root.SetEnabled<UIRect>(false);

            ShowWeapons(mech);
            ShowLinks(mech, layout, slots);
        }

        static void FillRune(Tile tile, WeaponEffect rune, string detail)
        {
            Color colour = rune != null ? RuneRules.Current.LookOf(rune).Colour : EmptyText;
            SetText(tile.Rune, rune != null ? rune.Name.ToUpperInvariant() : "empty", colour);
            SetText(tile.Detail, detail, Color.White);
        }

        // "+50%" for a battery, "x1.5" for a rune that is powered up, and nothing for a plain one.
        static string Strength(WeaponEffect rune, float power)
        {
            var battery = rune as BatteryRune;
            if (battery != null) return "+" + battery.PowerPercent.ToString("0.##", CultureInfo.InvariantCulture) + "%";
            return power != 1f ? "x" + power.ToString("0.##", CultureInfo.InvariantCulture) : "";
        }

        // To look at only, so these tiles cannot be pressed.
        void ShowWeapons(MechPlayer mech)
        {
            for (int i = 0; i < MechLoadout.WeaponSockets.Length; i++)
            {
                MechSocket socket = MechLoadout.WeaponSockets[i];
                Tile tile = TileAt(weapons, weaponRoot, i);
                if (!mech.HasSocket(socket)) { tile.Root.SetEnabled<UIRect>(false); continue; }
                tile.Button.Interactable = false;
                Put(tile, WeaponPlace(socket), WeaponSize);
                MechWeapon weapon = mech.WeaponIn(socket);
                SetText(tile.Place, MechPlayer.SocketText(socket).ToUpperInvariant(), Color.White);
                SetText(tile.Rune, weapon != null ? weapon.Name : "no weapon", weapon != null ? Color.White : EmptyText);
                SetText(tile.Detail, mech.RunesText(socket), Color.White);
            }
        }

        static Vector2 WeaponPlace(MechSocket socket)
        {
            bool left = socket == MechSocket.ShoulderL || socket == MechSocket.ArmL, shoulder = socket == MechSocket.ShoulderL || socket == MechSocket.ShoulderR;
            return new Vector2(left ? LeftWeapons : RightWeapons, shoulder ? ShoulderRow : ArmRow);
        }

        // From middle to middle, the tiles cover the ends. The links between slots come last, over the others.
        void ShowLinks(MechPlayer mech, RuneLayout layout, int slots)
        {
            int used = 0;
            for (int i = 0; i < slots; i++)
                foreach (MechSocket socket in MechLoadout.WeaponSockets)
                    if (layout.Slots[i].Reaches(socket) && mech.HasSocket(socket))
                        Draw(used++, tiles[i].Centre, WeaponPlace(socket), WeaponLine, WeaponLink, IsWeaponRune(mech.RuneAt(i)) ? 1f : UnusedWeaponLink);
            for (int i = 0; i < slots; i++)
                for (int other = 0; other < slots; other++)
                    if (other != i && layout.Slots[i].Powers(other))
                        Draw(used++, tiles[i].Centre, tiles[other].Centre, PowerLine, PowerLink,
                             mech.RuneAt(i) is BatteryRune && IsWeaponRune(mech.RuneAt(other)) ? 1f : UnusedPowerLink);
            for (int i = used; i < lines.Count; i++) lines[i].Root.SetEnabled<UIRect>(false);
        }

        static bool IsWeaponRune(WeaponEffect rune) { return rune != null && !(rune is BatteryRune); }

        // A thin picture as long as the way, turned round its middle. Rotation is counter-clockwise and y is down, so minus.
        void Draw(int index, Vector2 from, Vector2 to, float thick, Color colour, float alpha)
        {
            while (lines.Count <= index) lines.Add(MakeLine());
            Line line = lines[index];
            Vector2 way = to - from;
            line.Rect.Position = (from + to) * 0.5f;
            line.Rect.Size = new Vector2(way.Length, thick);
            line.Rect.Rotation = (float)(-Math.Atan2(way.Y, way.X) * 180.0 / Math.PI);
            line.Image.Color = new Color(colour.R, colour.G, colour.B, alpha);
            line.Root.SetEnabled<UIRect>(true);
        }

        // The frames, the text about the chosen place and the line with the keys.
        void Mark(MechPlayer mech)
        {
            if (marked && markedChosen == chosen && markedHeld == held && markedPad == pad) return;
            marked = true;
            markedChosen = chosen;
            markedHeld = held;
            markedPad = pad;
            for (int i = 0; i < places; i++) tiles[i].Frame.Color = i == held ? HeldFrame : i == chosen ? ChosenFrame : PlainFrame;
            SetText(detailText, Explain(mech), Color.White);
            string key = KeyName(pad), close = key.Length > 0 ? "     " + key + ": close" : "";
            SetText(keysText, pad ? "D-pad, right stick: choose     A: pick up, put down" + close
                                  : "Mouse, arrow keys: choose     Enter, click: pick up, put down     Backspace, right click: put back, close" + close, EmptyText);
        }

        // Two lines: the rune that is held or lies in the chosen place, and what it does or would do there.
        string Explain(MechPlayer mech)
        {
            WeaponEffect there = mech.RuneAt(chosen), rune = held >= 0 ? heldRune : there;
            string first = rune != null ? rune.Name.ToUpperInvariant() + ": " + rune.Description : "Empty";
            string swap = held >= 0 && held != chosen && there != null ? " Changes places with " + there.Name + "." : "";
            if (chosen >= mech.RuneSlotCount) return first + "\nSpare runes are kept, but have no effect." + swap;

            string where = "\n" + mech.Runes.Slots[chosen].Name + " slot: ";
            if (rune != null) return first + where + (mech.RuneWorks(chosen, rune) ? mech.RuneReach(chosen, rune) : "does nothing in this slot") + "." + swap;
            string powered = mech.PoweredSlots(chosen);
            return first + where + mech.RuneReach(chosen, null) + (powered.Length > 0 ? ". A power-up rune here powers " + powered : "") + ".";
        }

        // ---------------------------------------------------------------- the pieces

        static Tile TileAt(List<Tile> list, Entity parent, int index)
        {
            while (list.Count <= index) list.Add(MakeTile(parent));
            return list[index];
        }

        static void Put(Tile tile, Vector2 centre, Vector2 size)
        {
            tile.Centre = centre;
            tile.Rect.Position = centre;
            tile.Rect.Size = size;
            tile.Root.SetEnabled<UIRect>(true);
        }

        // null if the prefab is missing or lacks what every tile needs. HasPieces asks once, after that they are there.
        static Tile MakeTile(Entity parent)
        {
            Entity root = RuneRules.Current.Tile != null ? RuneRules.Current.Tile.Instantiate(parent) : null;
            if (root == null) return null;
            var tile = new Tile
            {
                Root = root, Rect = root.GetComponent<UIRect>(), Frame = root.GetComponent<UIImage>(), Button = root.GetComponent<UIButton>(),
                Place = Text(root, "Tile Place"), Rune = Text(root, "Tile Rune"), Detail = Text(root, "Tile Detail")
            };
            return tile.Rect != null && tile.Frame != null && tile.Button != null ? tile : null;
        }

        Line MakeLine()
        {
            Entity root = RuneRules.Current.Link != null ? RuneRules.Current.Link.Instantiate(linkRoot) : null;
            if (root == null) return null;
            var line = new Line { Root = root, Rect = root.GetComponent<UIRect>(), Image = root.GetComponent<UIImage>() };
            return line.Rect != null && line.Image != null ? line : null;
        }

        static void SetText(UIText text, string words, Color colour)
        {
            if (text == null) return;
            text.Text = words;
            text.Color = colour;
        }

        Entity Child(string name) { return screen != null ? screen.FindChild(name) : null; }

        static UIText Text(Entity parent, string name)
        {
            Entity child = parent != null ? parent.FindChild(name) : null;
            return child != null ? child.GetComponent<UIText>() : null;
        }
    }
}
