/*************************************************************************
* \file:         MechMaceCombo.cs
* \date          16 December 2026
* \version       2.0 (21 Dec 2026: follows the animator, animation plan step 5)
* \brief         The Spinner's mace combo, as its clips play it (MechPlayer,
*                MechBodyAnimation.cs).
*
* \details
*    The combo is one Start clip and then a Hit clip that loops for as long
*    as attacks keep coming, with one hit in each (AC_TORSO_Spinner and
*    AC_ARM_CrystalMace: MaceSpin_Start, MaceSpin_Hit at 1.2 x, then
*    MaceSpin_End). Every attack accepted while it runs is owed one hit,
*    and that hit lands on the next Hit the torso's clips send
*    (TORSO_Spinner.animevents). The next attack can be asked for from just
*    after a hit (AcceptAfterHit) until just before the clip in play ends
*    (DecideBefore), where the animator decides whether to go round again
*    (AttackHeld). If none came by then, the combo lets go: the clip in play
*    finishes, MaceSpin_End plays, and the mace is free again when the
*    torso is back at rest.
*
*    Version 1 kept its own copy of the clips' timeline (their frames,
*    typed in here). This one is told every frame where the torso is
*    (Reading, from its Animator: MechBodyAnimation.ReadMaceCombo), so a
*    clip retimed in the Animator panel's Timeline keeps the combo in step
*    with nothing changed here (Decision 20). A clip with no Hit event still
*    hits where the old timeline did (StartHitFallback, LoopHitFallback:
*    Update counts those moments as the clips pass them; Decision 19).
*
*    All times are on the caller's clock. MechPlayer gives it the body's
*    clock, which stops while a hit stop holds the mech's animations.
*
*    Nothing here calls the engine, so it can be run and tested by itself.
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    public sealed class MechMaceCombo
    {
        // (Every mace attack after the first of a chain plays 1.2 x as fast: the looping MaceSpin_Hit, and the
        // Specialist's slam 2 and chained slam 1. That is those states' speed in the controllers, Tools/
        // make_controllers.py MACE_CHAIN_SPEED, and nothing here needs the number: the combo reads the animator.
        // The copy that was kept here, ChainSpeed, went on 22 Dec 2026 with MechBodyAnimation's old frame table.)
        // The next attack may be asked for from one frame after a hit lands...
        public const float AcceptAfterHit = 1f / 30f;
        // ...and must have come this long before the clip in play ends: the animator decides at the clip's end
        // whether to loop again, and it has to be told (AttackHeld) before it gets there.
        public const float DecideBefore = 0.035f;
        // Where the old timeline had the hits, as a share of one pass: MaceSpin_Start's frame 30 of 42, each turn
        // of MaceSpin_Hit's frame 20 of 30. Only for a clip that has no Hit event.
        public const float StartHitFallback = 30f / 42f;
        public const float LoopHitFallback = 20f / 30f;
        // The torso must show one of the combo's states this soon after the first attack (it blends in at
        // once), or the combo is given up: its controller has no such states.
        public const float StartTimeout = 0.5f;

        /// <summary>Which of the combo's states the torso plays (or blends to): none of them, the start, the loop, the wind-down.</summary>
        public enum Part { Other, Start, Loop, End }

        /// <summary>Where the torso is, read from its animator once a frame, before the animator's update.</summary>
        public struct Reading
        {
            public Part Part;          // the combo state it plays, or is blending to (the newest wins)
            public bool Settled;       // it plays that state and is not blending: Cycles and PassSeconds are that state's
            public float Cycles;       // the state's NormalizedTime (1.37 = 37 % into its second pass)
            public float PassSeconds;  // the state's StateLength: one pass at speed 1
        }

        /// <summary>From the first attack until the torso is back at rest.</summary>
        public bool Running { get; private set; }
        /// <summary>The animator is to go on after the clip in play (AttackHeld true). False once let go.</summary>
        public bool Held { get; private set; }
        /// <summary>Attacks accepted whose hit has not landed yet (0 or 1: one is accepted only after the last one's hit).</summary>
        public int Owed { get; private set; }
        /// <summary>Hits landed in this combo.</summary>
        public int HitsLanded { get; private set; }

        float startedAt, lastHitAt;
        bool seen;                        // the torso has shown one of the combo's states since the start
        Part lastPart = Part.Other;       // last frame's reading, for the fallback's hit moments
        float lastCycles;
        bool lastSettled;

        /// <summary>A combo starts now with its first attack: the torso is told to begin (Attack) and keep going (AttackHeld).</summary>
        public void Begin(float clock)
        {
            Running = true; Held = true; Owed = 1; HitsLanded = 0;
            startedAt = clock; lastHitAt = -1000f; seen = false;
            lastPart = Part.Other; lastCycles = 0f; lastSettled = false;
        }

        /// <summary>The combo is over (back at rest, or cut off: Spin, death, the mace swapped off).</summary>
        public void Stop() { Running = false; Held = false; Owed = 0; }

        /// <summary>The mace may attack now: there is no combo (a new one starts), or it wants its next attack.</summary>
        public bool Accepts(float clock)
        {
            return !Running || (Held && Owed == 0 && clock >= lastHitAt + AcceptAfterHit);
        }

        /// <summary>An attack was accepted (the caller asked Accepts first). True if it starts a new combo.</summary>
        public bool Attack(float clock)
        {
            if (!Running) { Begin(clock); return true; }
            Owed++;
            return false;
        }

        /// <summary>A Hit came from the combo's clips (its event, or a fallback moment): true if an attack's hit lands with it.</summary>
        public bool Hit(float clock)
        {
            if (!Running) return false;
            lastHitAt = clock;
            if (Owed <= 0) return false;
            Owed--;
            HitsLanded++;
            return true;
        }

        /// <summary>
        /// Every frame while it runs, before the animator's update: where the torso is, and how far its clips will move
        /// in this frame's update (seconds; 0 while a hit stop holds them). Returns true on the frame the combo lets go
        /// (the caller sets AttackHeld false). fallbackHits: how many hit moments the clips passed since the last call,
        /// counted only for a state given a fraction of 0..1 (startFraction / loopFraction; -1 for one whose Hit events
        /// the caller hears). The combo stops by itself (Running false) once the torso is back at rest.
        /// </summary>
        public bool Update(float clock, Reading torso, float advance, float startFraction, float loopFraction, out int fallbackHits)
        {
            fallbackHits = 0;
            if (!Running) return false;
            if (torso.Part != Part.Other) seen = true;
            fallbackHits = FallbackHits(torso, startFraction, loopFraction);
            lastPart = torso.Part; lastCycles = torso.Cycles; lastSettled = torso.Settled;

            if (seen && torso.Part == Part.Other) { Stop(); return false; }                 // the wind-down has played: at rest
            if (!seen && clock - startedAt > StartTimeout) { Stop(); return false; }        // the torso never started it
            if (Held && torso.Part == Part.End) { Held = false; return false; }             // it wound down without being let go (Spin cleared AttackHeld)
            if (!Held || Owed > 0 || !torso.Settled || (torso.Part != Part.Start && torso.Part != Part.Loop)) return false;
            if (PassLeft(torso) > DecideBefore + Math.Max(0f, advance)) return false;
            Held = false;                                                                    // nothing came in time: the clip in play is the last
            return true;
        }

        /// <summary>Seconds left of the pass the torso is in (the start, or this turn of the loop), at speed 1.</summary>
        public static float PassLeft(Reading torso)
        {
            if (!(torso.PassSeconds > 0f)) return 0f;
            float into = torso.Part == Part.Start ? Math.Min(1f, Math.Max(0f, torso.Cycles))
                                                  : torso.Cycles - (float)Math.Floor(torso.Cycles);
            return (1f - into) * torso.PassSeconds;
        }

        /// <summary>
        /// Seconds until the next hit the clips play, from where the torso is: startHit / loopHit are where in its pass
        /// each state's hit is (seconds), startPass / loopPass the passes' lengths. Not in the combo yet (it is blending
        /// in): the start's hit, from the start.
        /// </summary>
        public static float NextHitIn(Reading torso, float startPass, float startHit, float loopPass, float loopHit)
        {
            if (torso.Settled && torso.Part == Part.Start)
            {
                float at = Math.Min(1f, Math.Max(0f, torso.Cycles)) * startPass;
                return at < startHit ? startHit - at : Math.Max(0f, startPass - at) + loopHit;
            }
            if (torso.Settled && torso.Part == Part.Loop)
            {
                float at = (torso.Cycles - (float)Math.Floor(torso.Cycles)) * loopPass;
                return at < loopHit ? loopHit - at : Math.Max(0f, loopPass - at) + loopHit;
            }
            return startHit;
        }

        // The fallback's hit moments: a state given a fraction 0..1 hits when its clip passes that share of a pass.
        int FallbackHits(Reading torso, float startFraction, float loopFraction)
        {
            if (!torso.Settled) return 0;
            if (torso.Part != Part.Start && torso.Part != Part.Loop) return 0;
            bool continued = lastSettled && lastPart == torso.Part;
            float from = continued ? lastCycles : 0f;
            int hits = Crossed(torso.Part, from, torso.Cycles, startFraction, loopFraction);
            if (!continued && lastSettled && lastPart == Part.Start && torso.Part == Part.Loop)
                hits += Crossed(Part.Start, lastCycles, 1f, startFraction, loopFraction);   // the start's end went by in the same frame
            return hits;
        }

        // How many times a pass of `part` reached its hit fraction going from `from` to `to` cycles.
        static int Crossed(Part part, float from, float to, float startFraction, float loopFraction)
        {
            float f = part == Part.Start ? startFraction : loopFraction;
            if (f < 0f || f > 1f || !(to > from)) return 0;
            if (part == Part.Start) return from < f && f <= Math.Min(1f, to) ? 1 : 0;
            return Math.Max(0, (int)Math.Floor(to - f) - (int)Math.Floor(from - f));
        }
    }
}
