/*************************************************************************
* \file:         Passive.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          26 December 2026
* \version       1.0
* \brief         Unique passives: a strong bonus that comes with a real
*                downside. Each one is a data asset in Assets/Data/Passives.
*
* \details
*    Passive itself covers every passive that is only a list of stat changes
*    (Rapid, Heavy, Glass). For another one like that no code is needed: make
*    a new asset and fill in the list. Those that do something at a certain
*    moment have a class of their own below, with their numbers as fields.
*    A new asset turns up in the level-up cards by itself.
*
*    The text on the card is put together from the numbers (Describe), so a
*    changed number never leaves an old text behind.
*
*    Which ones the player wears is in PlayerProgress.Passives.cs. What they
*    do to the mech is carried out in MechPlayer.Passives.cs.
*
*    The assets are shared: keep no state in them. What has to be remembered
*    while one is worn is in WornPassive.
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Crucible.Scripts
{
    /// <summary>One slot: the passive in it and what it remembers.</summary>
    public sealed class WornPassive
    {
        public readonly Passive Passive;
        public WornPassive(Passive passive) { Passive = passive; }

        public float Until;                                      // Time.ElapsedTime: when its short effect ends
        public readonly List<Entity> Hit = new List<Entity>();   // the golems this dash has rammed

        // What it gives this frame on top of its Changes. Set back to 0 before every Update.
        public float Attack, Speed;   // percent
        public bool Active;           // its special moment is now: the display lights its name up
    }

    public class Passive : ScriptableObject
    {
        [Tooltip("Shown to the player, e.g. Rapid")] public string Name = "";
        [Tooltip("What it changes for as long as it is worn, the good and the bad")] public StatChange[] Changes = new StatChange[0];
        [Tooltip("On: nothing restores health while it is worn")] public bool NoHealing = false;

        /// <summary>A golem was defeated.</summary>
        public virtual void OnKill(WornPassive worn, float now) {}

        /// <summary>Every frame while the mech lives.</summary>
        public virtual void Update(MechPlayer mech, WornPassive worn, float now) {}

        /// <summary>What it does beyond Changes, in the card's words.</summary>
        protected virtual void AddLines(List<string> good, List<string> bad) {}

        /// <summary>The card's text: the good on the first line, the bad on the second.</summary>
        public string Describe()
        {
            var good = new List<string>();
            var bad = new List<string>();
            AddLines(good, bad);
            if (Changes != null)
                foreach (StatChange change in Changes)
                {
                    if (change == null || change.Amount == 0f) continue;
                    // A longer wait for the dash is the one stat where more is worse.
                    bool better = change.Amount > 0f != (change.Stat == MechStat.DashRecharge);
                    (better ? good : bad).Add(PlayerProgress.AmountText(change.Stat, change.Amount, change.Percent) + " " + StatName(change.Stat));
                }
            if (NoHealing) bad.Add("Nothing restores your health");
            string first = string.Join(", ", good.ToArray()), second = string.Join(", ", bad.ToArray());
            return first.Length > 0 && second.Length > 0 ? first + "\n" + second : first + second;
        }

        static string StatName(MechStat stat)
        {
            switch (stat)
            {
                case MechStat.MaxHealth:       return "max health";
                case MechStat.Attack:          return "damage";
                case MechStat.MoveSpeed:       return "speed";
                case MechStat.AbilityCooldown: return "ability cooldown";
                case MechStat.AbilityPower:    return "ability power";
                case MechStat.AbilityDuration: return "ability duration";
                case MechStat.PickupRange:     return "pickup range";
                case MechStat.AttackSpeed:     return "attack speed";
                case MechStat.DashRecharge:    return "dash recharge time";
                default:                       return stat.ToString();
            }
        }

        protected static string Num(float value) { return value.ToString("0.#", CultureInfo.InvariantCulture); }

        // ---------------------------------------------------------------- every passive there is

        static Passive[] all;
        static int loadedAt;

        /// <summary>Every passive asset, by file name.</summary>
        public static IList<Passive> All
        {
            get
            {
                if (all == null || loadedAt != Generation)
                {
                    loadedAt = Generation;
                    all = LoadAll<Passive>();
                }
                return all;
            }
        }
    }

    /// <summary>Last Stand: the less health, the more damage. Its downside is No Healing.</summary>
    public sealed class LastStandPassive : Passive
    {
        [Min(0f)] [Tooltip("The bonus just before the mech dies, %. At half health it is half of it, at full health nothing")] public float MostDamage = 100f;

        protected override void AddLines(List<string> good, List<string> bad) { good.Add("Up to +" + Num(MostDamage) + "% damage at low health"); }

        public override void Update(MechPlayer mech, WornPassive worn, float now)
        {
            float lost = 1f - mech.Health.Normalized;
            worn.Attack = MostDamage * lost;
            worn.Active = lost >= 0.5f;
        }
    }

    /// <summary>Momentum: a kill makes the mech faster for a while; standing still costs damage.</summary>
    public sealed class MomentumPassive : Passive
    {
        [Min(0f)] [Tooltip("Faster walking and running after a kill, %")] public float Speed = 40f;
        [Min(0f)] [Tooltip("For this long, seconds. Another kill starts it again, they don't add up")] public float Seconds = 4f;
        [Range(0f, 100f)] [Tooltip("Less damage while standing still, %")] public float LessDamage = 30f;
        [Min(0f)] [Tooltip("Standing still counts after this long, seconds, so turning round costs nothing")] public float StillAfter = 0.25f;

        protected override void AddLines(List<string> good, List<string> bad)
        {
            good.Add("+" + Num(Speed) + "% speed for " + Num(Seconds) + " s after a kill");
            bad.Add("-" + Num(LessDamage) + "% damage while standing still");
        }

        public override void OnKill(WornPassive worn, float now) { worn.Until = now + Seconds; }

        public override void Update(MechPlayer mech, WornPassive worn, float now)
        {
            worn.Active = now < worn.Until;
            if (worn.Active) worn.Speed = Speed;
            if (mech.StoodStillFor(now) > StillAfter) worn.Attack = -LessDamage;
        }
    }

    /// <summary>Ram: a dash damages the golems in its way and throws them aside. Its downside is in Changes.</summary>
    public sealed class RamPassive : Passive
    {
        [Min(0f)] [Tooltip("To every golem in the way, once for each dash. Damage bonuses count, as with a weapon")] public float Damage = 80f;
        [Min(0.5f)] [Tooltip("How far ahead of its middle the mech rams, metres. They are hit a little early so they are out of the way in time")] public float Reach = 3f;
        [Min(0.5f)] [Tooltip("How far to each side, metres")] public float HalfWidth = 1.8f;
        [Min(0f)] [Tooltip("How fast a golem that survives is thrown aside, m/s (22 at most)")] public float PushSpeed = 20f;
        [Min(0.05f)] [Tooltip("It slides for this long, seconds")] public float PushSeconds = 0.35f;

        protected override void AddLines(List<string> good, List<string> bad) { good.Add("Dashing into golems deals " + Num(Damage) + " damage"); }

        public override void Update(MechPlayer mech, WornPassive worn, float now)
        {
            worn.Active = mech.IsQuickBoosting;
            if (worn.Active) mech.RamGolems(this, worn.Hit);
            else worn.Hit.Clear();
        }
    }
}
