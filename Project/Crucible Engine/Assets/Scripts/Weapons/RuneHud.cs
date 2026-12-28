/*************************************************************************
* \file:         RuneHud.cs
* \date          27 December 2026
* \version       1.2
* \brief         The short text about a rune that was just found: which rune,
*                and which slot it went to, and a row with the runes the mech
*                has, which stays. Also runs the slot screen
*                (RuneScreen.cs). On the root of Prefabs/UI/Rune HUD, which
*                MechPlayer.RuneSlots.cs puts in the scene.
*
* \details
*    The layout is the prefab's and can be changed in the UI Editor. This
*    script finds the pieces by name; a missing one is skipped:
*
*        Notice / Notice Title, Notice Detail, Notice Keys
*        Row / Row Text
*        Screen: see RuneScreen.cs
*
*    The texts come one after the other, or the second of two runes would
*    hide the first at once. How long each stays is in Rune Rules.
*
*    Only shown while the mech can be controlled. This canvas would be drawn
*    over the pause menu, the part swap cards and the screen after the mech's
*    death. The time stands still meanwhile, so no text is missed. A rune can
*    be moved on the slot screen before its text is shown, so where it is
*    gets looked up only then.
*
* \history
*    -v1.0 First version.
*    -v1.1 The slot screen, and the text about a spare rune names its key.
*    -v1.2 The row, and every text names the key.
*
**************************************************************************/
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class RuneHud : EntityScript
    {
        // Player/RuneScreen, picked in the Inspector of Rune HUD.cprefab. The key is changed in the Input Actions window.
        public InputActionReference runeScreenInput;

        /// <summary>The display in the scene, or null.</summary>
        public static RuneHud Active { get; private set; }

        Entity notice, row;
        UIText title, detail, keys, rowText;
        readonly Queue<WeaponEffect> waiting = new Queue<WeaponEffect>();
        float left;        // seconds the text stays; 0 = there is none
        bool shown, rowShown;         // the prefab's Notice and Row are switched off when it is put in the scene
        int rowRunes;                 // MechPlayer.RunesVersion the row was written for
        bool rowPad;                  // and whether it names the gamepad's button
        RuneScreen screen;

        public override void OnCreate()
        {
            Active = this;
            notice = Entity.FindChild("Notice");
            row = Entity.FindChild("Row");
            title = Text(notice, "Notice Title");
            detail = Text(notice, "Notice Detail");
            keys = Text(notice, "Notice Keys");
            rowText = Text(row, "Row Text");
            if (notice == null) Log.Warning("RuneHud: the prefab needs a 'Notice', so nothing says where a found rune went.");
            screen = new RuneScreen(Entity, runeScreenInput);
        }

        /// <summary>The mouse is free because of the slot screen (RuneScreen.HasMouse).</summary>
        public bool ScreenHasMouse { get { return screen != null && screen.HasMouse; } }

        public override void OnDestroy()
        {
            if (Active == this) Active = null;
        }

        /// <summary>The mech got this rune (MechPlayer.FindRune).</summary>
        public void Notice(WeaponEffect rune) { waiting.Enqueue(rune); }

        public override void OnUpdate(float deltaTime)
        {
            MechPlayer mech = MechPlayer.Active;
            screen.Update(mech);
            // Off in every menu, during a part swap and while the mouse is free. The slot screen is asked as well: it may
            // have opened just now, after the mech looked at the mouse.
            bool visible = mech != null && !mech.IsDead && mech.GameplayInputActive && !screen.IsOpen;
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

            bool showRow = visible && mech.RuneSlotCount > 0;
            // Written again each time it appears: the key can have been changed in the options.
            if (showRow && (!rowShown || rowRunes != mech.RunesVersion || rowPad != Pad)) FillRow(mech);
            Show(row, ref rowShown, showRow);
        }

        static bool Pad { get { return InputActions.CurrentControlScheme == "Gamepad"; } }

        void Fill(MechPlayer mech, WeaponEffect rune)
        {
            left = RuneRules.Current.NoticeSeconds;
            if (title != null) { title.Text = rune.Name.ToUpperInvariant() + " RUNE"; title.Color = RuneRules.Current.LookOf(rune).Colour; }
            int slot = mech.SlotOf(rune);
            if (detail != null) detail.Text = slot >= 0 ? mech.Runes.Slots[slot].Name + " slot: " + mech.RuneReach(slot) : "In the bag: no free slot for it";
            string key = screen.KeyName(Pad);
            if (keys != null) keys.Text = key.Length > 0 ? key + ": see your runes and move them" : "";
        }

        // The key, then the runes in the slots and, darker, those in the bag.
        void FillRow(MechPlayer mech)
        {
            rowRunes = mech.RunesVersion;
            rowPad = Pad;
            if (rowText == null) return;
            string key = screen.KeyName(rowPad), text = "";
            for (int i = 0; i < mech.RuneSlotCount + mech.SpareRunes.Count; i++)
            {
                WeaponEffect rune = mech.RuneAt(i);
                if (rune != null) text += "   " + Coloured(rune.Name, RuneRules.Current.LookOf(rune).Colour, i < mech.RuneSlotCount ? 1f : 0.55f);
            }
            rowText.Text = (key.Length > 0 ? "[" + key + "] " : "") + "Runes:" + (text.Length > 0 ? text : "   none yet");
        }

        /// <summary>Rich text in this colour; light below 1 makes it darker.</summary>
        public static string Coloured(string words, Color colour, float light = 1f)
        {
            return "<color=#" + Hex(colour.R * light) + Hex(colour.G * light) + Hex(colour.B * light) + ">" + words + "</color>";
        }

        static string Hex(float part) { return ((int)(MechMath.Clamp01(part) * 255f + 0.5f)).ToString("X2"); }

        // The rect and not SetActive: with it off, everything on it is off.
        static void Show(Entity part, ref bool shown, bool show)
        {
            if (show == shown) return;
            shown = show;
            if (part != null) part.SetEnabled<UIRect>(show);
        }

        static UIText Text(Entity parent, string name)
        {
            Entity child = parent != null ? parent.FindChild(name) : null;
            return child != null ? child.GetComponent<UIText>() : null;
        }
    }
}
