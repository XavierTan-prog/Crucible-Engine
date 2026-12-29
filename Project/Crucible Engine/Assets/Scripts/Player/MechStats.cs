/*************************************************************************
* \file:         MechStats.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          24 December 2026
* \version       1.0
* \brief         One place that adds up every bonus to the mech's stats, so
*                levels, a torso tree or anything later can each give some
*                without knowing about the others.
*
* \details
*    A source hands in its whole list of bonuses under its own name:
*
*        MechStats.Set("levels", changes);     // replaces what "levels" gave before
*        MechStats.Clear("levels");            // and takes it all away
*
*    and whoever owns a number asks for it with every bonus on top:
*
*        float speed = MechStats.Apply(MechStat.MoveSpeed, baseSpeed);
*
*    The sum is (base + every flat amount) x (1 + every percent / 100).
*    Percents add up and do not multiply each other: two +5% make +10%, so
*    many small bonuses stay easy to predict. With no source set the answer
*    is exactly the base.
*
*    A source set with multiply is the exception: each of its percents is a
*    factor of its own on top of that sum. The passives use it, so that the
*    good side of one never cancels the bad side of another: +100% and -35%
*    make x 2 x 0.65 = x 1.3, not +65%.
*
*    Setting a source replaces its old list instead of adding to it. That
*    way a source can never count twice, whatever order things happen in.
*
*    Unreal's Gameplay Ability System works like this (attributes with
*    modifiers by source). Unity has nothing built in.
*
*    AbilityCooldown, AbilityPower and AbilityDuration are in the list for
*    the torso trees, and nothing reads them yet. PickupRange is how close
*    EXP on the ground must be (ExpShards.cs). AttackSpeed and DashRecharge
*    (the wait after a dash: more is slower) are read in
*    MechPlayer.Passives.cs. New stats go at the END of the list: assets save
*    them by number.
*
*    A factor that changes from frame to frame goes in with SetLive. It
*    leaves Version alone, since a new Version works out the whole loadout
*    again.
*
*    It is static, so the bonuses survive a scene change; a source that
*    should end with the mission clears itself (PlayerProgress.StartOver).
*    Statics also survive Stop and Play in the Editor, which they
*    must not, so everything is dropped when ScriptableObject.Generation
*    changes: the engine changes it at each Play, not at a scene change.
*    It also changes when a data asset is saved in the Editor or scripts
*    reload, so doing that while playing drops the bonuses too.
*
* \history
*    -v1.0 First version.
*    -v1.1 Attack speed and dash recharge, and bonuses that change all the time.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    /// <summary>What a bonus can change.</summary>
    public enum MechStat { MaxHealth, Attack, MoveSpeed, AbilityCooldown, AbilityPower, AbilityDuration, PickupRange, AttackSpeed, DashRecharge }

    /// <summary>One bonus: +10 health, +5% attack.</summary>
    [Serializable]
    public sealed class StatChange
    {
        [Tooltip("What it changes")] public MechStat Stat;
        [Tooltip("How much, in the stat's own unit or in percent. Below 0 = less")] public float Amount;
        [Tooltip("On: Amount is a percentage. Off: it is added as it is")] public bool Percent;

        public StatChange() {}   // the engine makes one before it fills in the fields
        public StatChange(MechStat stat, float amount, bool percent) { Stat = stat; Amount = amount; Percent = percent; }
    }

    public static class MechStats
    {
        sealed class Source
        {
            public string Name;
            public bool Multiply;    // each percent is a factor of its own
            public readonly List<StatChange> Changes = new List<StatChange>();
        }

        sealed class LiveBonus
        {
            public string Source;
            public MechStat Stat;
            public float Factor;
        }

        static readonly List<Source> sources = new List<Source>();   // a handful at most, so a plain list is quick enough
        static readonly List<LiveBonus> live = new List<LiveBonus>();
        static int version = 1;
        static int madeAt;       // the Generation these bonuses belong to

        /// <summary>Changes with every Set and Clear, so whoever keeps a result knows when to ask again.</summary>
        public static int Version { get { DropOldPlay(); return version; } }

        /// <summary>Replaces everything this source gave with these changes. The other sources are untouched. multiply: its percents are factors and are not added up.</summary>
        public static void Set(string source, IList<StatChange> changes, bool multiply = false)
        {
            DropOldPlay();
            Source entry = Find(source);
            if (entry == null) { entry = new Source { Name = source }; sources.Add(entry); }
            entry.Multiply = multiply;
            entry.Changes.Clear();
            if (changes != null)
                foreach (StatChange change in changes)
                {
                    if (change == null || !MechMath.Finite(change.Amount)) continue;   // one broken number would spoil the whole sum
                    if (change.Stat == MechStat.Attack && !change.Percent)
                    {
                        // Attack is a multiplier on every weapon. A flat +5 would be +55% on a Minigun bullet and +3% on a Mace.
                        Log.Warning("MechStats: '" + source + "' gives a flat Attack bonus. Only a percentage works there; ignored.");
                        continue;
                    }
                    entry.Changes.Add(change);
                }
            version++;
        }

        /// <summary>Takes away everything this source gave.</summary>
        public static void Clear(string source)
        {
            DropOldPlay();
            Source entry = Find(source);
            if (entry == null) return;
            sources.Remove(entry);
            version++;
        }

        /// <summary>A factor that is set again every frame; 1 = no change. For stats that are read when they are needed: attack.</summary>
        public static void SetLive(string source, MechStat stat, float factor)
        {
            DropOldPlay();
            if (!MechMath.Finite(factor)) factor = 1f;
            foreach (LiveBonus bonus in live)
                if (bonus.Stat == stat && bonus.Source == source) { bonus.Factor = factor; return; }
            live.Add(new LiveBonus { Source = source, Stat = stat, Factor = factor });
        }

        /// <summary>The value with every source's bonuses: (baseValue + flat) x (1 + percent / 100) x the factors, never below 0.</summary>
        public static float Apply(MechStat stat, float baseValue)
        {
            DropOldPlay();
            float flat = 0f, percent = 0f, factor = 1f;
            foreach (Source source in sources)
                foreach (StatChange change in source.Changes)
                {
                    if (change.Stat != stat) continue;
                    if (!change.Percent) flat += change.Amount;
                    else if (source.Multiply) factor *= Math.Max(0f, 1f + change.Amount / 100f);
                    else percent += change.Amount;
                }
            foreach (LiveBonus bonus in live) if (bonus.Stat == stat) factor *= Math.Max(0f, bonus.Factor);
            return Math.Max(0f, (baseValue + flat) * (1f + percent / 100f) * factor);
        }

        static Source Find(string name)
        {
            foreach (Source source in sources) if (source.Name == name) return source;
            return null;
        }

        // A new Play starts with no bonuses (see the header).
        static void DropOldPlay()
        {
            int generation = ScriptableObject.Generation;
            if (madeAt == generation) return;
            madeAt = generation;
            sources.Clear();
            live.Clear();
            version++;
        }
    }
}
