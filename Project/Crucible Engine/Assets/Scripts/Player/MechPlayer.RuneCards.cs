/*************************************************************************
* \file:         MechPlayer.RuneCards.cs
* \date          27 December 2026
* \version       1.1
* \brief         MechPlayer, part: the runes on the part swap cards, in a
*                small strip on the card's top edge.
*
* \details
*    The calls in MechPlayer.cs:
*      - ShowPickupRunes, in UpdateWorldCard: every frame with a card up;
*      - ShowSwapRunes, in OpenSwap: once, when the socket cards appear.
*
*    The card over a dropped weapon has its runes, and under them those of
*    the worn weapons it could replace. Below that is what its own runes do
*    (WeaponEffect.Description), a row for each. A socket card has the runes of the
*    weapon in that socket, and under them what the swap would change.
*
*    There is no strip when none of the weapons in question has a rune. One
*    without a rune says so as soon as another has one, because that rune
*    can be lost in the swap.
*
*    Only the runes on the weapons themselves count (MechWeapon.Runes). A
*    rune from anywhere else stays when the weapon goes, so it is neither
*    gained nor lost.
*
*    The strip's prefab and the colours are in Rune Card (RuneCard.cs).
*
* \history
*    -v1.0 First version.
*    -v1.1 What a rune does, on the card over a dropped weapon.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed partial class MechPlayer
    {
        sealed class RuneStrip
        {
            public Entity Root;
            public UIRect Rect;
            public UIText Main, Second, Does;
            public UIRect DoesRect;
            public float FullHeight, SecondHeight;   // as in the prefab: both rows, and the lower one alone
            public float DoesTop, DoesHeight;        // the text under them: its place with both rows, and one row of it
        }

        readonly Dictionary<PartSwapWindow, RuneStrip> runeStrips = new Dictionary<PartSwapWindow, RuneStrip>();

        // What the world card's strip was last written for. A rune array is only ever replaced as a whole
        // (FittedRune.cs), so comparing references finds every change and costs nothing.
        MechWeapon stripPickup, stripLeft, stripRight;
        FittedRune[] stripPickupRunes = FittedRune.None, stripLeftRunes = FittedRune.None, stripRightRunes = FittedRune.None;

        static FittedRune[] OwnRunes(MechWeapon weapon) { return weapon != null ? weapon.Runes : FittedRune.None; }

        // A torso with a rig of its own can lack a weapon socket (the Spinner has one shoulder). Equip refuses it too.
        bool HasWeaponSocket(MechSocket socket) { return torsoRig == null || mounts[(int)socket] != null; }

        // The card over a dropped part. Called every frame, so it returns before any text is built when nothing changed.
        void ShowPickupRunes(MechPart part)
        {
            MechWeapon pickup = part.Weapon, left = null, right = null;
            bool sided = false;   // two sockets to choose from, so the worn weapons need a side
            if (pickup != null)
            {
                MechSocket first, second;
                bool two = SocketsFor(part.Def.Kind, out first, out second);
                bool hasFirst = HasWeaponSocket(first), hasSecond = two && HasWeaponSocket(second);
                if (hasFirst) left = socketWeapons[(int)first];
                if (hasSecond) right = socketWeapons[(int)second];
                sided = hasFirst && hasSecond;
            }
            FittedRune[] runes = OwnRunes(pickup), leftRunes = OwnRunes(left), rightRunes = OwnRunes(right);
            if (pickup == stripPickup && left == stripLeft && right == stripRight
                && runes == stripPickupRunes && leftRunes == stripLeftRunes && rightRunes == stripRightRunes) return;
            stripPickup = pickup; stripLeft = left; stripRight = right;
            stripPickupRunes = runes; stripLeftRunes = leftRunes; stripRightRunes = rightRunes;

            // Also for a head or legs: the strip of the weapon shown before must go.
            if (runes.Length + leftRunes.Length + rightRunes.Length == 0) { HideRuneStrip(worldCard); return; }
            string worn = left != null ? (sided ? "Left: " : "Worn: ") + RuneNames(leftRunes, "no rune") : "";
            if (right != null) worn += (worn.Length > 0 ? "   " : "") + (sided ? "Right: " : "Worn: ") + RuneNames(rightRunes, "no rune");
            WriteRuneStrip(worldCard, RuneNames(runes, "No rune"), worn, runes);
        }

        // What each of them does, a row for each. With more than one, its name goes in front.
        static string RuneTexts(FittedRune[] runes, out int rows)
        {
            string text = "";
            rows = 0;
            foreach (FittedRune fitted in runes)
            {
                if (string.IsNullOrEmpty(fitted.Rune.Description)) continue;
                text += (rows > 0 ? "\n" : "") + (runes.Length > 1 ? RuneName(fitted.Rune) + ": " : "") + fitted.Rune.Description;
                rows++;
            }
            return text;
        }

        // The cards of the swap that opens. A card without a use for this part is not active and is left alone.
        void ShowSwapRunes(MechPart part)
        {
            ShowSwapRunes(hudLeft, part);
            ShowSwapRunes(hudRight, part);
        }

        void ShowSwapRunes(PartSwapWindow card, MechPart part)
        {
            if (card == null || !card.IsActive) return;
            bool weapons = part.Weapon != null && HasWeaponSocket(card.Socket);
            FittedRune[] worn = weapons ? OwnRunes(socketWeapons[(int)card.Socket]) : FittedRune.None;
            FittedRune[] offered = weapons ? part.Weapon.Runes : FittedRune.None;
            if (worn.Length + offered.Length == 0) { HideRuneStrip(card); return; }
            RuneCard look = RuneCard.Current;
            string change = Unmatched(offered, worn, "+ ", look.Gained) + Unmatched(worn, offered, "- ", look.Lost);
            WriteRuneStrip(card, RuneNames(worn, "No rune"), change.Length > 0 ? "Swap:" + change : "");
        }

        // The runes in "from" that "other" does not have, each with the sign in front.
        static string Unmatched(FittedRune[] from, FittedRune[] other, string sign, Color color)
        {
            string text = "";
            foreach (FittedRune fitted in from)
                if (!Array.Exists(other, o => ReferenceEquals(o.Rune, fitted.Rune))) text += "  " + Colored(sign + fitted.Rune.Name, color);
            return text;
        }

        // "Fire + Lightning", each name in its rune's colour.
        static string RuneNames(FittedRune[] runes, string none)
        {
            if (runes.Length == 0) return Colored(none, RuneCard.Current.None);
            string text = "";
            foreach (FittedRune fitted in runes) text += (text.Length > 0 ? " + " : "") + RuneName(fitted.Rune);
            return text;
        }

        static string RuneName(WeaponEffect rune)
        {
            return Colored(rune.Name, rune.TrailColor.A > 0f ? rune.TrailColor : Color.White);   // alpha 0 = it has no colour of its own
        }

        static string Colored(string text, Color color)
        {
            return "<color=#" + HexByte(color.R) + HexByte(color.G) + HexByte(color.B) + ">" + text + "</color>";
        }

        static string HexByte(float value) { return ((int)Math.Round(MechMath.Clamp01(value) * 255f)).ToString("X2"); }

        // explained: the runes to say more about, or null.
        void WriteRuneStrip(PartSwapWindow card, string main, string second, FittedRune[] explained = null)
        {
            RuneStrip strip = StripOf(card);
            if (strip == null) return;
            strip.Root.SetEnabled<UIRect>(true);
            strip.Main.Text = main;
            strip.Second.Text = second;
            // Without a second row the strip ends under the first. Its bottom edge stays where it is on the card.
            float missing = second.Length > 0 ? 0f : strip.SecondHeight, more = 0f;
            if (strip.Does != null)
            {
                int rows;
                strip.Does.Text = RuneTexts(explained ?? FittedRune.None, out rows);
                more = strip.DoesHeight * rows;
                strip.DoesRect.Position = new Vector2(strip.DoesRect.Position.X, strip.DoesTop - missing);
                strip.DoesRect.Size = new Vector2(strip.DoesRect.Size.X, more);
            }
            strip.Rect.Size = new Vector2(strip.Rect.Size.X, strip.FullHeight - missing + more);
        }

        void HideRuneStrip(PartSwapWindow card)
        {
            RuneStrip strip;
            if (runeStrips.TryGetValue(card, out strip) && strip.Root.IsAlive) strip.Root.SetEnabled<UIRect>(false);
        }

        // The card's strip, made the first time it is needed. Made here, so the scenes with a copy of the cards stay
        // as they are. Null when the prefab or the card's background is missing: the card then works without it.
        RuneStrip StripOf(PartSwapWindow card)
        {
            RuneStrip strip;
            if (runeStrips.TryGetValue(card, out strip) && strip.Root.IsAlive) return strip;
            Prefab prefab = RuneCard.Current.Strip;
            Entity back = card.Entity.FindChild("INTERACTABLE Background");
            if (prefab == null || back == null) return null;
            Entity root = prefab.Instantiate(back);
            if (root == null) return null;
            Entity main = root.FindChild("Rune Main"), second = root.FindChild("Rune Second"), does = root.FindChild("Rune Does");
            UIRect secondRect = second != null ? second.GetComponent<UIRect>() : null;
            strip = new RuneStrip
            {
                Root = root,
                Rect = root.GetComponent<UIRect>(),
                Main = main != null ? main.GetComponent<UIText>() : null,
                Second = second != null ? second.GetComponent<UIText>() : null,
                Does = does != null ? does.GetComponent<UIText>() : null,
                DoesRect = does != null ? does.GetComponent<UIRect>() : null
            };
            if (strip.Rect == null || strip.Main == null || strip.Second == null || secondRect == null)
            {
                Log.Warning("MechPlayer: the Rune Strip prefab needs a UIRect and the texts Rune Main and Rune Second.");
                Entity.Destroy(root);
                return null;
            }
            strip.FullHeight = strip.Rect.Size.Y;
            strip.SecondHeight = secondRect.Size.Y;
            if (strip.DoesRect == null) strip.Does = null;   // the names alone will do
            else { strip.DoesTop = strip.DoesRect.Position.Y; strip.DoesHeight = strip.DoesRect.Size.Y; }
            runeStrips[card] = strip;
            return strip;
        }
    }
}
