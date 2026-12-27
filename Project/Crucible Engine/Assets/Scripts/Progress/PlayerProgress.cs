/*************************************************************************
* \file:         PlayerProgress.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          24 December 2026
* \version       1.1
* \brief         What the player has earned since the game was started: level
*                and EXP here, the cards in PlayerProgress.Cards.cs, the
*                passives in PlayerProgress.Passives.cs.
*
* \details
*    A full EXP bar goes up a level at once and starts again with what was
*    left over, so no EXP is lost and the bar never stands still. Each level
*    gives one point. The player spends it with a key when there is time to
*    read the cards (LevelHud.cs): one point, one card. Points can be saved.
*
*    Every mission starts over at level 1, a retry after dying too: the mech
*    calls StartOver on its first frame (MechPlayer.Progress.cs). Being
*    static, all of it would otherwise stay until the game is closed, which
*    is what Level Rules gives with Restart Each Mission off.
*
*    Statics also survive Stop and Play in the Editor. Each Play must start
*    fresh, so every way in calls DropOldPlay first: it forgets everything
*    when ScriptableObject.Generation has changed, which the engine does at
*    each Play and not at a scene change (Core.cpp, m_dataAssetPlayState).
*
*    Not a bug: saving any data asset in the Editor (Level Rules, a rune)
*    while playing, or a script reload, changes Generation as well, and puts
*    the player back to level 1 without boosts.
*
* \history
*    -v1.0 First version.
*    -v1.1 Levels go up by themselves and give points; before, a full bar
*          waited for the key.
*    -v1.2 Unique passives.
*    -v1.3 No runes here any more: weapons have them (MechPlayer.Progress.cs).
*    -v1.4 The golem's own rune slot (PlayerProgress.RuneSlot.cs).
*
**************************************************************************/
namespace Crucible.Scripts
{
    public static partial class PlayerProgress
    {
        static int madeAt;       // the Generation this progress belongs to
        static int level = 1, exp, points;

        public static int Level { get { DropOldPlay(); return level; } }
        /// <summary>EXP collected since the last level: always less than the next one costs, and 0 at the highest.</summary>
        public static int Exp { get { DropOldPlay(); return exp; } }
        /// <summary>Levels whose card is not chosen yet. Choose spends one.</summary>
        public static int Points { get { DropOldPlay(); return points; } }
        /// <summary>The level the next card is for: the oldest one without a card. Only means something with points.</summary>
        public static int CardLevel { get { return Level - Points + 1; } }
        /// <summary>More EXP does nothing from here on.</summary>
        public static bool AtHighestLevel { get { return Level >= LevelRules.Current.HighestLevel; } }

        /// <summary>Adds EXP. A full bar gives a level and a point, and what is left counts towards the next, also over several levels.</summary>
        public static void AddExp(int amount)
        {
            if (amount <= 0 || AtHighestLevel) return;
            LevelRules rules = LevelRules.Current;
            exp += amount;
            while (level < rules.HighestLevel && exp >= rules.ExpToNext(level))
            {
                exp -= rules.ExpToNext(level);
                level++;
                points++;
                Log.Info("PlayerProgress: level " + level + ", " + points + " point(s).");
            }
            if (AtHighestLevel) exp = 0;   // there is no next level it could count towards
        }

        /// <summary>The EXP a whole level costs, so there is one more (the test key).</summary>
        public static void GiveLevel() { AddExp(LevelRules.Current.ExpToNext(Level)); }

        /// <summary>Back to level 1, without boosts, passives and a rune in the golem's slot.</summary>
        public static void StartOver()
        {
            madeAt = ScriptableObject.Generation;
            level = 1;
            exp = 0;
            points = 0;
            ForgetCards();
            ForgetPassives();
            ForgetSlotRune();
        }

        static void DropOldPlay()
        {
            if (madeAt != ScriptableObject.Generation) StartOver();
        }
    }
}
