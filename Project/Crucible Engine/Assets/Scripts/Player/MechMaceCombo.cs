/*************************************************************************
* \file:         MechMaceCombo.cs
* \date          16 December 2026
* \version       1.0
* \brief         The timeline of the Spinner's mace combo, as its clips
*                play it (MechPlayer, MechBodyAnimation.cs).
*
* \details
*    The combo is one Start clip and then a Hit clip that loops for as long
*    as attacks keep coming, with one hit in each (AC_TORSO_Spinner and
*    AC_ARM_CrystalMace: MaceSpin_Start 42 frames with its hit on 30,
*    MaceSpin_Hit 30 frames with its hit on 20, MaceSpin_End 28; 30 fps;
*    the looping Hit state plays at ChainSpeed, 1.2 x, since 20 Dec 2026).
*    A script cannot ask the animator where it is, so this keeps the same
*    timeline: every hit is given the time its clip strikes, counted from
*    the moment the combo started and never from the moment a button was
*    pressed, so nothing adds up from one hit to the next.
*
*    All times are on the caller's clock. MechPlayer gives it the clock that
*    stops while a hit stop holds the mech's animations, so the timeline and
*    the clips stop and go together.
*
*    Nothing here calls the engine, so it can be run and tested by itself.
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    public sealed class MechMaceCombo
    {
        // Every mace attack after the first of a chain plays this much faster (20 Dec 2026): here the looping
        // MaceSpin_Hit, and the Specialist's slam 2 and chained slam 1 (MechBodyAnimation.MoveTiming). The
        // controllers hold the same number as their states' speed (Tools/make_controllers.py,
        // MACE_CHAIN_SPEED): change the two together, or the hits land off the clips.
        public const float ChainSpeed   = 1.2f;
        public const float StartSeconds = 42f / 30f;   // MaceSpin_Start
        public const float StartHit     = 30f / 30f;   // its hit frame
        public const float LoopSeconds  = 30f / 30f / ChainSpeed;   // MaceSpin_Hit, once round
        public const float LoopHit      = 20f / 30f / ChainSpeed;   // its hit frame
        public const float EndSeconds   = 28f / 30f;   // MaceSpin_End
        public const float RestFade     = 0.15f;       // MaceSpin_End's blend back to Idle
        // The next attack may be asked for from one frame after a hit lands...
        public const float AcceptAfterHit = 1f / 30f;
        // ...and must have come this long before the clip in play ends: the animator decides at the
        // clip's end whether to loop again, and it has to be told (AttackHeld) before it gets there.
        public const float DecideBefore = 0.035f;

        float start;
        int given;   // hits handed out so far

        /// <summary>A combo is under way.</summary>
        public bool Running { get; private set; }

        /// <summary>Hits handed out so far in this combo.</summary>
        public int HitsGiven { get { return given; } }

        /// <summary>The combo starts now: its Start clip begins.</summary>
        public void Begin(float clock)
        {
            start = clock;
            given = 0;
            Running = true;
        }

        /// <summary>The combo is over (let go, or cut off).</summary>
        public void Stop() { Running = false; }

        /// <summary>When hit number n strikes: 0 is the Start clip's, 1 the first loop's, and so on.</summary>
        public float HitTime(int n)
        {
            return n <= 0 ? start + StartHit : start + StartSeconds + (n - 1) * LoopSeconds + LoopHit;
        }

        /// <summary>When the clip that hit number n is in ends (the Start clip, or that turn of the loop).</summary>
        public float ClipEnd(int n)
        {
            return n <= 0 ? start + StartSeconds : start + StartSeconds + n * LoopSeconds;
        }

        /// <summary>
        /// An attack was accepted at <paramref name="clock"/>: returns when its hit strikes. It is
        /// given the next hit of the timeline that has not been handed out and is still to come.
        /// </summary>
        public float AcceptHit(float clock)
        {
            int n = given;
            while (HitTime(n) < clock - 1e-4f) n++;   // asked for after that one struck: the next the clips play
            given = n + 1;
            return HitTime(n);
        }

        /// <summary>From when the next attack may be accepted (a held button, or a press after the hit, carries the combo on).</summary>
        public float NextAcceptFrom { get { return HitTime(given - 1) + AcceptAfterHit; } }

        /// <summary>If no attack has been accepted by this time the combo is let go, in time for the animator to wind down at the end of the clip in play.</summary>
        public float ContinueBy { get { return ClipEnd(given - 1) - DecideBefore; } }

        /// <summary>Let go at <paramref name="clock"/>: when the wind-down (MaceSpin_End) starts, which is the end of the clip then in play.</summary>
        public float EndStarts(float clock)
        {
            float loops = (clock - start - StartSeconds) / LoopSeconds;
            if (loops <= 0f) return start + StartSeconds;
            return start + StartSeconds + (float)Math.Ceiling(loops - 1e-4f) * LoopSeconds;
        }

        /// <summary>Let go at <paramref name="clock"/>: when the torso is back at rest, so a new combo started then plays in step.</summary>
        public float RestAt(float clock) { return EndStarts(clock) + EndSeconds + RestFade; }
    }
}
