/*************************************************************************
* \file:         MechPlayer.DualMelee.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          26 December 2026
* \version       1.4
* \brief         MechPlayer, part: combos with a melee weapon on both arms.
*                Every number is in the Dual Melee fold-out on the script.
*
* \details
*    MechMeleeCombo has the rules (what a click does). This plays the answer:
*
*      1. TryUseWeapon asks DualStep once the body is free. The arm that
*         strikes can be the other one than the button's: two weapons of the
*         same type take turns, whichever button is used.
*      2. A step that is one of the weapon's own swings goes on as before
*         (AnimateBodyAttack, with the motion values' row).
*      3. A move of the pair (the twin steps and the two finishers) is a
*         ComboMove: one or more hits, each with its arm, its moment and its
*         own numbers. BeginDualMove plays it.
*
*    Stand-ins: until a move has clips of its own, each hit borrows one of its
*    weapon's swings (Stand In), played at the pace that puts that swing's Hit
*    event at the hit's At. The hits of one move are swings in a row: when one
*    has landed, UpdateDualMove starts the next, and the body stays busy.
*
*    Two swords: four clicks, each with a clip of its own on the Golem Torso. A
*    clip can have more than one hit in it: a hit with Follows lands in the clip
*    of the hit before it, so it starts no swing (FollowDualHit).
*
*    Two maces. The chain has no end, so it winds up: each step plays at the
*    next number of Twin Mace Speeds, and stays at the last. A push stops a
*    golem from walking for a moment and every hit starts that again,
*    so long pushes would hold it for good. That is why Small Push Seconds is
*    short. Brace From is there if it is still too much: from that many bonks
*    in a row on a golem they still hurt but no longer push it, until none has
*    hit it for Brace Seconds. 0 = off.
*
*    The Spinner Torso has its own list (Spinner): the same rules, but its moves
*    are made out of its own swings, and the wide ones hit all round it. One mace
*    of a mixed pair still plays its mace combo there (MechMaceCombo), each turn
*    a step. The finisher waits for the end of a turn (CutsMaceCombo).
*
*    Only the last hit of a combo knocks a golem away (Last Push of its move).
*    All the others nudge it (Early Push and Mace Push in Motion Values).
*
*    Not with a gun, an axe or nothing on one arm: then everything is as it was.
*
* \history
*    -v1.0 First version.
*    -v1.1 Two maces: the chain speeds up, and a golem braces against it.
*    -v1.2 Finishers hit sooner and recover for longer; a dash gets out of that.
*          The big bonk is one hit, by the arm that was clicked.
*    -v1.3 Two swords: four clicks with their own clips, ending in a double spin.
*    -v1.4 The Spinner Torso has these combos too. A hit can be All Round.
*          Only the last hit of a combo knocks back.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    /// <summary>Which arm a hit of a combo move comes from: the one the move starts with, the other one, or both at once.</summary>
    public enum ComboArm { Lead, Other, Both }

    /// <summary>One hit of a combo move.</summary>
    [Serializable]
    public sealed class ComboHit
    {
        [Tooltip("Lead: the arm the move starts with. Other: the opposite one. Both: the two weapons land together, each with its own damage")]
        public ComboArm Arm = ComboArm.Lead;
        [Range(1f, 3f)] [Tooltip("Which of the weapon's own swings plays until the move has its own animation. Sword: 1 and 2 slashes, 3 thrust. Mace: 1 and 2 slams, 3 slam 1 chained")]
        public int StandIn = 1;
        [Range(0f, 10f)] [Tooltip("The hit's own animation: the Combo number of its state on the torso (4: MaceCrush_Attack, SwordSkewer_Attack; 5: MaceBonk_Attack; 6 to 9: SwordJabs, SwordHeavy, SwordWhirl, SwordTwinSpin; 10: MaceTwin_Attack, Spinner only). 0, or a torso without that state: the Stand In plays")]
        public int OwnSwing = 0;
        [Tooltip("This hit is in the same animation as the one before it (that one's Own Swing), so it starts no swing of its own. Its At should be where that animation has it")]
        public bool Follows = false;
        [Min(0.05f)] [Tooltip("Seconds from the click to this hit")]
        public float At = 0.5f;
        [Min(0f)] [Tooltip("Percent of the weapon's damage")]
        public float Damage = 100f;
        [Range(0f, 0.1f)] [Tooltip("Hit stop in seconds. MechHitStop never holds longer than 0.1")]
        public float Freeze = 0.05f;
        [Min(0f)] [Tooltip("Times the usual camera shake of a hit (Hit Shake)")]
        public float Shake = 1f;
        [Min(0.1f)] [Tooltip("Times the usual width of the hit area. The mace's ground crack grows with it")]
        public float HitWidth = 1f;
        [Tooltip("It hits everything around the mech, as far as the weapon reaches, and not only what is in front. Hit Width then makes that circle bigger")]
        public bool AllRound = false;
        [Tooltip("The mace stays in the floor where it hit while the mech walks on, then flies back to the arm (Stuck Seconds, Return Seconds)")]
        public bool Sticks = false;
        [Tooltip("The hit lands in the air: the mace breaks no ground, and the part's Finisher Vfx plays where the weapon is")]
        public bool InAir = false;
        [Min(0f)] [Tooltip("Metres of light that shoot out of the weapon, straight ahead. 0 = none. Only a look: the hit area does not grow. Needs In Air")]
        public float Lance = 0f;
    }

    /// <summary>A move only two melee weapons have.</summary>
    [Serializable]
    public sealed class ComboMove
    {
        [Tooltip("Only a label, for this list and the Console")]
        public string Name = "Move";
        [Tooltip("In the order they land")]
        public ComboHit[] Hits = { new ComboHit() };
        [Min(0f)] [Tooltip("Seconds from the last hit until the next attack can start. A dash ends it at once")]
        public float Recovery = 0.2f;
        [Range(0f, 100f)] [Tooltip("Percent of the walking speed for the whole move. Needs Slow Walking (Motion Values)")]
        public float WalkSpeed = 100f;
        [Min(0f)] [Tooltip("Metres a golem that survives slides back from the last hit of the combo. Only counts in a finisher and in the last click of two swords: every hit before that pushes by Early Push (Motion Values), and two maces by Mace Push")]
        public float LastPush = 2.5f;
    }

    /// <summary>The moves of a torso that does not play the Golem Torso's. The same four, with the same meaning.</summary>
    [Serializable]
    public sealed class PairMoves
    {
        [Tooltip("Two maces: every hit is this one, with the arms taking turns. The chain has no end")]
        public ComboMove TwinMace = new ComboMove();
        [Tooltip("Two swords: one of these for each click, in order. Lead is the arm of the first click in all of them. The last one ends the combo")]
        public ComboMove[] TwinSword = { new ComboMove() };
        [Tooltip("The finisher of a sword and a mace when the SWORD started the combo, whichever arm holds it")]
        public ComboMove SwordFirst = new ComboMove();
        [Tooltip("The finisher of a sword and a mace when the MACE started the combo, whichever arm holds it")]
        public ComboMove MaceFirst = new ComboMove();
    }

    /// <summary>The switch and the moves, as one fold-out on the MechPlayer script.</summary>
    [Serializable]
    public sealed class DualMeleeValues
    {
        [Tooltip("Off: each arm has only its own weapon's swings, as with one melee weapon")]
        public bool UseDualCombos = true;
        [ShowIf("UseDualCombos")] [Range(1f, 5f)] [Tooltip("Two different weapons: this many swings with one arm, then a click with the other arm is the finisher")]
        public int FinisherAfter = 2;

        [ShowIf("UseDualCombos")] [Tooltip("Two maces: every hit is this one, with the arms taking turns. The chain has no end")]
        public ComboMove TwinMace = new ComboMove
        {
            Name = "Bonk", Recovery = 0.18f,
            Hits = new[] { new ComboHit { StandIn = 1, At = 0.60f, Damage = 100f, Freeze = 0.06f, Shake = 1.3f } },
        };

        [ShowIf("UseDualCombos")] [Tooltip("Two maces: how fast the first, second, third ... hit of the chain plays. The last number goes on for as long as the chain does")]
        public float[] TwinMaceSpeeds = { 1f, 1.1f, 1.2f };
        [ShowIf("UseDualCombos")] [Min(0f)] [Tooltip("Two maces: from this many hits in a row on the same golem, they no longer push it, so it can walk again. 0 = they always push")]
        public int BraceFrom = 0;      // it was 3 while every hit pushed for 0.9 s. The small pushes are short, so a golem walks between them
        [ShowIf("UseDualCombos")] [Min(0f)] [Tooltip("A golem not hit by the chain for this many seconds can be pushed again")]
        public float BraceSeconds = 1f;

        [ShowIf("UseDualCombos")] [Tooltip("Two swords: one of these for each click, in order. Lead is the arm of the first click in all of them. The last one ends the combo")]
        public ComboMove[] TwinSword =
        {
            // The four clips are one movement, made for these moments: a hit moved in time still works, but its swing then
            // plays faster or slower than it was made. Damage: 900 % in 3.75 s, as much a second as the five cuts before.
            new ComboMove
            {
                Name = "One-two", Recovery = 0.16f,
                Hits = new[]
                {
                    new ComboHit { StandIn = 1, OwnSwing = MechAnimation.JabsSwing, At = 0.34f, Damage = 80f, Freeze = 0.03f, Shake = 0.4f },
                    new ComboHit { Arm = ComboArm.Other, StandIn = 1, Follows = true, At = 0.62f, Damage = 80f, Freeze = 0.03f, Shake = 0.5f },
                },
            },
            new ComboMove
            {
                Name = "Heavy slash", Recovery = 0.16f,
                Hits = new[] { new ComboHit { StandIn = 2, OwnSwing = MechAnimation.HeavySwing, At = 0.70f, Damage = 190f, Freeze = 0.06f, Shake = 1.2f } },
            },
            new ComboMove
            {
                Name = "Spinning backhand", Recovery = 0.16f,
                Hits = new[] { new ComboHit { Arm = ComboArm.Other, StandIn = 2, OwnSwing = MechAnimation.WhirlSwing, At = 0.58f, Damage = 190f, Freeze = 0.06f, Shake = 1.2f } },
            },
            new ComboMove
            {
                // Both swords in one turn, a tenth of a second apart.
                Name = "Double spin", Recovery = 0.80f, WalkSpeed = 60f,
                Hits = new[]
                {
                    new ComboHit { Arm = ComboArm.Other, StandIn = 1, OwnSwing = MechAnimation.TwinSpinSwing, At = 0.47f, Damage = 180f, Freeze = 0.04f, Shake = 1f, HitWidth = 1.3f },
                    new ComboHit { StandIn = 2, Follows = true, At = 0.57f, Damage = 180f, Freeze = 0.10f, Shake = 2f, HitWidth = 1.3f },
                },
            },
        };

        [ShowIf("UseDualCombos")] [Tooltip("The finisher of a sword and a mace when the SWORD started the combo, whichever arm holds it")]
        public ComboMove SwordFirst = new ComboMove
        {
            // A haymaker: the mace is pulled far back, goes over the top and down into the floor. Then the slow part: it
            // sticks. Its clip was made for the hit at 0.86 s, and the arm's tug for the mace coming home
            // Stuck Seconds + Return Seconds after it.
            Name = "Big bonk", Recovery = 1.20f, WalkSpeed = 60f,
            Hits = new[] { new ComboHit { Arm = ComboArm.Other, StandIn = 1, OwnSwing = MechAnimation.BonkSwing, At = 0.86f, Damage = 415f, Freeze = 0.10f, Shake = 2.5f, HitWidth = 1.3f, Sticks = true } },
        };

        [ShowIf("UseDualCombos")] [Min(0f)] [Tooltip("A hit with Sticks: this long the mace stays in the floor. A dash pulls it out at once")]
        public float StuckSeconds = 0.83f;
        [ShowIf("UseDualCombos")] [Min(0.05f)] [Tooltip("Then it takes this long to fly back to the arm, from any distance. Stuck Seconds and this together should be less than the move's Recovery")]
        public float ReturnSeconds = 0.30f;
        [ShowIf("UseDualCombos")] [Min(1f)] [Tooltip("It is pulled out early when the mech gets this many metres away from it")]
        public float StuckReach = 8f;
        [ShowIf("UseDualCombos")] [Min(0f)] [Tooltip("The middle of the mace's head is never lower than this many metres above the floor")]
        public float StuckHeight = 0.3f;

        [ShowIf("UseDualCombos")] [Tooltip("The finisher of a sword and a mace when the MACE started the combo, whichever arm holds it")]
        public ComboMove MaceFirst = new ComboMove
        {
            Name = "Crush and skewer", Recovery = 0.85f, WalkSpeed = 60f, LastPush = 5f,
            Hits = new[]
            {
                // The two clips are one movement cut in two: the mace lands at 0.52 s, the stab at 0.98 s, and the second
                // clip starts where the first is at 0.6 s, so DualLinkSeconds after the first hit. Other times still
                // work, but the seam between the clips shows and the stab plays faster or slower than it was made.
                new ComboHit { StandIn = 1, OwnSwing = MechAnimation.FinisherSwing, At = 0.52f, Damage = 130f, Freeze = 0.05f, Shake = 1.3f, InAir = true },
                new ComboHit { Arm = ComboArm.Other, StandIn = 3, OwnSwing = MechAnimation.FinisherSwing, At = 0.98f, Damage = 395f, Freeze = 0.10f, Shake = 2f, HitWidth = 0.6f, InAir = true, Lance = 7.5f },
            },
        };

        // Test values (26 Dec 2026): on one golem about 210 % a second, where the Golem Torso's pairs do about 240 %. The
        // Spinner makes up for it by hitting all round. As above, the moments are the clips' own: move a hit in time and
        // its swing plays faster or slower than it was made.
        [ShowIf("UseDualCombos")] [Tooltip("The same four combos on the Spinner Torso. The settings above that are not a move (Finisher After, Twin Mace Speeds, Brace From, Stuck Seconds ...) count for both torsos")]
        public PairMoves Spinner = new PairMoves
        {
            TwinMace = new ComboMove
            {
                Name = "Spinner bonk", Recovery = 0.18f,
                Hits = new[] { new ComboHit { StandIn = 1, OwnSwing = MechAnimation.TwinMaceSwing, At = 0.58f, Damage = 90f, Freeze = 0.06f, Shake = 1.3f } },
            },
            TwinSword = new[]
            {
                // 910 % in 4.34 s: the disc never stops, so the four take longer than on the Golem Torso.
                new ComboMove
                {
                    Name = "Spinner one-two", Recovery = 0.19f,
                    Hits = new[]
                    {
                        new ComboHit { StandIn = 1, OwnSwing = MechAnimation.JabsSwing, At = 0.68f, Damage = 80f, Freeze = 0.03f, Shake = 0.4f },
                        new ComboHit { Arm = ComboArm.Other, StandIn = 1, Follows = true, At = 0.86f, Damage = 80f, Freeze = 0.03f, Shake = 0.5f },
                    },
                },
                new ComboMove
                {
                    Name = "Spinner heavy slash", Recovery = 0.31f,
                    Hits = new[] { new ComboHit { Arm = ComboArm.Other, StandIn = 2, OwnSwing = MechAnimation.HeavySwing, At = 0.56f, Damage = 190f, Freeze = 0.06f, Shake = 1.2f } },
                },
                new ComboMove
                {
                    Name = "Spinner backhand", Recovery = 0.35f,
                    Hits = new[]
                    {
                        new ComboHit { Arm = ComboArm.Other, StandIn = 1, OwnSwing = MechAnimation.WhirlSwing, At = 0.36f, Damage = 60f, Freeze = 0.03f, Shake = 0.5f, AllRound = true },
                        new ComboHit { StandIn = 2, Follows = true, At = 0.60f, Damage = 140f, Freeze = 0.06f, Shake = 1.2f, AllRound = true },
                    },
                },
                new ComboMove
                {
                    // Four turns, a hit in each.
                    Name = "Spinner four turns", Recovery = 0.55f, WalkSpeed = 60f,
                    Hits = new[]
                    {
                        new ComboHit { StandIn = 1, OwnSwing = MechAnimation.TwinSpinSwing, At = 0.40f, Damage = 60f, Freeze = 0.03f, Shake = 0.5f, AllRound = true },
                        new ComboHit { StandIn = 1, Follows = true, At = 0.56f, Damage = 60f, Freeze = 0.03f, Shake = 0.5f, AllRound = true },
                        new ComboHit { StandIn = 1, Follows = true, At = 0.70f, Damage = 60f, Freeze = 0.03f, Shake = 0.5f, AllRound = true },
                        new ComboHit { Arm = ComboArm.Other, StandIn = 2, Follows = true, At = 0.92f, Damage = 180f, Freeze = 0.10f, Shake = 2f, AllRound = true },
                    },
                },
            },
            SwordFirst = new ComboMove
            {
                // One movement: the disc goes on the way the second slash turned it, and its turn brings the mace down in front.
                Name = "Spinner big bonk", Recovery = 1.20f, WalkSpeed = 60f,
                Hits = new[] { new ComboHit { Arm = ComboArm.Other, StandIn = 1, OwnSwing = MechAnimation.BonkSwing, At = 0.94f, Damage = 415f, Freeze = 0.10f, Shake = 2.5f, HitWidth = 1.3f, Sticks = true } },
            },
            MaceFirst = new ComboMove
            {
                // One spin: the crush in the middle of it, the sword's sweep at its end. One clip, so the sweep follows.
                Name = "Spinner crush and sweep", Recovery = 0.85f, WalkSpeed = 60f, LastPush = 4f,
                Hits = new[]
                {
                    new ComboHit { StandIn = 1, OwnSwing = MechAnimation.FinisherSwing, At = 0.60f, Damage = 130f, Freeze = 0.05f, Shake = 1.3f, InAir = true, AllRound = true },
                    new ComboHit { Arm = ComboArm.Other, StandIn = 3, Follows = true, At = 0.84f, Damage = 330f, Freeze = 0.10f, Shake = 2f, InAir = true, AllRound = true },
                },
            },
        };
    }

    public sealed partial class MechPlayer
    {
        public DualMeleeValues dualMelee = new DualMeleeValues();

        // From one hit of a move to the next hit's swing: long enough to see the first one follow through.
        const float DualLinkSeconds = 0.08f;

        readonly MechMeleeCombo dualCombo = new MechMeleeCombo();
        MechWeapon dualLeft, dualRight;      // the weapons the combo was made with: another one starts a new combo
        MeleeStep dualStep;                  // TryUseWeapon: what the click being used does ...
        bool dualStepSet;                    // ... for AnimateBodyAttack, in the same call
        bool lastAttackDual;                 // the last sword or mace attack was a step of this combo (CancelMeleeForDash)

        ComboMove dualMove;                  // the move that is playing, from the click until the body is free; null = none
        MeleeStep dualMoveStep;
        MechWeapon dualMoveLeft, dualMoveRight;   // the weapons it started with. Not dualLeft and dualRight: the HUD's question about the next click already renews those
        float dualMoveSpeed = 1f;            // how fast it plays: times and recovery are divided by it
        int dualHit;                         // which of its hits is winding up, or landed last; with hits that follow in the same clip, the last of those
        int dualHeard;                       // the last of its hits whose swing has been heard: one that follows is heard when its own swing starts
        float dualMoveAt;                    // when it started, on the body clock
        float dualSwingAt;                   // the same for the clip that is playing
        bool dualMoveLanded;                 // one of its hits has landed

        bool finisherWaits;                  // UpdateBufferedMelee: a finisher's click waits for the end of a turn of the Spinner's mace combo

        // ---- which torso's moves --------------------------------------------------------------- //

        bool SpinnerMoves { get { return torsoRig != null && dualMelee.Spinner != null; } }
        ComboMove TwinMaceMove { get { return SpinnerMoves ? dualMelee.Spinner.TwinMace : dualMelee.TwinMace; } }
        ComboMove[] TwinSwordMoves { get { return SpinnerMoves ? dualMelee.Spinner.TwinSword : dualMelee.TwinSword; } }
        ComboMove SwordFirstMove { get { return SpinnerMoves ? dualMelee.Spinner.SwordFirst : dualMelee.SwordFirst; } }
        ComboMove MaceFirstMove { get { return SpinnerMoves ? dualMelee.Spinner.MaceFirst : dualMelee.MaceFirst; } }

        // ---- what a click does ---------------------------------------------------------------- //

        MeleePair PairInArms(out MechWeapon left, out MechWeapon right)
        {
            left = socketWeapons[(int)MechSocket.ArmL];
            right = socketWeapons[(int)MechSocket.ArmR];
            // The moves are timed by the clips; Spin has the arms for itself.
            if (dualMelee == null || !dualMelee.UseDualCombos || motionValues == null || !meleeFollowsAnimation
                || spinning || left == null || right == null) return MeleePair.None;
            int a = MechAnimation.WeaponKind(left.Def), b = MechAnimation.WeaponKind(right.Def);
            if (!ClipTimed(a) || !ClipTimed(b)) return MeleePair.None;
            return a == b ? MeleePair.Twin : MeleePair.Mixed;
        }

        // What a click with this weapon's button would do now. False: this weapon is not part of a pair.
        bool DualStep(MechWeapon weapon, float now, out MeleeStep step, out MeleePair pair)
        {
            step = new MeleeStep();
            MechWeapon left, right;
            pair = PairInArms(out left, out right);
            if (pair == MeleePair.None || (weapon != left && weapon != right)) return false;
            if (left != dualLeft || right != dualRight) { dualCombo.Reset(); dualLeft = left; dualRight = right; }
            int kind = MechAnimation.WeaponKind(weapon.Def);
            int steps = kind == MechAnimation.Sword && TwinSwordMoves != null ? Math.Max(1, TwinSwordMoves.Length) : 0;
            step = dualCombo.Peek(pair, weapon == right ? 1 : 0, kind, steps, dualMelee.FinisherAfter, now);
            return true;
        }

        MechWeapon ArmWeapon(int arm) { return socketWeapons[(int)(arm == 1 ? MechSocket.ArmR : MechSocket.ArmL)]; }

        /// <summary>
        /// The next click with this arm is the finisher of a sword and a mace (the HUD lights that weapon up).
        /// </summary>
        public bool FinisherOpen(MechSocket socket)
        {
            if ((socket != MechSocket.ArmL && socket != MechSocket.ArmR) || Health == null || Health.IsDead) return false;
            MeleeStep step; MeleePair pair;
            return DualStep(socketWeapons[(int)socket], Time.ElapsedTime, out step, out pair) && pair == MeleePair.Mixed && step.Finisher;
        }

        // A click is kept for the whole swing with a pair (UpdateBufferedMelee), not only for meleeBufferSeconds.
        bool KeepsClickForSwing(MechWeapon weapon)
        {
            MechWeapon left, right;
            return PairInArms(out left, out right) != MeleePair.None && (weapon == left || weapon == right);
        }

        // UpdateAttacks, while a hit stop refuses attacks: a click that comes just then is kept. A button still held after
        // it counts as held, and a held button never starts a mixed finisher, so the click itself must not be lost.
        void KeepClicksInHitStop()
        {
            for (int arm = 0; arm < 2; arm++)
            {
                MechWeapon weapon = ArmWeapon(arm);
                if (weapon == null || !KeepsClickForSwing(weapon)) continue;
                InputAction attack = AttackAction(weapon.Socket);
                if (attack != null && attack.WasPressedThisFrame()) BufferMelee(weapon, false);
            }
        }

        // The move a step plays, or null for one of the weapon's own swings. Which one goes by the weapon that started the
        // combo, not by the one that strikes: the big bonk is started by the sword and struck by the mace.
        ComboMove MoveOf(MeleeStep step)
        {
            MechWeapon starter = ArmWeapon(step.First);
            if (step.Swing > 0 || starter == null) return null;
            int kind = MechAnimation.WeaponKind(starter.Def);
            ComboMove move;
            MechWeapon left, right;
            if (PairInArms(out left, out right) == MeleePair.Mixed) move = kind == MechAnimation.Sword ? SwordFirstMove : MaceFirstMove;
            else if (kind == MechAnimation.Mace) move = TwinMaceMove;
            else move = TwinSwordMoves != null && step.Count < TwinSwordMoves.Length ? TwinSwordMoves[step.Count] : null;
            return move != null && move.Hits != null && move.Hits.Length > 0 ? move : null;
        }

        // The weapon a step strikes with first: the move's first hit can come from the other arm than the one it leads with.
        MechWeapon StrikingWeapon(MeleeStep step)
        {
            ComboMove move = MoveOf(step);
            return ArmWeapon(move != null && move.Hits[0].Arm == ComboArm.Other ? 1 - step.Arm : step.Arm);
        }

        // ---- playing a move ------------------------------------------------------------------- //

        // AnimateBodyAttack: the click was accepted and QueueMelee has queued the first hit's weapon.
        void BeginDualMove(ComboMove move, MeleeStep step, float now)
        {
            dualMove = move;
            dualMoveStep = step;
            dualMoveLeft = ArmWeapon(0);
            dualMoveRight = ArmWeapon(1);
            dualMoveAt = bodyClock;
            dualMoveLanded = false;
            dualMoveSpeed = move == TwinMaceMove ? TwinMaceSpeed(step.Count) : 1f;
            StartDualHit(0, now);

            // How long the whole move takes, for the HUD's countdown and for how long the combo waits after it.
            float length = (Math.Max(0.05f, move.Hits[move.Hits.Length - 1].At) + Math.Max(0f, move.Recovery)) / dualMoveSpeed;
            ArmWeapon(0).SetReadyIn(now, length);
            ArmWeapon(1).SetReadyIn(now, length);
            lastBodyInterval = length;
            torsoBusyUntil = Math.Max(torsoBusyUntil, now + length + EventSlack);
        }

        // The chain's speed at its hit number `count` (0 = the first).
        float TwinMaceSpeed(int count)
        {
            float[] speeds = dualMelee.TwinMaceSpeeds;
            if (speeds == null || speeds.Length == 0) return 1f;
            return MechMath.Clamp(speeds[Math.Min(count, speeds.Length - 1)], 0.25f, 4f);
        }

        // One hit of the move: its own animation or its weapon's stand-in swing, at the pace that lands it at the hit's At.
        void StartDualHit(int index, float now)
        {
            ComboHit hit = dualMove.Hits[index];
            int arm = ArmOf(hit);
            MechWeapon weapon = ArmWeapon(arm);
            int kind = MechAnimation.WeaponKind(weapon.Def);
            int swingNumber = Math.Max(1, Math.Min(3, hit.StandIn));
            int side = MechAnimation.LeadsSide(hit.OwnSwing) ? dualMoveStep.Arm : arm;   // the clips of two swords are named after the arm that leads
            bool own = hit.OwnSwing > 0 && MechAnimation.HasSwing(AnimatorOf(TorsoVisual()), kind, side, hit.OwnSwing);
            if (own) swingNumber = hit.OwnSwing;
            else side = arm;
            if (index > 0) { QueueMelee(weapon); HearDualSwing(weapon); }   // the first is the click's own attack: TryUseWeapon did this

            // The hits that come in this same clip. A stand-in has one hit, so without the clip they get swings of their own.
            int last = index;
            while (own && last + 1 < dualMove.Hits.Length && dualMove.Hits[last + 1].Follows) last++;
            dualHit = last;
            dualHeard = index;
            dualSwingAt = bodyClock;

            // Counted from the start of the move, so a frame lost at the first hit does not move the second.
            MechSwing swing = SwingOf(index, dualMoveAt + hit.At / dualMoveSpeed - bodyClock);
            // The body is free after the last hit of the clip, and EndSwing counts from the first.
            swing.Recovery = Math.Max(0f, dualMove.Hits[last].At - hit.At) / dualMoveSpeed
                           + (last == dualMove.Hits.Length - 1 ? Math.Max(0f, dualMove.Recovery) / dualMoveSpeed : DualLinkSeconds);
            PlaySwing(weapon, side, kind, swingNumber, swing, now);
            if (!EndsCombo(index)) Nudge(NewestPending(weapon), swing.Push);
            for (int next = index + 1; next <= last; next++) FollowDualHit(next, NewestPending(weapon));
            if (hit.Arm != ComboArm.Both) return;

            // The other weapon lands with it. Hardly a push of its own, because a second push adds to the first. Not 0: a
            // golem's front shield goes by the push to know which side a hit comes from (Enemy.ApplyMeleeHit).
            MechWeapon second = ArmWeapon(1 - arm);
            QueueMelee(second);
            HearDualSwing(second);
            PendingMelee first = NewestPending(weapon), with = NewestPending(second);
            if (first == null || with == null) return;
            MechSwing also = swing.Copy();
            also.Push = 0.02f;
            with.Nudge = first.Nudge.HasValue ? also.Push : (float?)null;
            with.State = first.State; with.At = first.At; with.Due = first.Due;
            with.Swing = also; with.SwingState = first.SwingState; with.ClickedAt = first.ClickedAt;
            with.Together = first;
            with.AllRound = hit.AllRound;
        }

        // The one hit of the whole combo that knocks a golem away. A chain without an end (two maces) has none.
        bool EndsCombo(int index) { return dualMoveStep.Last && index == dualMove.Hits.Length - 1; }

        // AnimateBodyAttack: one of the weapon's own swings was started as a step of a mixed pair. All of them lead up to
        // something, but for the sword's third swing: it ends the sword's own combo, so it pushes as it always does.
        void NudgeBeforeFinisher(MechWeapon weapon)
        {
            if (dualStep.Swing == 3 && MechAnimation.WeaponKind(weapon.Def) == MechAnimation.Sword) return;
            Nudge(NewestPending(weapon), motionValues.EarlyPush);
        }

        int ArmOf(ComboHit hit) { return hit.Arm == ComboArm.Other ? 1 - dualMoveStep.Arm : dualMoveStep.Arm; }

        // One hit's numbers as a swing. windUp: seconds from now to the hit.
        MechSwing SwingOf(int index, float windUp)
        {
            ComboHit hit = dualMove.Hits[index];
            return new MechSwing
            {
                Name = dualMove.Hits.Length > 1 ? dualMove.Name + " hit " + (index + 1) : dualMove.Name,
                WindUp = Math.Max(0.05f, windUp),
                Braces = dualMove == TwinMaceMove,
                AllRound = hit.AllRound, Sticks = hit.Sticks, InAir = hit.InAir, Lance = hit.Lance,
                Damage = hit.Damage, Freeze = hit.Freeze,
                Push = EndsCombo(index) ? dualMove.LastPush : dualMove == TwinMaceMove ? motionValues.MacePush : motionValues.EarlyPush,
                Shake = hit.Shake, HitWidth = hit.HitWidth,
                WalkSpeed = dualMove.WalkSpeed,
            };
        }

        // A hit with Follows: it waits for the next Hit of the clip that `first` waits for (LandWaitingHit gives each Hit to
        // the oldest hit still waiting). It never becomes activeSwing: the clip's pace belongs to its first hit.
        void FollowDualHit(int index, PendingMelee first)
        {
            ComboHit hit = dualMove.Hits[index];
            MechWeapon weapon = ArmWeapon(ArmOf(hit));
            float at = dualMoveAt + hit.At / dualMoveSpeed;
            QueueMelee(weapon);
            PendingMelee pending = NewestPending(weapon);
            if (first == null || pending == null) return;
            pending.State = first.State;
            pending.At = at;
            pending.Due = at + (first.State != null ? EventSlack : 0f);
            pending.Swing = SwingOf(index, at - bodyClock);
            if (!EndsCombo(index)) pending.Nudge = pending.Swing.Push;
            pending.AllRound = hit.AllRound;
            pending.SwingState = first.SwingState;
            pending.ClickedAt = first.ClickedAt;
            // The clip's Trail window is the first arm's, for all of its hits in the clip. The other arm's trail goes by the clock.
            MechPart part = mountedParts[(int)weapon.Socket];
            foreach (TrailRun run in trailRuns) if (run.Part == part && run.State != null && run.State == first.State) return;
            StartTrail(part, weapon, hit.AllRound, null, at - trailLeadSeconds, at + Math.Max(0f, trailTailSeconds), Math.Max(0.1f, hit.HitWidth));
        }

        // What TryUseWeapon does for a click, for a hit the move makes by itself: its swing is heard.
        void HearDualSwing(MechWeapon weapon)
        {
            MechPart mounted = mountedParts[(int)weapon.Socket];
            if (mounted == null) return;
            mounted.BeginAttack();     // a new attack number: its hit sound plays again
            mounted.PlayAttack();
        }

        PendingMelee NewestPending(MechWeapon weapon)
        {
            for (int i = pendingMelee.Count - 1; i >= 0; i--)
                if (pendingMelee[i].Weapon == weapon) return pendingMelee[i];
            return null;
        }

        // More hits of the move are still to start: the body is not free in between.
        bool DualMoveGoesOn { get { return dualMove != null && dualHit < dualMove.Hits.Length - 1; } }

        // UpdateBodyAnimation, every frame, after this frame's hits were dealt.
        void UpdateDualMove(float now)
        {
            if (dualMove == null) return;
            MechWeapon left, right;
            // Swapped off, or Spin took over: what is left of the move is lost.
            if (PairInArms(out left, out right) == MeleePair.None || left != dualMoveLeft || right != dualMoveRight)
            {
                ForgetDualCombo();
                return;
            }
            // A hit that follows in the same clip is heard as long before it lands as the first one was: tick-tack, not both at the click.
            if (dualHeard < dualHit)
            {
                float behind = dualMove.Hits[dualHeard + 1].At - dualMove.Hits[dualHeard].At;
                if (bodyClock >= dualSwingAt + behind / dualMoveSpeed)
                {
                    dualHeard++;
                    dualSwingAt = bodyClock;
                    HearDualSwing(ArmWeapon(ArmOf(dualMove.Hits[dualHeard])));
                }
            }
            if (activeSwing != null || bodyClock < bodyMoveFreeAt || MechHitStop.IsFrozen(Entity)) return;
            if (DualMoveGoesOn) StartDualHit(dualHit + 1, now);
            else dualMove = null;
        }

        // Death, Spin, a swapped weapon, a respawn: the next click starts a new combo.
        void ForgetDualCombo()
        {
            dualMove = null;
            dualCombo.Reset();
        }

        // SwingWalkFactor, between the hits of a move and after the last one.
        float DualWalkFactor
        {
            get
            {
                if (dualMove == null || !motionValues.SlowWalking || IsQuickBoosting) return 1f;
                return MechMath.Clamp01(dualMove.WalkSpeed * 0.01f);
            }
        }

        // ---- the Spinner's mace combo as steps of a mixed pair ---------------------------------- //

        // AnimateBodyAttack: a turn of the mace combo was asked for. Its hit is still to come, so this only has to last until
        // then. From the hit on, KeepMaceTurns counts.
        void TakeMaceTurn(float now)
        {
            keptComboStep = 0;
            dualCombo.Take(dualStep, now + MaceTurnSeconds + EventSlack + Math.Max(0f, comboResetSeconds));
        }

        // OnMaceHit: the combo waits from when the turn is over, as it does after any other swing (EndSwing).
        void KeepMaceTurns(float now)
        {
            if (dualCombo.IsGoing(now)) dualCombo.KeepUntil(now + MaceTurnEnds + Math.Max(0f, comboResetSeconds));
        }
        const float MaceTurnSeconds = 1.4f, MaceTurnEnds = 0.4f;   // the longest turn (MaceSpin_Start), and what is left of it after its hit

        // The finisher's click ends the mace combo, but not in the middle of a turn: the disc would jump. Its clip starts
        // where a turn ends, so it waits for that. A combo that is already winding down is cut at once.
        bool CutsMaceCombo(MechWeapon weapon, MeleeStep step, MeleePair pair)
        {
            if (!maceCombo.Running || pair != MeleePair.Mixed || !step.Finisher || weapon == maceHeldWeapon || maceCombo.Owed > 0) return false;
            if (!maceCombo.Held) return true;
            MechMaceCombo.Reading torso = ReadMaceCombo(AnimatorOf(TorsoVisual()));
            // A little before MechMaceCombo lets go by itself.
            return torso.Settled && MechMaceCombo.PassLeft(torso) <= MechMaceCombo.DecideBefore + 0.035f;
        }

        // TryUseWeapon, with CutsMaceCombo: the mace is free again, and the finisher takes the torso from here.
        void CutMaceCombo(float now)
        {
            maceCombo.Stop();
            if (maceHeld) LetGoMace(AnimatorOf(TorsoVisual()));
            if (maceHeldWeapon != null) maceHeldWeapon.SetReadyIn(now, 0f);
            maceHeldWeapon = null;
            finisherWaits = false;
            bodyMoveFreeAt = bodyClock;
            torsoBusyUntil = now;
        }

        // ---- the golems' brace against two maces ------------------------------------------------ //

        // One golem the chain has hit: how many times in a row, and when last.
        sealed class Braced { public Entity Golem; public int Hits; public float At; }
        readonly List<Braced> braced = new List<Braced>();

        // ApplyMeleeDamage, once for each golem a swing hits: how long this hit pushes it. 0 = it braces.
        float PushSecondsFor(Entity golem)
        {
            float seconds = PushSeconds;
            if (hitSwing == null || !hitSwing.Braces || dualMelee.BraceFrom <= 0) return seconds;
            float now = Time.ElapsedTime;
            Braced row = null;
            for (int i = braced.Count - 1; i >= 0; i--)
            {
                Braced old = braced[i];
                if (!old.Golem.IsAlive || now - old.At > Math.Max(0f, dualMelee.BraceSeconds)) braced.RemoveAt(i);
                else if (MechCombatTargets.Same(old.Golem, golem)) row = old;
            }
            if (row == null) { row = new Braced { Golem = golem }; braced.Add(row); }
            row.Hits++;
            row.At = now;
            return row.Hits >= dualMelee.BraceFrom ? 0f : seconds;
        }

        // ---- a dash (MechPlayer.DashAttacks.cs) ------------------------------------------------ //

        // CancelMeleeForDash, after StopMelee. cutBeforeHit: a hit was still to come. landed: another hit of the same move
        // had landed already. A step cut before its first hit is played again; after it, the step is used up.
        void DashDualCombo(bool cutBeforeHit, bool landed)
        {
            if (cutBeforeHit && !landed && lastAttackDual) dualCombo.Undo();
            else if (!dualCombo.IsGoing(Time.ElapsedTime)) dualCombo.Reset();   // too late already: the dash must not bring it back
            lastAttackDual = false;                                             // a second dash has nothing to undo
        }
    }
}
