/*************************************************************************
* \file:         MechPlayer.DualMelee.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          24 December 2026
* \version       1.2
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
*    Two maces. The chain has no end, so it winds up: each step plays at the
*    next number of Twin Mace Speeds, and stays at the last. A push stops a
*    golem from walking for meleePushSeconds and every hit starts that again,
*    so a chain faster than that would hold a golem for good. So it braces:
*    from Brace From bonks in a row on it, they still hurt but no longer push,
*    until none has hit it for Brace Seconds. The mech counts (it knows which
*    hit is a bonk); a golem only gets a push of no length.
*
*    Not for the Spinner Torso (its mace combo is one long spin), nor with a
*    gun, an axe or nothing on one arm: then everything is as it was.
*
* \history
*    -v1.0 First version.
*    -v1.1 Two maces: the chain speeds up, and a golem braces against it.
*    -v1.2 Finishers hit sooner and recover for longer; a dash gets out of that.
*          The big bonk is one hit, by the arm that was clicked.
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
        [Range(0f, 5f)] [Tooltip("The hit's own animation: the Combo number of its state on the Golem Torso (4: MaceCrush_Attack, SwordSkewer_Attack; 5: MaceBonk_Attack). 0, or a torso without that state: the Stand In plays")]
        public int OwnSwing = 0;
        [Min(0.05f)] [Tooltip("Seconds from the click to this hit")]
        public float At = 0.5f;
        [Min(0f)] [Tooltip("Percent of the weapon's damage")]
        public float Damage = 100f;
        [Range(0f, 0.1f)] [Tooltip("Hit stop in seconds. MechHitStop never holds longer than 0.1")]
        public float Freeze = 0.05f;
        [Min(0f)] [Tooltip("Metres a golem that survives the hit slides back")]
        public float Push = 1f;
        [Min(0f)] [Tooltip("Times the usual camera shake of a hit (Hit Shake)")]
        public float Shake = 1f;
        [Min(0.1f)] [Tooltip("Times the usual width of the hit area. The mace's ground crack grows with it")]
        public float HitWidth = 1f;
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
            Hits = new[] { new ComboHit { StandIn = 1, At = 0.60f, Damage = 100f, Freeze = 0.06f, Push = 1f, Shake = 1.3f } },
        };

        [ShowIf("UseDualCombos")] [Tooltip("Two maces: how fast the first, second, third ... hit of the chain plays. The last number goes on for as long as the chain does")]
        public float[] TwinMaceSpeeds = { 1f, 1.1f, 1.2f };
        [ShowIf("UseDualCombos")] [Min(0f)] [Tooltip("Two maces: from this many hits in a row on the same golem, they no longer push it, so it can walk again. 0 = they always push")]
        public int BraceFrom = 3;
        [ShowIf("UseDualCombos")] [Min(0f)] [Tooltip("A golem not hit by the chain for this many seconds can be pushed again")]
        public float BraceSeconds = 1f;

        [ShowIf("UseDualCombos")] [Tooltip("Two swords: these in order, with the arms taking turns. The last one ends the combo")]
        public ComboMove[] TwinSword =
        {
            Cut("Cut 1", 1), Cut("Cut 2", 1), Cut("Cut 3", 2), Cut("Cut 4", 2),
            new ComboMove
            {
                Name = "Cross cut", Recovery = 0.79f, WalkSpeed = 60f,
                Hits = new[] { new ComboHit { Arm = ComboArm.Both, StandIn = 1, At = 0.56f, Damage = 165f, Freeze = 0.10f, Push = 1.1f, Shake = 2f } },
            },
        };

        [ShowIf("UseDualCombos")] [Tooltip("The finisher of a sword and a mace when the SWORD started the combo, whichever arm holds it")]
        public ComboMove SwordFirst = new ComboMove
        {
            // The mace is swung up from beside the leg, round and over in one high arc, and down into the floor. Then the slow
            // part: it sticks. Its clip was made for the hit at 1.18 s, and the arm's tug for the mace coming home
            // Stuck Seconds + Return Seconds after it.
            Name = "Big bonk", Recovery = 1.20f, WalkSpeed = 60f,
            Hits = new[] { new ComboHit { Arm = ComboArm.Other, StandIn = 1, OwnSwing = MechAnimation.BonkSwing, At = 1.18f, Damage = 415f, Freeze = 0.10f, Push = 1f, Shake = 2.5f, HitWidth = 1.3f, Sticks = true } },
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
            Name = "Crush and skewer", Recovery = 0.85f, WalkSpeed = 60f,
            Hits = new[]
            {
                // The two clips are one movement cut in two: the mace lands at 0.52 s, the stab at 0.98 s, and the second
                // clip starts where the first is at 0.6 s, so DualLinkSeconds after the first hit. Other times still
                // work, but the seam between the clips shows and the stab plays faster or slower than it was made.
                new ComboHit { StandIn = 1, OwnSwing = MechAnimation.FinisherSwing, At = 0.52f, Damage = 130f, Freeze = 0.05f, Push = 0.4f, Shake = 1.3f, InAir = true },
                new ComboHit { Arm = ComboArm.Other, StandIn = 3, OwnSwing = MechAnimation.FinisherSwing, At = 0.98f, Damage = 395f, Freeze = 0.10f, Push = 5f, Shake = 2f, HitWidth = 0.6f, InAir = true, Lance = 7.5f },
            },
        };

        static ComboMove Cut(string name, int standIn)
        {
            return new ComboMove
            {
                Name = name, Recovery = 0.14f,
                Hits = new[] { new ComboHit { StandIn = standIn, At = 0.24f, Damage = 90f, Freeze = 0.03f, Push = 0.5f, Shake = 0.5f } },
            };
        }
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
        int dualHit;                         // which of its hits is winding up, or landed last
        float dualMoveAt;                    // when it started, on the body clock
        bool dualMoveLanded;                 // one of its hits has landed

        // ---- what a click does ---------------------------------------------------------------- //

        MeleePair PairInArms(out MechWeapon left, out MechWeapon right)
        {
            left = socketWeapons[(int)MechSocket.ArmL];
            right = socketWeapons[(int)MechSocket.ArmR];
            // The moves are timed by the clips, on the Golem Torso's; Spin has the arms for itself.
            if (dualMelee == null || !dualMelee.UseDualCombos || motionValues == null || !meleeFollowsAnimation
                || torsoRig != null || spinning || left == null || right == null) return MeleePair.None;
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
            int steps = kind == MechAnimation.Sword && dualMelee.TwinSword != null ? Math.Max(1, dualMelee.TwinSword.Length) : 0;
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
            if (PairInArms(out left, out right) == MeleePair.Mixed) move = kind == MechAnimation.Sword ? dualMelee.SwordFirst : dualMelee.MaceFirst;
            else if (kind == MechAnimation.Mace) move = dualMelee.TwinMace;
            else move = dualMelee.TwinSword != null && step.Count < dualMelee.TwinSword.Length ? dualMelee.TwinSword[step.Count] : null;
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
            dualMoveSpeed = move == dualMelee.TwinMace ? TwinMaceSpeed(step.Count) : 1f;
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
            dualHit = index;
            ComboHit hit = dualMove.Hits[index];
            bool last = index == dualMove.Hits.Length - 1;
            int arm = hit.Arm == ComboArm.Other ? 1 - dualMoveStep.Arm : dualMoveStep.Arm;
            MechWeapon weapon = ArmWeapon(arm);
            int kind = MechAnimation.WeaponKind(weapon.Def);
            int swingNumber = Math.Max(1, Math.Min(3, hit.StandIn));
            if (hit.OwnSwing > 0 && MechAnimation.HasSwing(AnimatorOf(TorsoVisual()), kind, arm, hit.OwnSwing)) swingNumber = hit.OwnSwing;
            if (index > 0) QueueDualHit(weapon);   // the first is the click's own attack: TryUseWeapon did this

            MechSwing swing = new MechSwing
            {
                Name = dualMove.Hits.Length > 1 ? dualMove.Name + " hit " + (index + 1) : dualMove.Name,
                // Counted from the start of the move, so a frame lost at the first hit does not move the second.
                WindUp = Math.Max(0.05f, dualMoveAt + hit.At / dualMoveSpeed - bodyClock),
                Recovery = last ? Math.Max(0f, dualMove.Recovery) / dualMoveSpeed : DualLinkSeconds,
                Braces = dualMove == dualMelee.TwinMace,
                Sticks = hit.Sticks, InAir = hit.InAir, Lance = hit.Lance,
                Damage = hit.Damage, Freeze = hit.Freeze, Push = hit.Push, Shake = hit.Shake, HitWidth = hit.HitWidth,
                WalkSpeed = dualMove.WalkSpeed,
            };
            PlaySwing(weapon, arm, kind, swingNumber, swing, now);
            if (hit.Arm != ComboArm.Both) return;

            // The other weapon lands with it. Hardly a push of its own, because a second push adds to the first. Not 0: a
            // golem's front shield goes by the push to know which side a hit comes from (Enemy.ApplyMeleeHit).
            MechWeapon second = ArmWeapon(1 - arm);
            QueueDualHit(second);
            PendingMelee first = NewestPending(weapon), with = NewestPending(second);
            if (first == null || with == null) return;
            MechSwing also = swing.Copy();
            also.Push = 0.02f;
            with.State = first.State; with.At = first.At; with.Due = first.Due;
            with.Swing = also; with.SwingState = first.SwingState; with.ClickedAt = first.ClickedAt;
            with.Together = first;
        }

        // What TryUseWeapon does for a click, for a hit the move makes by itself.
        void QueueDualHit(MechWeapon weapon)
        {
            QueueMelee(weapon);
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

        // ---- the golems' brace against two maces ------------------------------------------------ //

        // One golem the chain has hit: how many times in a row, and when last.
        sealed class Braced { public Entity Golem; public int Hits; public float At; }
        readonly List<Braced> braced = new List<Braced>();

        // ApplyMeleeDamage, once for each golem a swing hits: how long this hit pushes it. 0 = it braces.
        float PushSecondsFor(Entity golem)
        {
            if (hitSwing == null || !hitSwing.Braces || dualMelee.BraceFrom <= 0) return meleePushSeconds;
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
            return row.Hits >= dualMelee.BraceFrom ? 0f : meleePushSeconds;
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
