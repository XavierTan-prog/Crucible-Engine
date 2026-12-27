/*************************************************************************
* \file:         MechPlayer.Scrap.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          26 December 2026
* \version       1.1
* \brief         MechPlayer, part: the pickup key next to a loose part. A tap
*                opens the swap cards, holding it scraps the part for EXP.
*
* \details
*    The calls in MechPlayer.cs, both in UpdatePickups:
*      - ShowScrapPrompt, before the part's card is drawn: its two lines;
*      - UseInteractKey, every frame with a part in reach and no swap open.
*
*    A press alone does not say yet which of the two it will be. So the swap
*    opens when the key is let go, and not when it goes down as before.
*
*    Only the part whose card is shown, and only one lying in the world: a
*    worn part is never in reach. Letting go, walking off and scrolling to
*    another part all cancel it, and the key has to be pressed again.
*
*    With a rune stone on offer (MechPlayer.RuneStones.cs) a hold takes its
*    rune and scraps nothing, so the card has no scrap line then.
*
*    The part leaves its EXP as the shards golems leave (ExpShards.cs), so
*    it arrives the same way. What a part is worth and how long the key is
*    held are in Level Rules.
*
* \history
*    -v1.0 First version.
*    -v1.1 A rune stone on offer comes before scrapping.
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    public sealed partial class MechPlayer
    {
        const int MostScrapShards = 5;       // a part breaks into this many at most, however much it is worth

        MechPart heldPart;                   // the part the key went down on; null = no press that counts
        float heldFor;
        int heldFrame;                       // the last frame the key was looked at
        string plainSwapPrompt;              // the card's own "[F] Swap"
        Entity scrapBar;                     // made when a part is held for the first time
        UIRect scrapFill;
        float scrapFillWidth;

        // Nothing to gain at the highest level, and a worth of 0 in Level Rules switches it off. A rune stone on offer
        // has the hold for itself.
        bool CanScrap(MechPart part)
        {
            return offeredStone == null && part != null && part.Def != null && !part.IsMounted && !PlayerProgress.AtHighestLevel
                && LevelRules.Current.ScrapWorth(part.Def) > 0;
        }

        // A line above the card's own one. {0} stays in it: the card puts the player's key there.
        void ShowScrapPrompt(MechPart part)
        {
            BindSwapUi();
            if (worldCard == null) return;
            if (plainSwapPrompt == null) plainSwapPrompt = worldCard.swapPrompt ?? "";
            string prompt = CanScrap(part)
                ? "<color=#FFFFFF>[Hold {0}]</color> Scrap: " + LevelRules.Current.ScrapWorth(part.Def) + " EXP\n" + plainSwapPrompt
                : plainSwapPrompt;
            if (worldCard.swapPrompt == prompt) return;
            worldCard.swapPrompt = prompt;
            worldCardPart = null;   // the card draws its lines only for a new part, so this one counts as new
        }

        // True when it opened the swap.
        bool UseInteractKey(MechPart part, bool gameplay)
        {
            // Not asked for a while: there was no part in reach. That press is over, whatever the key does now.
            if (Time.FrameCount - heldFrame > 1) LetGoOfPart();
            heldFrame = Time.FrameCount;
            if (!GameplayInputActive || part.Def == null) { LetGoOfPart(); return false; }
            if (!gameplay) return false;   // a hit stop: a hold waits for its end, or firing would cancel it
            if (interactAction.WasPressedThisFrame()) { heldPart = part; heldFor = 0f; }
            else if (heldPart != part) LetGoOfPart();   // another part's card now, or a key that was already down
            if (heldPart == null) return false;

            // Not WasReleasedThisFrame: a very short tap goes down and up within one frame.
            if (!interactAction.IsPressed())
            {
                LetGoOfPart();
                return OpenSwap(part);
            }
            if (!CanScrap(part)) return false;   // held for nothing: the swap opens when it is let go
            heldFor += Time.DeltaTime;
            float needed = Math.Max(0.05f, LevelRules.Current.ScrapHoldSeconds);
            ShowScrapBar(heldFor / needed);
            if (heldFor >= needed) { LetGoOfPart(); Scrap(part); }
            return false;
        }

        void LetGoOfPart()
        {
            if (heldPart == null) return;
            heldPart = null;
            if (scrapBar != null && scrapBar.IsAlive) scrapBar.SetEnabled<UIRect>(false);
        }

        void Scrap(MechPart part)
        {
            int worth = LevelRules.Current.ScrapWorth(part.Def);
            Log.Info("MechPlayer: scrapped " + part.Def.Name + " for " + worth + " EXP.");
            part.PlayUnequipSound();   // plays on its own, so it outlives the part
            int pieces = Math.Min(MostScrapShards, worth);
            for (int i = 0; i < pieces; i++)   // 7 in 5 pieces: 2, 2, 1, 1, 1
                ExpShards.Spill(part.Transform.WorldPosition, worth / pieces + (i < worth % pieces ? 1 : 0));
            RemoveNearbyPart(part);
            Entity.Destroy(part.Entity);
        }

        void ShowScrapBar(float share)
        {
            if (scrapBar == null || !scrapBar.IsAlive) MakeScrapBar();
            if (scrapBar == null || scrapFill == null) return;
            scrapBar.SetEnabled<UIRect>(true);
            scrapFill.Size = new Vector2(scrapFillWidth * MechMath.Clamp01(share), scrapFill.Size.Y);
        }

        // Under the lines of the card over the part. Made here, so the scenes with a copy of that card stay as they are.
        void MakeScrapBar()
        {
            scrapBar = null;
            Entity lines = worldCanvasEntity != null ? worldCanvasEntity.FindChild("Tooltip") : null;
            if (lines == null || LevelRules.Current.ScrapBar == null) return;
            scrapBar = LevelRules.Current.ScrapBar.Instantiate(lines);
            if (scrapBar == null) return;
            UIRect bar = scrapBar.GetComponent<UIRect>(), text = lines.GetComponent<UIRect>();
            if (bar != null && text != null) bar.Position = new Vector2(0f, text.Size.Y * 0.5f);
            Entity fill = scrapBar.FindChild("Scrap Fill");
            scrapFill = fill != null ? fill.GetComponent<UIRect>() : null;
            if (bar != null) scrapFillWidth = bar.Size.X;
        }
    }
}
