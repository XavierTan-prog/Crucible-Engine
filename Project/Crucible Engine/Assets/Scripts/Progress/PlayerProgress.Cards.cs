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
*    The first card is a rune whenever one can be offered, the last a boost.
*    The one between is a unique passive as long as a slot is free, and after
*    that anything. No card comes twice. If less than three are left to
*    offer, one Repair card is added, unless a passive stops all healing.
*
*    A passive with every slot full takes a second step: Choose keeps its
*    card (Replacing), the cards are then the worn passives, and the next
*    Choose names the one that goes. Only that spends the point. StopReplacing
*    goes back to the cards as they were.
*
*    Runes are only offered for the weapons the mech holds when the cards
*    are drawn. A weapon type that has a rune is offered that same rune one
*    rank higher, never another one, so a choice is not lost by accident.
*
*    The cards of a point are drawn once and stay until one is chosen. If they followed
*    the loadout, swapping parts would be a free way to draw again.
*
*    Boosts reach the mech through MechStats, under the name "levels".
*
* \history
*    -v1.0 First version.
*    -v1.1 Unique passives, and the step that picks which one to replace.
*
**************************************************************************/
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Crucible.Scripts
{
    public enum UpgradeKind { Rune, Boost, Repair, Passive }

    /// <summary>One card on offer. Title and Detail are what the player reads.</summary>
    public sealed class UpgradeCard
    {
        public UpgradeKind Kind;
        public string Title = "", Detail = "";
        public WeaponEffect Rune;    // Rune: which one, on which weapon type, at which rank
        public string PartId;
        public int Rank;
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

        /// <summary>The passive that waits for the player to pick which worn one it replaces, or null.</summary>
        public static UpgradeCard Replacing { get { DropOldPlay(); return replacing; } }

        /// <summary>Back to the cards it was chosen from. The point is still there.</summary>
        public static void StopReplacing() { replacing = null; wornCards.Clear(); }

        /// <summary>The cards to choose from now, at most CardCount; empty without a point.</summary>
        public static IList<UpgradeCard> CardsFor(MechPlayer mech)
        {
            DropOldPlay();
            if (points > 0 && cards.Count == 0 && mech != null) DrawCards(mech);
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
            cards.Clear();
            points--;
            Log.Info("PlayerProgress: chose " + card.Title + ".");
            switch (card.Kind)
            {
                case UpgradeKind.Rune: SetRune(card.PartId, card.Rune, card.Rank); break;
                case UpgradeKind.Boost: TakeBoost(card.Boost); break;
                case UpgradeKind.Passive: Wear(card.Passive, slot); break;
                default: mech.Health.Heal(mech.Health.Maximum * LevelRules.Current.RepairPercent / 100f); break;
            }
            return true;
        }

        // ---------------------------------------------------------------- drawing

        static void DrawCards(MechPlayer mech)
        {
            List<UpgradeCard> runeCards = RuneCards(mech), passiveCards = PassiveCards(), either = BoostCards();
            UpgradeCard last = Draw(either);                       // the boost is drawn first, so the middle card cannot be the same
            if (runeCards.Count > 0) cards.Add(Draw(runeCards));
            if (HasFreeSlot && passiveCards.Count > 0) cards.Add(Draw(passiveCards));
            either.AddRange(runeCards);                            // the middle: whatever is left of everything
            either.AddRange(passiveCards);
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

        // Every rune the held weapons can still get.
        static List<UpgradeCard> RuneCards(MechPlayer mech)
        {
            var list = new List<UpgradeCard>();
            var seen = new List<string>();   // two Maces are one weapon type
            foreach (MechSocket socket in MechLoadout.WeaponSockets)
            {
                PartData part = mech.EquippedPart(socket);
                // A rune does a share of the weapon's damage, so it would do nothing on one without any (the Shield).
                if (part == null || !part.IsWeapon || !(part.Damage > 0f) || string.IsNullOrEmpty(part.Id)) continue;
                string id = part.Id.ToLowerInvariant();
                if (seen.Contains(id)) continue;
                seen.Add(id);

                WeaponEffect owned = RuneOf(part.Id);
                if (owned != null)
                {
                    int next = RankOf(part.Id) + 1;
                    if (next <= LevelRules.Current.MostRuneRank) list.Add(RuneCard(owned, part, next));
                }
                else foreach (WeaponEffect rune in WeaponEffect.All) if (rune != null) list.Add(RuneCard(rune, part, 1));
            }
            return list;
        }

        static UpgradeCard RuneCard(WeaponEffect rune, PartData part, int rank)
        {
            string weapon = (part.Base ?? part).Name;   // a looted part's own name can be longer; the rune is for all of its type
            return new UpgradeCard
            {
                Kind = UpgradeKind.Rune, Rune = rune, PartId = part.Id, Rank = rank,
                Title = (rune.Name + " " + (string.IsNullOrEmpty(weapon) ? part.Id : weapon)).ToUpperInvariant() + (rank > 1 ? "  RANK " + rank : ""),
                Detail = rank > 1 ? "The same rune, stronger" : rune.Description
            };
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
                    Title = boost.Name.ToUpperInvariant() + "  " + (TimesTaken(boost) + 1) + "/" + boost.Most,
                    Detail = (boost.Description ?? "").Replace("{0}", AmountText(boost.Stat, boost.Amount, boost.Percent))
                });
            }
            return list;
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
            StopReplacing();
            boostsTaken.Clear();
            MechStats.Clear(StatSource);
        }
    }
}
