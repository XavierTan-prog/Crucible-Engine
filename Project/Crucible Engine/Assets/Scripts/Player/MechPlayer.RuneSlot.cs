/*************************************************************************
* \file:         MechPlayer.RuneSlot.cs
* \date          27 December 2026
* \version       1.0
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
*    room for the left swap card, which reaches into its row.
*
* \history
*    -v1.0 First version.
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
            WeaponEffect rune = PlayerProgress.SlotRune;
            if (slotShown && ReferenceEquals(rune, slotShownRune)) return;
            slotShown = true;
            slotShownRune = rune;
            // Alpha 0 = the rune has no colour of its own.
            Color color = rune == null ? GolemRuneSlot.Current.Empty : rune.TrailColor.A > 0f ? rune.TrailColor : Color.White;
            slotText.Text = "GOLEM RUNE: " + (rune != null ? rune.Name.ToUpperInvariant() : "EMPTY");
            slotText.Color = rune == null ? color : Color.White;   // only the gem in the rune's colour: red letters are hard to read over grass
            if (slotGem != null) slotGem.Color = color;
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
            if (slotText != null) return true;

            if (slotLine != null) Entity.Destroy(slotLine);   // a line without its text says nothing
            if (slotHudTries >= 3) Log.Warning("MechPlayer: no line for the golem's rune (the Rune Slot prefab needs a 'Rune Slot Text', the level display a 'Level Box').");
            return false;
        }
    }
}
