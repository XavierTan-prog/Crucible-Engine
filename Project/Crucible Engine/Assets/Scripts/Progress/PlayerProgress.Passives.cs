/*************************************************************************
* \file:         PlayerProgress.Passives.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          26 December 2026
* \version       1.0
* \brief         PlayerProgress, part: the unique passives the player wears.
*
* \details
*    All slots are open from the start; Level Rules has their number. With a
*    free slot a chosen card goes straight in. With all of them full the
*    choice has a second step: the menu shows the worn ones and the player
*    picks the one that goes (PlayerProgress.Cards.cs). It is lost, but its
*    card can come up again.
*
*    Their fixed stat changes go to MechStats under the name "passives", where
*    they multiply: no passive cancels out the downside of another. What
*    changes from moment to moment is worked out in MechPlayer.Passives.cs.
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public static partial class PlayerProgress
    {
        const string PassiveSource = "passives";

        static readonly List<WornPassive> worn = new List<WornPassive>();
        static int wornVersion = 1;

        /// <summary>The passives in the slots, in their order. Shorter than the number of slots while some are free.</summary>
        public static IList<WornPassive> Worn { get { DropOldPlay(); return worn; } }

        /// <summary>Changes whenever a passive comes or goes.</summary>
        public static int WornVersion { get { DropOldPlay(); return wornVersion; } }

        /// <summary>The menu shows the ones to replace on its cards, so there can't be more slots than cards.</summary>
        public static int PassiveSlots { get { return Math.Max(0, Math.Min(CardCount, LevelRules.Current.PassiveSlots)); } }

        public static bool HasFreeSlot { get { return Worn.Count < PassiveSlots; } }

        /// <summary>A worn passive stops everything that restores health.</summary>
        public static bool NoHealing
        {
            get
            {
                foreach (WornPassive one in Worn) if (one.Passive.NoHealing) return true;
                return false;
            }
        }

        /// <summary>Puts a passive into this slot. The one in it is lost. A slot past the last takes the next free one.</summary>
        static void Wear(Passive passive, int slot)
        {
            var fresh = new WornPassive(passive);
            string instead = "";
            if (slot < worn.Count) { instead = " in place of " + worn[slot].Passive.Name; worn[slot] = fresh; }
            else worn.Add(fresh);
            Log.Info("PlayerProgress: wears " + passive.Name + instead + ".");
            PassivesChanged();
        }

        /// <summary>The test key: only the next passive of the list, and none after the last.</summary>
        public static void TryNextPassive()
        {
            DropOldPlay();
            IList<Passive> all = Passive.All;
            int next = worn.Count > 0 ? all.IndexOf(worn[0].Passive) + 1 : 0;
            worn.Clear();
            StopReplacing();
            cards.Clear();   // a card on offer may be the one that is worn now
            if (next < all.Count) Wear(all[next], 0);
            else { Log.Info("PlayerProgress: no passive."); PassivesChanged(); }
        }

        static void ForgetPassives()
        {
            worn.Clear();
            PassivesChanged();
        }

        static void PassivesChanged()
        {
            wornVersion++;
            var changes = new List<StatChange>();
            foreach (WornPassive one in worn) if (one.Passive.Changes != null) changes.AddRange(one.Passive.Changes);
            MechStats.Set(PassiveSource, changes, true);
        }

        static bool IsWorn(Passive passive)
        {
            foreach (WornPassive one in worn) if (one.Passive == passive) return true;
            return false;
        }

        // Every passive that is not worn.
        static List<UpgradeCard> PassiveCards()
        {
            var list = new List<UpgradeCard>();
            if (PassiveSlots == 0) return list;
            foreach (Passive passive in Passive.All)
                if (passive != null && !string.IsNullOrEmpty(passive.Name) && !IsWorn(passive)) list.Add(PassiveCard(passive));
            return list;
        }

        static UpgradeCard PassiveCard(Passive passive)
        {
            return new UpgradeCard { Kind = UpgradeKind.Passive, Passive = passive, Title = passive.Name.ToUpperInvariant(), Detail = passive.Describe() };
        }
    }
}
