/*************************************************************************
* \file:         RuneHud.cs
* \date          27 December 2026
* \version       1.0
* \brief         The short text about a rune that was just found: which rune,
*                and which slot it went to. On the root of Prefabs/UI/Rune
*                HUD, which MechPlayer.RuneSlots.cs puts in the scene.
*
* \details
*    The layout is the prefab's and can be changed in the UI Editor. This
*    script finds the pieces by name; a missing one is skipped:
*
*        Notice / Notice Title, Notice Detail
*
*    The texts come one after the other, or the second of two runes would
*    hide the first at once. How long each stays is in Rune Rules.
*
*    Only shown while the mech can be controlled. This canvas would be drawn
*    over the pause menu, the part swap cards and the screen after the mech's
*    death. The time stands still meanwhile, so no text is missed.
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class RuneHud : EntityScript
    {
        struct Note
        {
            public string Title, Detail;
            public Color Colour;
        }

        /// <summary>The display in the scene, or null.</summary>
        public static RuneHud Active { get; private set; }

        Entity notice;
        UIText title, detail;
        readonly Queue<Note> waiting = new Queue<Note>();
        float left;        // seconds the text stays; 0 = there is none
        bool shown;        // the prefab's Notice is switched off when it is put in the scene

        public override void OnCreate()
        {
            Active = this;
            notice = Entity.FindChild("Notice");
            title = Text("Notice Title");
            detail = Text("Notice Detail");
            if (notice == null) Log.Warning("RuneHud: the prefab needs a 'Notice', so nothing says where a found rune went.");
        }

        public override void OnDestroy()
        {
            if (Active == this) Active = null;
        }

        /// <summary>mech got this rune. slot: where it is, or -1 for a spare (MechPlayer.FindRune).</summary>
        public void Notice(MechPlayer mech, WeaponEffect rune, int slot)
        {
            waiting.Enqueue(new Note
            {
                Title = rune.Name.ToUpperInvariant() + " RUNE",
                Detail = slot >= 0 ? mech.Runes.Slots[slot].Name + " slot: " + mech.RuneReach(slot) : "In the bag: no free slot for it",
                Colour = RuneRules.Current.LookOf(rune).Colour
            });
        }

        public override void OnUpdate(float deltaTime)
        {
            // Off in every menu, during a part swap and while the mouse is free.
            MechPlayer mech = MechPlayer.Active;
            bool visible = mech != null && !mech.IsDead && mech.GameplayInputActive;
            if (visible)
            {
                if (left > 0f) left -= deltaTime;
                if (left <= 0f && waiting.Count > 0) Fill(waiting.Dequeue());
            }
            Show(visible && left > 0f);
        }

        void Fill(Note note)
        {
            left = RuneRules.Current.NoticeSeconds;
            if (title != null) { title.Text = note.Title; title.Color = note.Colour; }
            if (detail != null) detail.Text = note.Detail;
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
