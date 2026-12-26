/*************************************************************************
* \file:         MechPlayer.DashAttacks.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          23 December 2026
* \version       1.0
* \brief         MechPlayer, part: what a dash does to attacks. The numbers are
*                under "Attacks in a dash" in the Dash Look fold-out.
*
* \details
*    1. No melee attack starts in a dash, or for Melee Recovery seconds after
*       it (DashBlocksMelee, asked by TryUseWeapon). A click meanwhile is kept
*       like one during a swing (BufferMelee), and starts when that is over.
*
*    2. A dash cancels the melee attack that is running (StopMelee). A hit
*       whose moment in the clip has come still counts; one that has not is
*       dropped, with its damage, ground crack and effects.
*
*    3. The combo survives the dash for Combo Keep seconds. A swing cancelled
*       before its hit is played again, or dashing would be a quick way to the
*       thrust; after its hit the next swing is the next step.
*
*    4. A ranged weapon fired just before the dash, or in it, keeps the model
*       from turning into the dash (DashKeepsFacing, asked by UpdateDashLean).
*
*    Order in a frame: the hits that are due are dealt (UpdateAbilities), then
*    attacks start (UpdateAttacks), then the dash starts (Tick). So a hit that
*    is due in the frame of the dash has already landed when StopMelee runs.
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    public sealed partial class MechPlayer
    {
        const float SwingCutSeconds = 0.12f;    // a cancelled swing blends to rest in this: a little quicker than the clips' own 0.15
        float meleeFreeAt = -100f;              // body clock: melee may start again
        int keptComboStep;                      // which swing of the combo comes next after a dash; 0 = none kept
        float keptComboUntil;                   // Time.ElapsedTime: and until when
        float rangedFiredAt = -100f;            // Time.ElapsedTime
        bool dashKeepsFacing;

        /// <summary>A dash, or the recovery after it, stops melee attacks right now.</summary>
        public bool DashBlocksMelee { get { return IsQuickBoosting || bodyClock < meleeFreeAt; } }

        // Tick, on the frame a dash starts.
        void CancelMeleeForDash()
        {
            // The combo as AnimateBodyAttack counts it, asked before StopMelee forgets the swing. Not a pair's: that one is
            // kept by DashDualCombo, and its finishers have step numbers that one weapon alone must never play.
            bool combo = !lastAttackDual && ClipTimed(lastBodyKind)
                      && Time.ElapsedTime - lastBodyAttackAt <= lastBodyInterval + Math.Max(0f, comboResetSeconds);
            bool landed = dualMove != null && dualMoveLanded;   // asked before StopMelee ends the move
            bool cutBeforeHit = StopMelee(SwingCutSeconds);
            PullStuckWeaponForDash();                           // a mace in the floor comes along (MechPlayer.StuckMace.cs)
            DashDualCombo(cutBeforeHit, landed);                // a melee weapon on both arms (MechPlayer.DualMelee.cs)
            if (combo) keptComboStep = cutBeforeHit ? lastBodyCombo : NextComboStep(lastBodyKind, lastBodyCombo);
            // No swing since the last dash: what that one kept goes on, unless its time has run out.
            else if (Time.ElapsedTime > keptComboUntil) keptComboStep = 0;
            lastBodyAttackAt = -100f;           // from here only the kept step continues the combo
        }

        // Tick, every frame of a dash, its last one included: what follows is counted from the end of the dash.
        void HoldMeleeInDash()
        {
            if (dashLook == null) return;
            meleeFreeAt = bodyClock + Math.Max(0f, dashLook.MeleeRecovery);
            keptComboUntil = Time.ElapsedTime + Math.Max(0f, dashLook.ComboKeep);
            dualCombo.KeepUntil(keptComboUntil);
        }

        // sword 1, 2, 3, 1, ...; mace slam 1, 2, 1-chained, 2, ...
        static int NextComboStep(int kind, int step)
        {
            return kind == MechAnimation.Mace ? (step == 2 ? 3 : 2) : step % 3 + 1;
        }

        // AnimateBodyAttack: the step a dash kept for this attack, or 0. Asked once: any body attack uses it up.
        int TakeKeptComboStep(int side, int kind, float now)
        {
            int step = now <= keptComboUntil && side == lastBodySide && kind == lastBodyKind ? keptComboStep : 0;
            keptComboStep = 0;
            return step;
        }

        // Ends every melee attack: the hits still to come, the clips, the trails and the click kept for the next one.
        // blendSeconds: how long the parts take to go back to rest. True if the hit of a combo step was still to come.
        bool StopMelee(float blendSeconds)
        {
            bool hitWaiting = false;
            for (int i = pendingMelee.Count - 1; i >= 0; i--)
            {
                PendingMelee pending = pendingMelee[i];
                if (pending.HitCame) continue;      // its moment has played: UpdatePendingMelee deals it
                // Not the Spinner's mace combo: it has no steps, and would mark the other arm's last sword swing as cut.
                // With a sword on the other arm its turns are steps (MechPlayer.DualMelee.cs), so there it counts.
                if (IsBodyMoveWeapon(pending.Weapon) && (!pending.Combo || lastAttackDual)) hitWaiting = true;
                if (motionValues != null && motionValues.LogSwings && pending.SwingState != null)
                    Log.Info((pending.Swing != null ? pending.Swing.Name : pending.SwingState) + ": cancelled before its hit");
                pendingMelee.RemoveAt(i);
            }
            bufferedMelee = null;
            meleeWeapon = null; meleeTarget = null; // a hit box still sliding out
            punchWeapon = null;                     // the punchy arm's follow-up punches
            allRoundWeapon = null;                  // the Spinner's sword hit 3 stops hitting what comes near

            Animator torso = AnimatorOf(TorsoVisual());
            bool swinging = hitWaiting || activeSwing != null || maceCombo.Running || maceHeld
                         || dualMove != null || (torso != null && IsSwingState(NewestState(torso)));
            if (dualMove != null)
            {
                // Both arms waited for the end of the move (BeginDualMove). A finisher's recovery is long, and a dash is
                // the way out of it, so neither arm may go on waiting for what no longer plays.
                foreach (MechWeapon arm in new[] { ArmWeapon(0), ArmWeapon(1) }) if (arm != null) arm.SetReadyIn(Time.ElapsedTime, 0f);
            }
            dualMove = null;                        // its hits that have not started are lost
            ForgetSwing();                          // its clip speed and its slow walk
            if (!swinging) return false;

            foreach (TrailRun run in trailRuns) if (run.Part.Entity.IsAlive) SetTrail(run.Part, false);
            trailRuns.Clear();

            float now = Time.ElapsedTime;
            // Free for the next attack; that a dash is running is asked separately (DashBlocksMelee).
            bodyMoveFreeAt = bodyClock; bodyMoveCancelState = null;
            torsoBusyUntil = now;
            if (meleeFollowsAnimation && bodyMoveWeapon != null) bodyMoveWeapon.SetReadyIn(now, 0f);
            maceCombo.Stop();
            if (maceHeld) LetGoMace(torso);
            maceHeldWeapon = null;

            RestPart(torso, "Idle", blendSeconds);
            RestPart(PartModelAnimator(MechSocket.Head), "Idle", blendSeconds);
            // The arms' own models: the mace swings with the torso, and a blaster points outward for the Spinner's sword hit 3.
            RestPart(PartModelAnimator(MechSocket.ArmL), "Hold", blendSeconds);
            RestPart(PartModelAnimator(MechSocket.ArmR), "Hold", blendSeconds);
            return hitWaiting;
        }

        // One part goes back to its rest state, if it swings or was told to this very frame.
        static void RestPart(Animator part, string rest, float blendSeconds)
        {
            if (part == null) return;
            // The engine blends first and sets triggers after it, so one asked for this frame would start the swing again.
            bool asked = false;
            foreach (string trigger in SwingTriggers)
                if (part.HasParameter(trigger)) { part.ResetTrigger(trigger); asked = true; }
            if (!asked || !IsSwingState(NewestState(part)) || !part.HasState(rest)) return;
            part.CrossFade(rest, blendSeconds);
        }
        static readonly string[] SwingTriggers = { "Attack", "SwordSpin" };

        // The state an animator plays or, while it blends, the one it goes to.
        static string NewestState(Animator part)
        {
            string next = part.NextStateName;
            return next.Length > 0 ? next : part.StateName;
        }

        // The sword's and the mace's states by the names Tools/make_controllers.py gives them: "Sword...", "Mace..." on
        // the torso and the head, "Slam..." and "Spin_..." on the mace, "SwordSpin3_..." on a blaster. The Spin ability's
        // states are "SpinStart", "SpinLoop" and "SpinEnd": those play on.
        static bool IsSwingState(string state)
        {
            return state.StartsWith("Sword", StringComparison.Ordinal) || state.StartsWith("Mace", StringComparison.Ordinal)
                || state.StartsWith("Slam", StringComparison.Ordinal) || state.StartsWith("Spin_", StringComparison.Ordinal);
        }

        // TryUseWeapon, once an attack is accepted. The tentacles, the shield and the other special parts do not aim, so
        // they do not count as ranged. The throwing axe does.
        void NoteRangedAttack(MechWeapon weapon, float now)
        {
            if (weapon.Def.Attack == MechAttackType.Projectile || weapon.Def.Attack == MechAttackType.Splash) rangedFiredAt = now;
        }

        // UpdateDashLean, every frame. Decided for the whole dash: a shot from just before it would otherwise run out
        // half-way, and the model would turn then.
        void UpdateDashFacing(bool started)
        {
            if (started || !IsQuickBoosting) dashKeepsFacing = false;
            if (IsQuickBoosting && Time.ElapsedTime - rangedFiredAt < dashLook.KeepFacing) dashKeepsFacing = true;
        }

        // Respawn: nothing of the last life's attacks or dash carries over.
        void ResetDashAttacks()
        {
            StopMelee(0f);
            EndStuckWeapon();
            ForgetDualCombo();
            pendingMelee.Clear();                   // also a hit whose moment had come
            lastBodyAttackAt = -100f;               // the first swing starts a new combo
            keptComboStep = 0;
            meleeFreeAt = rangedFiredAt = -100f;
            dashKeepsFacing = false;
        }
    }
}
