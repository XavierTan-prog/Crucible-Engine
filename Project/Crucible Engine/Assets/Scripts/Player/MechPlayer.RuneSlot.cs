/*************************************************************************
* \file:         MechPlayer.RuneSlot.cs
* \date          27 December 2026
* \version       1.1
* \brief         MechPlayer, part: the golem's own rune slot, with its line
*                on the screen and its test key.
*
* \details
*    The call in MechPlayer.cs: UpdateRuneSlot, first thing in UpdatePickups,
*    because that returns early when no part is in reach.
*
*    Which rune is in the slot is in PlayerProgress.RuneSlot.cs, and what it
*    does to the weapons in MechPlayer.WeaponRunes.cs. The rune stones that
*    fill it are in MechPlayer.RuneStones.cs.
*
*    The line is a child of the level display's "Level Box", so it goes away
*    with it in menus and after the mech's death (LevelHud.cs). It also makes
*    room for the left swap card, which reaches into its row. When a rune
*    goes into the slot, what it does stands over the line for a while: under
*    it are the passives.
*
* \history
*    -v1.0 First version.
*    -v1.1 What a rune does, when it goes into the slot.
*
**************************************************************************/
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed partial class MechPlayer
    {
        Entity slotLine;                 // the line, made once the level display is there
        UIText slotText;
        UIImage slotGem;
        Entity slotDoes;                 // the plate with what the rune does; null = the prefab has none
        UIText slotDoesText;
        float slotDoesUntil;             // Time.ElapsedTime at which it goes; 0 = it is off
        const float SlotDoesSeconds = 6f;
        int slotHudTries;
        float nextSlotHud;
        bool slotLineOn = true;          // the line's own on/off, next to the level display's
        bool slotShown;                  // slotShownRune is on the screen; needed because an empty slot is null too
        WeaponEffect slotShownRune;

        // Every frame while the mech lives. gameplay: false in a menu, with a swap open and in a hit stop. The test
        // key works in a hit stop too, like the others (MechPlayer.Progress.cs), so it asks GameplayInputActive.
        void UpdateRuneSlot(bool gameplay)
        {
            if (LevelRules.Current.TestKeys && GameplayInputActive && Input.IsPressed(KeyCode.I)) NextSlotRune();
            UpdateRuneStones(gameplay);   // MechPlayer.RuneStones.cs; before the line, which shows what it took
            ShowRuneSlot();
        }

        // The test key: none, then each rune by file name, then none again.
        static void NextSlotRune()
        {
            IList<WeaponEffect> all = WeaponEffect.All;
            int next = all.IndexOf(PlayerProgress.SlotRune) + 1;   // an empty slot gives -1, so the first rune
            PlayerProgress.PutInSlot(next < all.Count ? all[next] : null);
        }

        // ---- The line on the screen -----------------------------------------------------------

        void ShowRuneSlot()
        {
            if (slotText == null && !MakeSlotHud()) return;
            if (slotLineOn == swapOpen)
            {
                slotLineOn = !swapOpen;
                slotLine.SetEnabled<UIRect>(slotLineOn);   // without its rect nothing under it is drawn either
            }
            // Not while the display is off (a menu): when it comes back, it switches on what was on then.
            if (slotDoesUntil > 0f && Time.ElapsedTime >= slotDoesUntil && slotDoes.IsActive) ShowSlotDoes(null);
            WeaponEffect rune = PlayerProgress.SlotRune;
            if (slotShown && ReferenceEquals(rune, slotShownRune)) return;
            ShowSlotDoes(slotShown ? rune : null);   // not for a rune that is there from the start: it did not just go in
            slotShown = true;
            slotShownRune = rune;
            // Alpha 0 = the rune has no colour of its own.
            Color color = rune == null ? GolemRuneSlot.Current.Empty : rune.TrailColor.A > 0f ? rune.TrailColor : Color.White;
            slotText.Text = "GOLEM RUNE: " + (rune != null ? rune.Name.ToUpperInvariant() : "EMPTY");
            slotText.Color = rune == null ? color : Color.White;   // only the gem in the rune's colour: red letters are hard to read over grass
            if (slotGem != null) slotGem.Color = color;
        }

        // null = off.
        void ShowSlotDoes(WeaponEffect rune)
        {
            if (slotDoes == null || slotDoesText == null) return;
            bool on = rune != null && !string.IsNullOrEmpty(rune.Description);
            if (on) slotDoesText.Text = rune.Description;
            slotDoes.SetEnabled<UIRect>(on);
            slotDoesUntil = on ? Time.ElapsedTime + SlotDoesSeconds : 0f;
        }

        // A few tries at most: the level display is made in the mech's first frame (StartProgress), and a scene
        // without one would otherwise be searched every frame.
        bool MakeSlotHud()
        {
            Prefab hud = GolemRuneSlot.Current.Hud;
            if (hud == null || slotHudTries >= 3 || Time.ElapsedTime < nextSlotHud) return false;
            slotHudTries++;
            nextSlotHud = Time.ElapsedTime + 0.5f;

            Entity box = Entity.Find("Level Box");
            slotLine = box != null ? hud.Instantiate(box) : null;
            Entity text = slotLine != null ? slotLine.FindChild("Rune Slot Text") : null;
            Entity gem = slotLine != null ? slotLine.FindChild("Rune Slot Gem") : null;
            slotText = text != null ? text.GetComponent<UIText>() : null;
            slotGem = gem != null ? gem.GetComponent<UIImage>() : null;
            slotDoes = slotLine != null ? slotLine.FindChild("Rune Slot Does") : null;
            Entity does = slotDoes != null ? slotDoes.FindChild("Rune Slot Does Text") : null;
            slotDoesText = does != null ? does.GetComponent<UIText>() : null;
            if (slotDoes != null) slotDoes.SetEnabled<UIRect>(false);
            if (slotText != null) return true;

            if (slotLine != null) Entity.Destroy(slotLine);   // a line without its text says nothing
            if (slotHudTries >= 3) Log.Warning("MechPlayer: no line for the golem's rune (the Rune Slot prefab needs a 'Rune Slot Text', the level display a 'Level Box').");
            return false;
        }
    }
}
