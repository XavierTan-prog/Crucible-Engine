/*************************************************************************
* \file:         PlayerProgress.Cards.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          24 December 2026
* \version       1.0
* \brief         PlayerProgress, part: the three cards of a level up, and what
*                the chosen one gives.
*
* \details
*    The first and the last card are boosts. The one between is a unique
*    passive as long as a slot is free, and after that a boost or a passive.
*    No card comes twice. If the boosts run out, passives take their places.
*    If less than three cards are left to offer, one Repair card is added,
*    unless a passive stops all healing.
*
*    A passive with every slot full takes a second step: Choose keeps its
*    card (Replacing), the cards are then the worn passives, and the next
*    Choose names the one that goes. Only that spends the point. StopReplacing
*    goes back to the cards as they were.
*
*    Runes are not on the cards (PlayerProgress.Runes.cs).
*
*    The cards of a point are drawn once and stay until one is chosen, or
*    closing the menu would be a free way to draw again.
*
*    The cards of the last choice are kept (LastCards) with the one that was
*    taken, so the menu has something to show without a point.
*
*    Boosts reach the mech through MechStats, under the name "levels".
*
* \history
*    -v1.0 First version.
*    -v1.1 Unique passives, and the step that picks which one to replace.
*    -v1.2 No runes and no ranks on the cards.
*    -v1.3 The cards of the last choice stay readable.
*    -v1.4 A boost card says which level it leads to.
*
**************************************************************************/
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Crucible.Scripts
{
    public enum UpgradeKind { Boost, Repair, Passive }

    /// <summary>One card on offer. Title and Detail are what the player reads.</summary>
    public sealed class UpgradeCard
    {
        public UpgradeKind Kind;
        public string Title = "", Detail = "";
        public Boost Boost;          // Boost
        public Passive Passive;      // Passive
    }

    public static partial class PlayerProgress
    {
        public const int CardCount = 3;
        const string StatSource = "levels";

        static readonly Random random = new Random();
        static readonly List<UpgradeCard> cards = new List<UpgradeCard>();   // on offer now; empty = none drawn yet
        static readonly Dictionary<string, int> boostsTaken = new Dictionary<string, int>();

        static readonly List<UpgradeCard> wornCards = new List<UpgradeCard>();   // on offer instead while replacing
        static UpgradeCard replacing;
        static readonly List<UpgradeCard> lastCards = new List<UpgradeCard>();

        /// <summary>The cards of the last choice, to look at; empty before the first one.</summary>
        public static IList<UpgradeCard> LastCards { get { DropOldPlay(); return lastCards; } }
        /// <summary>Which of LastCards was taken, and the level it was for.</summary>
        public static int LastTaken { get; private set; }
        public static int LastLevel { get; private set; }

        /// <summary>The passive that waits for the player to pick which worn one it replaces, or null.</summary>
        public static UpgradeCard Replacing { get { DropOldPlay(); return replacing; } }

        /// <summary>Back to the cards it was chosen from. The point is still there.</summary>
        public static void StopReplacing() { replacing = null; wornCards.Clear(); }

        /// <summary>The cards to choose from now, at most CardCount; empty without a point.</summary>
        public static IList<UpgradeCard> CardsFor(MechPlayer mech)
        {
            DropOldPlay();
            if (points > 0 && cards.Count == 0 && mech != null) DrawCards();
            return replacing != null ? wornCards : cards;
        }

        /// <summary>
        /// Takes the card at option (0, 1 or 2) and spends a point. False if there is no such card, or if it is a
        /// passive without a free slot: then CardsFor gives the worn ones, and the next call picks the one that goes.
        /// </summary>
        public static bool Choose(int option, MechPlayer mech)
        {
            DropOldPlay();
            if (mech == null || points <= 0 || option < 0 || option >= (replacing != null ? wornCards : cards).Count) return false;
            UpgradeCard card = replacing ?? cards[option];
            if (card.Kind == UpgradeKind.Passive && replacing == null && !HasFreeSlot)
            {
                foreach (WornPassive one in worn) wornCards.Add(PassiveCard(one.Passive));
                replacing = card;
                return false;
            }
            int slot = replacing != null ? option : worn.Count;
            StopReplacing();
            lastCards.Clear();
            lastCards.AddRange(cards);
            LastTaken = cards.IndexOf(card);
            LastLevel = CardLevel;
            cards.Clear();
            points--;
            Log.Info("PlayerProgress: chose " + card.Title + ".");
            switch (card.Kind)
            {
                case UpgradeKind.Boost: TakeBoost(card.Boost); break;
                case UpgradeKind.Passive: Wear(card.Passive, slot); break;
                default: mech.Health.Heal(mech.Health.Maximum * LevelRules.Current.RepairPercent / 100f); break;
            }
            return true;
        }

        // ---------------------------------------------------------------- drawing

        static void DrawCards()
        {
            List<UpgradeCard> passiveCards = PassiveCards(), either = BoostCards();
            UpgradeCard first = Draw(either), last = Draw(either);   // the boosts are drawn before the middle card, so it cannot be the same
            if (first != null) cards.Add(first);
            if (HasFreeSlot && passiveCards.Count > 0) cards.Add(Draw(passiveCards));
            either.AddRange(passiveCards);                         // places that are still empty: whatever is left
            int before = last != null ? CardCount - 1 : CardCount;
            while (cards.Count < before && either.Count > 0) cards.Add(Draw(either));
            if (last != null) cards.Add(last);
            if (cards.Count < CardCount && (!NoHealing || cards.Count == 0)) cards.Add(RepairCard());

            string all = "";
            foreach (UpgradeCard card in cards) all += (all.Length > 0 ? " | " : "") + card.Title;
            Log.Info("PlayerProgress: cards: " + all + ".");
        }

        // Takes a random card out of the list; null if it is empty.
        static UpgradeCard Draw(List<UpgradeCard> from)
        {
            if (from.Count == 0) return null;
            int i = random.Next(from.Count);
            UpgradeCard card = from[i];
            from.RemoveAt(i);
            return card;
        }

        // Every boost that has not been taken as often as it can be.
        static List<UpgradeCard> BoostCards()
        {
            var list = new List<UpgradeCard>();
            Boost[] boosts = LevelRules.Current.Boosts;
            if (boosts == null) return list;
            foreach (Boost boost in boosts)
            {
                if (boost == null || string.IsNullOrEmpty(boost.Name) || TimesTaken(boost) >= boost.Most) continue;
                list.Add(new UpgradeCard
                {
                    Kind = UpgradeKind.Boost, Boost = boost,
                    Title = boost.Name.ToUpperInvariant(),
                    Detail = (boost.Description ?? "").Replace("{0}", AmountText(boost.Stat, boost.Amount, boost.Percent))
                           + "\n" + LevelStep(TimesTaken(boost), boost.Most)
                });
            }
            return list;
        }

        // From the level the player has to the one the card gives. "5/5" would read as a boost that is already full.
        // "->" because the fonts only hold ASCII, and on a line of its own: the title shares its row with PURCHASED.
        static string LevelStep(int taken, int most)
        {
            return "Level " + taken + " -> " + (taken + 1) + (taken + 1 >= most ? " (highest)" : "");
        }

        // "+10%", or "+134" for health: part units are scaled by the balance, and the player sees the scaled number.
        public static string AmountText(MechStat stat, float amount, bool percent)
        {
            if (stat == MechStat.MaxHealth && !percent) amount *= GameBalance.Current.PlayerHealthMultiplier;
            return (amount >= 0f ? "+" : "") + Math.Round(amount, amount >= 20f ? 0 : 1).ToString(CultureInfo.InvariantCulture) + (percent ? "%" : "");
        }

        static UpgradeCard RepairCard()
        {
            return new UpgradeCard
            {
                Kind = UpgradeKind.Repair, Title = "REPAIR",
                Detail = "Heals " + Math.Round(LevelRules.Current.RepairPercent).ToString(CultureInfo.InvariantCulture) + "% of your health"
            };
        }

        // ---------------------------------------------------------------- boosts taken

        static int TimesTaken(Boost boost)
        {
            int times;
            return boostsTaken.TryGetValue(boost.Name, out times) ? times : 0;
        }

        // The whole list again each time: MechStats replaces what a source gave before.
        static void TakeBoost(Boost taken)
        {
            boostsTaken[taken.Name] = TimesTaken(taken) + 1;
            var changes = new List<StatChange>();
            foreach (Boost boost in LevelRules.Current.Boosts)
                if (boost != null && !string.IsNullOrEmpty(boost.Name) && TimesTaken(boost) > 0)
                    changes.Add(new StatChange(boost.Stat, boost.Amount * TimesTaken(boost), boost.Percent));
            MechStats.Set(StatSource, changes);
        }

        static void ForgetCards()
        {
            cards.Clear();
            lastCards.Clear();
            StopReplacing();
            boostsTaken.Clear();
            MechStats.Clear(StatSource);
        }
    }
}
