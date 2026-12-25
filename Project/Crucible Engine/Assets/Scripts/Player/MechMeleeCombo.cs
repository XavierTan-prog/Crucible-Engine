/*************************************************************************
* \file:         MechMeleeCombo.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          24 December 2026
* \version       1.1
* \brief         What a click does with a melee weapon on both arms: the rules
*                only (MechPlayer.DualMelee.cs plays what comes out).
*
* \details
*    Two weapons of the same type (Twin): either button carries the combo on.
*    The first click picks the arm that leads. Two maces: the arms then take
*    turns. Two swords: the combo has steps (twinSteps), and each step's move
*    says itself which arm hits, counted from the one that leads.
*
*    Two different ones (Mixed): each arm has its own weapon's swings, as with
*    one weapon. After FinisherAfter swings with one arm, a click with the
*    other arm is the finisher. Which finisher goes by the weapon that started,
*    not by the hand it is in.
*
*    A button that is held down repeats, but it never starts a mixed finisher:
*    with both held, the player did not ask for one.
*
*    A combo that ends (its last step, or a finisher) starts again from 0.
*
*    Peek says what a click would do and changes nothing, so the HUD can ask
*    too. Take does it. Undo takes back the last Take: a dash cut that swing
*    before it hit anything, so its step is not used up.
*
*    Nothing here calls the engine, so it can be run and tested by itself.
*
* \history
*    -v1.0 First version.
*    -v1.1 A twin combo with steps leaves the arms to its moves.
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    public enum MeleePair { None, Twin, Mixed }

    /// <summary>What one click does.</summary>
    public struct MeleeStep
    {
        public int Arm;            // the arm that strikes, 0 left, 1 right; for a move of the pair, the one its hits are counted from (Lead)
        public int Count;          // swings of this combo before this one
        public int Swing;          // Mixed: which of the weapon's own swings (1, 2, 3). 0 = a move of the pair
        public bool Finisher;      // it ends the combo with a move of its own
        public int First;          // the arm that started the combo
        public bool Last;          // the next click starts a new combo
    }

    public sealed class MechMeleeCombo
    {
        struct Run
        {
            public bool Going;
            public int First, Count, Swing;     // the arm that started, swings done, the last own swing
            public float Until;                 // the next click must be accepted before this
        }

        Run run, before;                        // before: as it was when the last step was taken (Undo)

        /// <summary>A combo is going and has not run out.</summary>
        public bool IsGoing(float now) { return run.Going && now <= run.Until; }

        /// <summary>
        /// What a click with this arm would do now. pair: what the two arms hold. firstKind: the clicked arm's
        /// weapon (MechAnimation.WeaponKind). twinSteps: how many steps the twin combo has, 0 = it has no end.
        /// </summary>
        public MeleeStep Peek(MeleePair pair, int arm, int kind, int twinSteps, int finisherAfter, float now)
        {
            bool going = IsGoing(now);
            MeleeStep step = new MeleeStep { Arm = arm, First = arm };
            if (pair == MeleePair.Twin)
            {
                if (going) { step.Count = run.Count; step.First = run.First; }
                step.Arm = twinSteps > 0 || step.Count % 2 == 0 ? step.First : 1 - step.First;
                step.Last = twinSteps > 0 && step.Count >= twinSteps - 1;
                step.Finisher = step.Last;
                return step;
            }
            if (pair == MeleePair.Mixed && going && run.First != arm && run.Count >= Math.Max(1, finisherAfter))
            {
                step.Arm = step.First = run.First;
                step.Count = run.Count;
                step.Finisher = step.Last = true;
                return step;
            }
            bool same = going && run.First == arm;
            step.Count = same ? run.Count : 0;
            step.Swing = same ? NextSwing(kind, run.Swing) : 1;
            return step;
        }

        /// <summary>The step begins. It can be followed up until `until`.</summary>
        public void Take(MeleeStep step, float until)
        {
            before = step.Count > 0 ? run : new Run();   // a combo that had run out stays gone
            run = new Run { Going = !step.Last, First = step.First, Count = step.Count + 1, Swing = step.Swing, Until = until };
        }

        /// <summary>The last step was cut before it hit: a click does that step again.</summary>
        public void Undo() { run = before; }

        /// <summary>The combo going now can be followed up until `until`. One that has ended stays ended.</summary>
        public void KeepUntil(float until) { if (run.Going) run.Until = until; }

        /// <summary>The next click starts a new combo.</summary>
        public void Reset() { run = before = new Run(); }

        /// <summary>One weapon by itself: sword 1, 2, 3, 1, ...; mace slam 1, 2, 1-chained (3), 2, ...</summary>
        public static int NextSwing(int kind, int swing)
        {
            return kind == MechAnimation.Mace ? (swing == 2 ? 3 : 2) : swing % 3 + 1;
        }
    }
}
