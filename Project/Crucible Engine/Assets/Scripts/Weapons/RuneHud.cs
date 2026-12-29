/*************************************************************************
* \file:         RuneHud.cs
* \date          29 December 2026
* \version       2.0
* \brief         Everything about runes that is drawn over the fight: the text
*                about a rune that was just taken, the row with the runes of
*                the player and the icons on the weapon boxes. Also runs the
*                golem screen (RuneScreen.cs). On the root of
*                Prefabs/UI/Rune HUD, which MechPlayer.RuneSlots.cs puts in
*                the scene.
*
* \details
*    Places and sizes are the prefab's and are changed in the UI Editor, the
*    numbers that are not a rect are the fields below. This script finds the
*    pieces by name; a missing one is skipped:
*
*        Notice / Notice Icon, Notice Title, Notice Detail, Notice Keys
*        Row    / Row Key, Row Icons, Row Spares
*        Boxes  / Box Shoulder L, Box Shoulder R, Box Arm L, Box Arm R
*                 each lies over the weapon box of Player HUD and lights up;
*                 its child Box Runes is filled with icons
*        Flight: see RuneFlight.cs
*        Screen: see RuneScreen.cs
*
*    The texts come one after the other, or the second of two runes would
*    hide the first at once. They wait for the words of a level up, which
*    are in the same place. How long each stays is in Rune Rules: longer
*    until the golem screen has been opened once since the game was started,
*    because until then the key is news.
*
*    Only shown while the golem can be controlled. This canvas would be drawn
*    over the pause menu, the part swap cards and the screen after the golem's
*    death. The time stands still meanwhile, so no text is missed. A rune can
*    be moved on the golem screen before its text is shown, so where it is
*    gets looked up only then.
*
* \history
*    -v1.0 First version.
*    -v1.1 The slot screen, and the text about a spare rune names its key.
*    -v1.2 The row, and every text names the key.
*    -v2.0 Icons in the row and on the weapon boxes, the flight to
*          the boxes, and the text is under the objective.
*
**************************************************************************/
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class RuneHud : EntityScript
    {
        // Player/RuneScreen, picked in the Inspector of Rune HUD.cprefab. The key is changed in the Input Actions window.
        public InputActionReference runeScreenInput;

        [Header("Golem screen")]
        [Min(0f)] [Tooltip("Pixels between two spare runes")] public float spareGap = 8f;
        [Min(0f)] [Tooltip("Pixels between an arrow's ends and what it connects")] public float arrowGap = 4f;
        [Min(1f)] [Tooltip("How much larger a battery's arrow is than the others")] public float batteryArrow = 1.35f;
        [Min(0f)] [Tooltip("How fast the marks move along an arrow, pixels a second")] public float arrowSpeed = 70f;
        [Tooltip("Where the picked up rune is drawn, pixels from the mouse")] public Vector2 heldOffset = new Vector2(26f, 26f);

        [Header("Over the fight")]
        [Min(0f)] [Tooltip("Pixels between two rune icons")] public float iconGap = 6f;
        [Min(0.05f)] [Tooltip("How long a taken rune flies to the weapon boxes, seconds")] public float flightSeconds = 0.45f;
        [Min(0.05f)] [Tooltip("How long a weapon box lights up when it arrives, seconds")] public float flashSeconds = 0.5f;

        const float FlashAlpha = 0.6f;

        // One weapon box of Player HUD, as far as runes are concerned.
        sealed class Box
        {
            public MechSocket Socket;
            public UIRect Rect;
            public UIImage Light;
            public RuneIcons Icons;
            public Color Colour;
            public float Flash;      // seconds left
        }

        /// <summary>The display in the scene, or null.</summary>
        public static RuneHud Active { get; private set; }

        Entity notice, row, boxRoot;
        UIText title, detail, keys, rowKey, rowSpares;
        UIImage noticeIcon;
        UIRect rowRect;
        RuneIcons rowIcons;
        readonly List<Box> boxes = new List<Box>();
        readonly Queue<WeaponEffect> waiting = new Queue<WeaponEffect>();
        float left;        // seconds the text stays; 0 = there is none
        bool shown, rowShown, boxesShown;     // MakeRuneHud switches them off when the prefab is put in the scene
        int rowRunes, boxRunes = -1, boxLoadout;   // MechPlayer.RunesVersion and LoadoutVersion they were filled for
        bool rowPad;                  // the row names the gamepad's button
        static bool screenOpened;     // the player knows the golem screen. Static: also in the next mission
        RuneScreen screen;
        RuneFlight flight;

        public override void OnCreate()
        {
            Active = this;
            notice = Entity.FindChild("Notice");
            row = Entity.FindChild("Row");
            boxRoot = Entity.FindChild("Boxes");
            noticeIcon = Piece<UIImage>(notice, "Notice Icon");
            title = Piece<UIText>(notice, "Notice Title");
            detail = Piece<UIText>(notice, "Notice Detail");
            keys = Piece<UIText>(notice, "Notice Keys");
            rowKey = Piece<UIText>(row, "Row Key");
            rowSpares = Piece<UIText>(row, "Row Spares");
            rowRect = row != null ? row.GetComponent<UIRect>() : null;
            rowIcons = new RuneIcons(row != null ? row.FindChild("Row Icons") : null, iconGap);
            AddBox(MechSocket.ShoulderL, "Box Shoulder L");
            AddBox(MechSocket.ShoulderR, "Box Shoulder R");
            AddBox(MechSocket.ArmL, "Box Arm L");
            AddBox(MechSocket.ArmR, "Box Arm R");
            if (notice == null) Log.Warning("RuneHud: the prefab needs a 'Notice', so nothing says where a found rune went.");
            screen = new RuneScreen(this);
            flight = new RuneFlight(Entity, flightSeconds);
        }

        void AddBox(MechSocket socket, string name)
        {
            Entity box = boxRoot != null ? boxRoot.FindChild(name) : null;
            if (box == null) return;
            boxes.Add(new Box { Socket = socket, Rect = box.GetComponent<UIRect>(), Light = box.GetComponent<UIImage>(), Icons = new RuneIcons(box.FindChild("Box Runes"), iconGap) });
        }

        /// <summary>The mouse is free because of the golem screen (RuneScreen.HasMouse).</summary>
        public bool ScreenHasMouse { get { return screen != null && screen.HasMouse; } }

        public override void OnDestroy()
        {
            if (Active == this) Active = null;
        }

        /// <summary>The player got this rune (MechPlayer.FindRune).</summary>
        public void Notice(WeaponEffect rune) { waiting.Enqueue(rune); }

        /// <summary>The player has just taken this rune from the ground there (ExpShards.TakeRune).</summary>
        public void Fly(WeaponEffect rune, Vector3 position)
        {
            MechPlayer mech = MechPlayer.Active;
            if (mech == null || flight == null) return;
            flight.Start(position);
            Color colour = RuneRules.Current.LookOf(rune).Colour;
            bool sent = false;
            foreach (Box box in boxes)
            {
                if (mech.WeaponIn(box.Socket) == null || !Has(mech.RunesAt(box.Socket), rune)) continue;
                Box to = box;   // its own for each: they light up at the end of the flight
                flight.Send(rune, box.Rect, () => { to.Colour = colour; to.Flash = flashSeconds; });
                sent = true;
            }
            if (!sent) flight.Send(rune, rowRect, null);   // a battery or a spare one: on no weapon
        }

        static bool Has(IList<FittedRune> runes, WeaponEffect rune)
        {
            foreach (FittedRune fitted in runes) if (ReferenceEquals(fitted.Rune, rune)) return true;
            return false;
        }

        public override void OnUpdate(float deltaTime)
        {
            MechPlayer mech = MechPlayer.Active;
            screen.Update(mech);
            if (screen.IsOpen) screenOpened = true;
            // Off in every menu, during a part swap and while the mouse is free. The golem screen is asked as well: it may
            // have opened just now, after MechPlayer looked at the mouse.
            bool visible = mech != null && !mech.IsDead && mech.GameplayInputActive && !screen.IsOpen;
            UpdateNotice(mech, visible && !LevelReady.WordsUp, deltaTime);

            if (visible) flight.Fly(deltaTime); else flight.Stop();
            if (visible && !flight.Flying) FillBoxes(mech);   // the icons on them come with the flight
            Light(deltaTime);
            Show(boxRoot, ref boxesShown, visible);

            bool showRow = visible && mech.RuneSlotCount > 0;
            // Written again each time it appears: the key can have been changed in the options.
            if (showRow && (!rowShown || rowRunes != mech.RunesVersion || rowPad != Pad)) FillRow(mech);
            Show(row, ref rowShown, showRow);
        }

        /// <summary>The player uses a gamepad now.</summary>
        public static bool Pad { get { return InputActions.CurrentControlScheme == "Gamepad"; } }

        // ---------------------------------------------------------------- the text about a rune

        void UpdateNotice(MechPlayer mech, bool visible, float deltaTime)
        {
            if (visible)
            {
                if (left > 0f) left -= deltaTime;
                if (left <= 0f && waiting.Count > 0)
                {
                    WeaponEffect rune = waiting.Dequeue();
                    if (mech.HasRune(rune)) Fill(mech, rune);   // it can be gone by now: another torso, or the test key
                }
            }
            Show(notice, ref shown, visible && left > 0f);
        }

        void Fill(MechPlayer mech, WeaponEffect rune)
        {
            RuneRules rules = RuneRules.Current;
            RuneLook look = rules.LookOf(rune);
            left = screenOpened ? rules.NoticeSeconds : rules.FirstNoticeSeconds;
            RuneIcons.Paint(noticeIcon, rune);
            if (title != null) { title.Text = rune.Name + " rune"; title.Color = look.Colour; }
            int slot = mech.SlotOf(rune);
            string does = string.IsNullOrEmpty(look.Short) ? rune.Description : look.Short;
            if (does.Length > 0) does = ": " + char.ToLowerInvariant(does[0]) + does.Substring(1);
            if (detail != null) detail.Text = slot >= 0 ? mech.SideText(slot, rune) + does : "No free slot for it, so it is a spare";
            string key = screen.KeyName(Pad);
            if (keys != null) keys.Text = key.Length > 0 ? "[" + key + "] Open your golem to move it" : "";
        }

        // ---------------------------------------------------------------- the row and the boxes

        // The key of the golem screen, one icon for each slot, and how many spares there are.
        void FillRow(MechPlayer mech)
        {
            rowRunes = mech.RunesVersion;
            rowPad = Pad;
            string key = screen.KeyName(rowPad);
            if (rowKey != null) rowKey.Text = key.Length > 0 ? "[" + key + "]" : "";
            var runes = new List<WeaponEffect>();
            for (int i = 0; i < mech.RuneSlotCount; i++) runes.Add(mech.RuneAt(i));
            rowIcons.Show(runes);
            int spares = mech.SpareRunes.Count;
            if (rowSpares != null) rowSpares.Text = spares > 0 ? "+" + spares + " spare" : "";
        }

        void FillBoxes(MechPlayer mech)
        {
            int version = mech.RunesVersion;
            if (boxRunes == version && boxLoadout == mech.LoadoutVersion) return;
            boxRunes = version;
            boxLoadout = mech.LoadoutVersion;
            foreach (Box box in boxes)
            {
                var runes = new List<WeaponEffect>();
                if (mech.WeaponIn(box.Socket) != null)   // a place without a weapon has no box
                    foreach (FittedRune fitted in mech.RunesAt(box.Socket)) runes.Add(fitted.Rune);
                box.Icons.Show(runes);
            }
        }

        // Bright when the rune arrives, then out.
        void Light(float deltaTime)
        {
            foreach (Box box in boxes)
            {
                if (box.Flash <= 0f) continue;
                box.Flash -= deltaTime;
                float part = MechMath.Clamp01(box.Flash / flashSeconds);
                if (box.Light != null) box.Light.Color = new Color(box.Colour.R, box.Colour.G, box.Colour.B, FlashAlpha * part * part);
            }
        }

        // ---------------------------------------------------------------- for all rune displays

        /// <summary>Rich text in this colour.</summary>
        public static string Coloured(string words, Color colour)
        {
            return "<color=#" + Hex(colour.R) + Hex(colour.G) + Hex(colour.B) + ">" + words + "</color>";
        }

        static string Hex(float part) { return ((int)(MechMath.Clamp01(part) * 255f + 0.5f)).ToString("X2"); }

        /// <summary>A component of the piece with this name, or null.</summary>
        public static T Piece<T>(Entity parent, string name) where T : class
        {
            Entity child = parent != null ? parent.FindChild(name) : null;
            return child != null ? child.GetComponent<T>() : null;
        }

        // The rect and not SetActive: with it off, everything on it is off.
        static void Show(Entity part, ref bool shown, bool show)
        {
            if (show == shown) return;
            shown = show;
            if (part != null) part.SetEnabled<UIRect>(show);
        }
    }
}
