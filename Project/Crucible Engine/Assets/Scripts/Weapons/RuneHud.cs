/*************************************************************************
* \file:         RuneHud.cs
* \date          27 December 2026
* \version       1.1
* \brief         The short text about a rune that was just found: which rune,
*                and which slot it went to. Also runs the slot screen
*                (RuneScreen.cs). On the root of Prefabs/UI/Rune HUD, which
*                MechPlayer.RuneSlots.cs puts in the scene.
*
* \details
*    The layout is the prefab's and can be changed in the UI Editor. This
*    script finds the pieces by name; a missing one is skipped:
*
*        Notice / Notice Title, Notice Detail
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

        Entity notice;
        UIText title, detail;
        readonly Queue<WeaponEffect> waiting = new Queue<WeaponEffect>();
        float left;        // seconds the text stays; 0 = there is none
        bool shown;        // the prefab's Notice is switched off when it is put in the scene
        RuneScreen screen;

        public override void OnCreate()
        {
            Active = this;
            notice = Entity.FindChild("Notice");
            title = Text("Notice Title");
            detail = Text("Notice Detail");
            if (notice == null) Log.Warning("RuneHud: the prefab needs a 'Notice', so nothing says where a found rune went.");
            screen = new RuneScreen(Entity, runeScreenInput);
        }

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
            Show(visible && left > 0f);
        }

        void Fill(MechPlayer mech, WeaponEffect rune)
        {
            left = RuneRules.Current.NoticeSeconds;
            if (title != null) { title.Text = rune.Name.ToUpperInvariant() + " RUNE"; title.Color = RuneRules.Current.LookOf(rune).Colour; }
            if (detail == null) return;
            int slot = mech.SlotOf(rune);
            string key = slot < 0 ? screen.KeyName(InputActions.CurrentControlScheme == "Gamepad") : "";
            detail.Text = slot >= 0 ? mech.Runes.Slots[slot].Name + " slot: " + mech.RuneReach(slot)
                                    : "In the bag: no free slot for it" + (key.Length > 0 ? ". " + key + ": change slots" : "");
        }

        // The rect and not SetActive: with it off, the whole text is off.
        void Show(bool show)
        {
            if (show == shown) return;
            shown = show;
            if (notice != null) notice.SetEnabled<UIRect>(show);
        }

        UIText Text(string name)
        {
            Entity child = notice != null ? notice.FindChild(name) : null;
            return child != null ? child.GetComponent<UIText>() : null;
        }
    }
}
