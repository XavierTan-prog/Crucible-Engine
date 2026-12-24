/*************************************************************************
* \file:         PlayerProgress.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          24 December 2026
* \version       1.0
* \brief         What the player has earned since the game was started: level
*                and EXP here, the runes on weapon types in
*                PlayerProgress.Runes.cs, the cards in PlayerProgress.Cards.cs.
*
* \details
*    A full EXP bar does not level up by itself: the player does it with a
*    key when there is time to read the cards (LevelHud.cs). Until then the
*    EXP keeps counting, so several levels can be saved up. One press takes
*    one level, and its card is chosen before the next can be taken.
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
*    the player back to level 1 without runes and boosts.
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
namespace Crucible.Scripts
{
    public static partial class PlayerProgress
    {
        static int madeAt;       // the Generation this progress belongs to
        static int level = 1, exp;
        static bool pickWaiting;

        public static int Level { get { DropOldPlay(); return level; } }
        /// <summary>EXP collected since the current level was taken. With a level ready it is at least what that one costs.</summary>
        public static int Exp { get { DropOldPlay(); return exp; } }
        /// <summary>A level was taken and its card is not chosen yet.</summary>
        public static bool PickWaiting { get { DropOldPlay(); return pickWaiting; } }
        public static bool AtHighestLevel { get { return Level >= LevelRules.Current.HighestLevel; } }

        /// <summary>Levels the collected EXP is enough for and the player has not taken yet.</summary>
        public static int LevelsReady
        {
            get
            {
                DropOldPlay();
                LevelRules rules = LevelRules.Current;
                int ready = 0, left = exp;
                while (level + ready < rules.HighestLevel && left >= rules.ExpToNext(level + ready)) left -= rules.ExpToNext(level + ready++);
                return ready;
            }
        }

        /// <summary>The highest level is reached, or saved up: more EXP would do nothing.</summary>
        public static bool NothingLeftToEarn { get { return Level + LevelsReady >= LevelRules.Current.HighestLevel; } }

        /// <summary>Adds EXP. What a full bar has too much counts towards the level after.</summary>
        public static void AddExp(int amount)
        {
            if (amount <= 0 || NothingLeftToEarn) return;
            int before = LevelsReady;
            exp += amount;
            if (LevelsReady > before) Log.Info("PlayerProgress: " + LevelsReady + " level(s) ready.");
        }

        /// <summary>The EXP for one more level, so the bar fills (the test key).</summary>
        public static void GiveLevel() { AddExp(LevelRules.Current.ExpToNext(Level + LevelsReady)); }

        /// <summary>Takes one level that is ready; its cards can be chosen from now. False if none is ready, or a card is still to be chosen.</summary>
        public static bool TakeLevel()
        {
            if (LevelsReady == 0 || pickWaiting) return false;
            exp -= LevelRules.Current.ExpToNext(level);
            level++;
            pickWaiting = true;
            Log.Info("PlayerProgress: level " + level + ".");
            return true;
        }

        /// <summary>Back to level 1, without runes and boosts.</summary>
        public static void StartOver()
        {
            madeAt = ScriptableObject.Generation;
            level = 1;
            exp = 0;
            pickWaiting = false;
            runes.Clear();
            ForgetCards();
        }

        static void DropOldPlay()
        {
            if (madeAt != ScriptableObject.Generation) StartOver();
        }
    }
}
