/*************************************************************************
* \file:         MechPlayer.Swings.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          22 December 2026
* \version       1.1
* \brief         MechPlayer, part: motion values. Every sword and mace swing
*                of the Golem Torso has its own damage, timing, freeze, push,
*                shake and movement, tuned in one list in the Inspector.
*
* \details
*    Unity keeps numbers like these on the clip (animation events) or in a
*    ScriptableObject per attack; here they are one list on the mech
*    (Motion Values, on the MechPlayer script), so a swing can be tuned while
*    the game plays: a changed number counts from the next swing on. Edits
*    made during Play are lost on Stop, like Unity's: tick Log Swings to have
*    the whole list printed, and type the good numbers in again.
*
*    How a swing uses its row:
*      1. AnimateBodyAttack (MechBodyAnimation.cs) picks the clip and asks
*         FindSwing for its row, by the name of the animator state. No row,
*         Use Swing Values off, or the Spinner torso: it plays as it always
*         did, and nothing below runs.
*      2. PaceSwing plays the clip faster or slower so that its Hit comes
*         after Wind Up seconds. The damage still lands on the clip's own Hit
*         event, so what is seen and what hits cannot drift apart.
*      3. On the Hit, EndSwing puts the clip back at its own speed and keeps
*         the body busy for Recovery seconds (this replaces the clip's Cancel).
*      4. While the hit is dealt, hitSwing is the row it came from. MeleeHit,
*         ApplyMeleeDamage, ConfirmHit and PlayGroundImpact read it. It is
*         null at every other time, so nothing else can pick it up.
*
*    A swing works on a copy of its row (FindSwing): the Mace Style changes
*    the copy, and an edit in the middle of a swing waits for the next one.
*
*    Knockback: only the last hit of a combo knocks a golem away, every other
*    hit nudges it (PendingMelee.Nudge). The sword's third swing is a last hit;
*    a mace's combo has none, so its slams nudge a bit more (Mace Push). Small
*    Pushes off: one weapon alone uses the Push of its rows again.
*
* \history
*    -v1.0 First version: sword and mace on the Golem Torso.
*    -v1.1 Only the last hit of a combo knocks back.
*
**************************************************************************/
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Crucible.Scripts
{
    /// <summary>Three ways the mace can feel, to compare in game.</summary>
    public enum MaceStyle { Normal, HeavyFirstSlam, WideSlam }

    /// <summary>One swing's numbers: a row of Motion Values' list.</summary>
    [Serializable]
    public sealed class MechSwing
    {
        [Tooltip("Only a label, for this list and the Console")]
        public string Name = "Swing";
        [Tooltip("The torso's animator states this row is for, without _L / _R, with commas between")]
        public string States = "";
        [Min(0f)] [Tooltip("Percent of the weapon's damage")]
        public float Damage = 100f;
        [Min(0.05f)] [Tooltip("Seconds from the click to the hit: the clip is played faster or slower to fit (0.1 to 4 times its speed)")]
        public float WindUp = 0.6f;
        [Min(0f)] [Tooltip("Seconds from the hit until the next attack can start")]
        public float Recovery = 0.15f;
        [Range(0f, 0.1f)] [Tooltip("Hit stop in seconds. MechHitStop never holds longer than 0.1")]
        public float Freeze = 0.07f;
        [Min(0f)] [Tooltip("Metres a golem that survives the hit slides back. With Small Pushes on, only the sword's third swing uses it")]
        public float Push = 3f;
        [Min(0f)] [Tooltip("Times the usual camera shake of a hit (Hit Shake)")]
        public float Shake = 1f;
        [Min(0.1f)] [Tooltip("Times the usual width of the hit area. The mace's ground crack grows with it")]
        public float HitWidth = 1f;
        [Range(0f, 100f)] [Tooltip("Percent of the walking speed until the hit. Needs Slow Walking")]
        public float WalkSpeed = 100f;
        [Min(0f)] [Tooltip("Metres the mech leaps forward, landing with the hit. Needs Swings Leap")]
        public float Leap = 0f;
        // Set for a hit of the two-mace chain, not in the list: golems brace against it (MechPlayer.DualMelee.cs).
        [NonSerialized] public bool Braces;
        // Set for a hit of a combo move, not in the list: the mace stays in the floor (MechPlayer.StuckMace.cs).
        [NonSerialized] public bool Sticks;
        // The same: it hits everything around the mech, not only what is in front (AllRoundMeleeHit).
        [NonSerialized] public bool AllRound;
        // The same: it lands in the air, and a lance of light this long comes out of it (MechPlayer.FinisherEffects.cs).
        [NonSerialized] public bool InAir;
        [NonSerialized] public float Lance;

        /// <summary>A swing's own copy, so an edit or the Mace Style never changes a swing in progress or the list.</summary>
        public MechSwing Copy() { return (MechSwing)MemberwiseClone(); }

        /// <summary>
        /// Whether this row is for `state` (its name without _L / _R). Whole names are compared:
        /// "MaceSlam1_Attack" is also the start of "MaceSlam1_AttackChain", which is another swing.
        /// </summary>
        public bool IsFor(string state)
        {
            if (string.IsNullOrEmpty(States)) return false;
            foreach (string name in States.Split(','))
                if (name.Trim() == state) return true;
            return false;
        }
    }

    /// <summary>The switches and the list, as one fold-out on the MechPlayer script.</summary>
    [Serializable]
    public sealed class MotionValues
    {
        [Tooltip("Off: every swing plays as it did before motion values")]
        public bool UseSwingValues = true;
        [ShowIf("UseSwingValues")] [Tooltip("On: each swing's Walk Speed counts, from the click to the hit")]
        public bool SlowWalking = true;
        [ShowIf("UseSwingValues")] [Tooltip("On: each swing's Leap counts")]
        public bool SwingsLeap = false;
        [ShowIf("UseSwingValues")] [Tooltip("Normal: the list as it is. Heavy First Slam: slam 1 is slower and hits harder. Wide Slam: every slam hits a wider area")]
        public MaceStyle MaceStyle = MaceStyle.Normal;
        [ShowIf("MaceStyle", Crucible.Scripts.MaceStyle.HeavyFirstSlam)] [Min(0.05f)] [Tooltip("Slam 1's Wind Up in this style")]
        public float HeavyWindUp = 1f;
        [ShowIf("MaceStyle", Crucible.Scripts.MaceStyle.HeavyFirstSlam)] [Min(0f)] [Tooltip("Slam 1's Damage in this style, percent")]
        public float HeavyDamage = 240f;
        [ShowIf("MaceStyle", Crucible.Scripts.MaceStyle.WideSlam)] [Min(0.1f)] [Tooltip("Times each slam's Hit Width in this style")]
        public float WideHitWidth = 1.5f;
        [ShowIf("SwingsLeap")] [Min(0.02f)] [Tooltip("A leap takes this long, just before the hit")]
        public float LeapSeconds = 0.15f;
        // Only the last hit of a combo knocks a golem away, or the next swing would miss it. The seconds are short because a
        // golem cannot walk while it is pushed: with the usual 0.9 a row of small pushes would hold it in place.
        [ShowIf("UseSwingValues")] [Tooltip("On: with one sword or mace, only the sword's third swing knocks a golem away, and every other swing just nudges it. Off: each swing has its own Push. Combos of two weapons always nudge (Dual Melee)")]
        public bool SmallPushes = true;
        [Min(0f)] [Tooltip("Metres a golem slides back from a hit that has more of its combo to come")]
        public float EarlyPush = 0.15f;
        [Min(0f)] [Tooltip("The same for the maces' slams, one mace alone or two: their combo has no last hit")]
        public float MacePush = 0.3f;
        [Min(0.05f)] [Tooltip("Such a small push takes this long, and the golem cannot walk meanwhile")]
        public float SmallPushSeconds = 0.2f;
        [Tooltip("Prints every sword and mace swing that lands to the Console (not Spin's blades). Ticking it also prints the whole list")]
        public bool LogSwings = false;

        public MechSwing[] Swings =
        {
            new MechSwing { Name = "Sword Slash 1", States = "SwordSlash1_Attack",
                            Damage = 115f, WindUp = 0.45f, Recovery = 0.12f, Freeze = 0.04f, Push = 1f, Shake = 0.5f },
            new MechSwing { Name = "Sword Slash 2", States = "SwordSlash2_Attack",
                            Damage = 115f, WindUp = 0.40f, Recovery = 0.15f, Freeze = 0.05f, Push = 1f, Shake = 0.5f },
            new MechSwing { Name = "Sword Thrust 3", States = "SwordThrust3_Attack",
                            Damage = 180f, WindUp = 0.90f, Recovery = 0.50f, Freeze = 0.10f, Push = 5f, Shake = 2f, HitWidth = 0.6f, WalkSpeed = 60f, Leap = 2f },
            new MechSwing { Name = "Mace Slam 1", States = "MaceSlam1_Attack",
                            Damage = 150f, WindUp = 0.83f, Recovery = 0.30f, Freeze = 0.10f, Push = 1f, Shake = 2f, WalkSpeed = 60f },
            new MechSwing { Name = "Mace follow-ups", States = "MaceSlam2_Attack, MaceSlam1_AttackChain",
                            Damage = 90f, WindUp = 0.69f, Recovery = 0.17f, Freeze = 0.08f, Push = 1f, Shake = 1.3f },
        };
    }

    public sealed partial class MechPlayer
    {
        public MotionValues motionValues = new MotionValues();

        // The swing in progress, from the click to its hit (null: none, or one without a row).
        MechSwing activeSwing;
        bool activeSwingSlows, activeSwingLeaps;   // Slow Walking and Swings Leap as they were at the click: a tick counts from the next swing on
        float activeSwingHitAt;       // when its hit is due, on the body clock (it stands still in a hit stop, as the clips do)
        float activeSwingLeapt;       // how much of the leap is done, 0 to 1
        // The parts whose clips play at the swing's pace, to be put back after it. Entities and not Animators:
        // a part can be swapped off in between, and AnimatorOf asks whether it is still there.
        readonly List<Entity> pacedParts = new List<Entity>();

        // The swing whose hit is being dealt this moment, null otherwise (like hitSoundPart).
        MechSwing hitSwing;
        float? hitNudge;              // the same moment: a hit that only nudges, by this many metres; null for one that knocks back
        PendingMelee loggedHit;       // the same hit for Log Swings, which also prints swings without a row
        int loggedVictims;
        int hitVictims;               // how many enemies it has hit so far, logged or not
        bool wasLoggingSwings;

        // What the hit code multiplies by: 1 unless a swing with a row is hitting right now.
        float SwingDamageScale { get { return hitSwing != null ? Math.Max(0f, hitSwing.Damage) * 0.01f : 1f; } }
        float SwingWidthScale { get { return hitSwing != null ? Math.Max(0.1f, hitSwing.HitWidth) : 1f; } }
        float SwingShakeScale { get { return hitSwing != null ? Math.Max(0f, hitSwing.Shake) : 1f; } }

        // The speed a pushed golem starts at. It slows evenly to 0 over meleePushSeconds, so it covers
        // speed x seconds / 2: the row's metres turned round.
        float SwingPushSpeed
        {
            get
            {
                // Never quite 0: a front shield goes by the push to know which side a hit comes from (Enemy.ApplyMeleeHit).
                if (hitNudge.HasValue) return Math.Max(0.02f, 2f * Math.Max(0f, hitNudge.Value) / PushSeconds);
                if (hitSwing == null || !(meleePushSeconds > 0f)) return meleeImpulseSpeed;
                return 2f * Math.Max(0f, hitSwing.Push) / meleePushSeconds;
            }
        }

        // How long the hit being dealt pushes a golem.
        float PushSeconds { get { return hitNudge.HasValue ? Math.Max(0.05f, motionValues.SmallPushSeconds) : meleePushSeconds; } }

        // This hit only nudges, because the combo goes on after it.
        void Nudge(PendingMelee hit, float metres)
        {
            if (hit == null) return;
            hit.Nudge = metres;
            if (hit.Swing != null) hit.Swing.Push = metres;   // its own copy of the row: for Log Swings
        }

        // AnimateBodyAttack: a swing of one sword or mace by itself was started. combo: which of the weapon's own swings.
        void NudgeSingle(MechWeapon weapon, int kind, int combo)
        {
            if (motionValues == null || !motionValues.UseSwingValues || !motionValues.SmallPushes) return;
            if (kind == MechAnimation.Mace) Nudge(NewestPending(weapon), motionValues.MacePush);
            else if (kind == MechAnimation.Sword && combo < 3) Nudge(NewestPending(weapon), motionValues.EarlyPush);
        }

        /// <summary>
        /// WalkSpeed's factor: the swing's Walk Speed until its hit, 1 otherwise. A dash is left alone: it blends
        /// back into walking at the end, and a slow swing would shorten it.
        /// </summary>
        float SwingWalkFactor
        {
            get
            {
                if (activeSwing == null) return DualWalkFactor;   // a finisher slows walking to its end (MechPlayer.DualMelee.cs)
                if (!activeSwingSlows || IsQuickBoosting) return 1f;
                return MechMath.Clamp01(activeSwing.WalkSpeed * 0.01f);
            }
        }

        // AnimateBodyAttack: a copy of the row for this swing, with the Mace Style on it. null = play as before:
        // the switch is off, no row has this state, or it is the Spinner torso (its swings are not in the list yet).
        MechSwing FindSwing(string state, int kind, int combo)
        {
            MotionValues values = motionValues;
            if (values == null || !values.UseSwingValues || values.Swings == null || torsoRig != null || string.IsNullOrEmpty(state)) return null;
            // One row for both arms: the left and right clips are mirrored copies.
            string name = state.EndsWith("_L", StringComparison.Ordinal) || state.EndsWith("_R", StringComparison.Ordinal)
                        ? state.Substring(0, state.Length - 2) : state;
            foreach (MechSwing row in values.Swings)
            {
                if (row == null || !row.IsFor(name)) continue;
                MechSwing swing = row.Copy();
                if (kind == MechAnimation.Mace && values.MaceStyle == MaceStyle.HeavyFirstSlam && combo == 1)
                {
                    swing.WindUp = values.HeavyWindUp;
                    swing.Damage = values.HeavyDamage;
                }
                if (kind == MechAnimation.Mace && values.MaceStyle == MaceStyle.WideSlam) swing.HitWidth *= values.WideHitWidth;
                return swing;
            }
            return null;
        }

        // AnimateBodyAttack, with the clip's times at its own speed: sets the pace that puts its Hit at Wind Up, and
        // returns the times the swing really has. weaponModel: the swinging arm's model (the mace has a clip of its
        // own; the sword has none and simply follows the torso).
        MoveClip PaceSwing(MechSwing swing, Animator torso, Animator weaponModel, MoveClip clip)
        {
            float rate = MechMath.Clamp(clip.Hit / Math.Max(0.05f, swing.WindUp), 0.1f, 4f);   // AttackSpeed's own limits
            if (MechAnimation.AttackSpeed(torso, rate))
            {
                pacedParts.Add(torso.Entity);
                // Every part of the mech plays the move together, or the legs, the head and the mace fall out of step.
                PacePart(legsAnimator, rate);
                PacePart(PartModelAnimator(MechSocket.Head), rate);
                PacePart(weaponModel, rate);
            }
            else
            {
                rate = 1f;   // this torso cannot change its speed: the hit stays where its clip has it
                if (FirstTime("no AttackSpeed")) Log.Warning("MechPlayer: the torso's animator has no AttackSpeed parameter, so Wind Up changes nothing.");
            }

            float authoredHit = clip.Hit;
            clip.Hit = authoredHit / rate;
            // The trail: up to the hit at the swing's pace, after it at the clip's own (EndSwing).
            clip.TrailFrom = SwingTime(clip.TrailFrom, authoredHit, rate);
            clip.TrailUntil = SwingTime(clip.TrailUntil, authoredHit, rate);
            // Recovery takes the place of the clip's Cancel, so its event must not free the body as well.
            clip.Cancel = clip.Hit + Math.Max(0f, swing.Recovery);
            clip.CancelState = null;

            activeSwing = swing;
            activeSwingSlows = motionValues.SlowWalking;
            activeSwingLeaps = motionValues.SwingsLeap;
            activeSwingHitAt = bodyClock + clip.Hit;
            activeSwingLeapt = 0f;
            return clip;
        }

        void PacePart(Animator part, float rate)
        {
            if (MechAnimation.AttackSpeed(part, rate)) pacedParts.Add(part.Entity);
        }

        // When a moment of the clip comes, with the part before the hit played at `rate` and the rest at 1.
        static float SwingTime(float authored, float authoredHit, float rate)
        {
            return authored <= authoredHit ? authored / rate : authoredHit / rate + (authored - authoredHit);
        }

        // AnimateBodyAttack: ties the hit it just queued (WaitForHit) to its row, and to what Log Swings says about it.
        void TieHitToSwing(MechWeapon weapon, MechSwing swing, string state)
        {
            for (int i = pendingMelee.Count - 1; i >= 0; i--)   // the newest of this weapon, as WaitForHit takes it
            {
                if (pendingMelee[i].Weapon != weapon) continue;
                pendingMelee[i].Swing = swing;
                pendingMelee[i].SwingState = state;
                pendingMelee[i].ClickedAt = Time.ElapsedTime;
                return;
            }
        }

        // The wind-up is over: the hit lands now, or it never will (the weapon was swapped off, a new swing started).
        // The clips play on at their own speed, walking is free again and the recovery starts counting. It starts
        // here and not at the click, so a hit that lands a frame late never eats into it.
        void EndSwing()
        {
            if (activeSwing == null) return;
            // Never quite 0: ForgetSwing's speed change reaches the animators at the end of this frame, and a swing started
            // before that would read its clip's times at this swing's pace. A thousandth keeps the body until the next frame.
            float recovery = Math.Max(0.001f, activeSwing.Recovery);
            ForgetSwing();
            bodyMoveFreeAt = bodyClock + recovery;
            // The combo of two weapons waits from when the body is free. One that has run out stays so.
            float now = Time.ElapsedTime;
            if (dualCombo.IsGoing(now)) dualCombo.KeepUntil(now + recovery + Math.Max(0f, comboResetSeconds));
        }

        void ForgetSwing()
        {
            activeSwing = null;
            foreach (Entity part in pacedParts) MechAnimation.AttackSpeed(AnimatorOf(part), 1f);
            pacedParts.Clear();
        }

        // Death and Respawn: the swing in progress is dropped and its hit with it (the body clock stands still while
        // the mech is dead, so the hit would otherwise land after the respawn).
        void CancelSwing()
        {
            ForgetDualCombo();
            if (activeSwing == null) return;
            ForgetSwing();
            for (int i = pendingMelee.Count - 1; i >= 0; i--)
                if (pendingMelee[i].Swing != null) pendingMelee.RemoveAt(i);
            bodyMoveFreeAt = bodyClock;
        }

        // Round the moment a waiting hit is dealt (UpdatePendingMelee), so that the hit code finds its row.
        void BeginSwingHit(PendingMelee hit)
        {
            hitSwing = hit.Swing;
            hitNudge = hit.Nudge;
            loggedHit = motionValues != null && motionValues.LogSwings && hit.SwingState != null ? hit : null;
            loggedVictims = 0;
            hitVictims = 0;
        }

        void EndSwingHit()
        {
            // An all-round hit (the Spinner's sword hit 3) stays live for a while, so it cannot say this yet.
            if (loggedHit != null && loggedVictims == 0 && (!loggedHit.AllRound || hitSwing != null))   // a pair's all-round hit is one moment
                Log.Info(SwingLogStart() + "hit nothing");
            hitSwing = null;
            hitNudge = null;
            loggedHit = null;
        }

        // Tick: this frame's part of the leap, in metres. It runs over the last LeapSeconds before the hit, fast first
        // and slowing down: on the frame of the hit the mech freezes, and what is left of the leap then is lost, so
        // the end of it must be small. Called on a hook pull's frames too (the step unused), so that part is never made up.
        Vector3 SwingLeapStep(float deltaTime)
        {
            if (activeSwing == null || !activeSwingLeaps || !(activeSwing.Leap > 0f)) return Vector3.Zero;
            float seconds = Math.Max(0.02f, motionValues.LeapSeconds);
            float left = 1f - MechMath.Clamp01((bodyClock - (activeSwingHitAt - seconds)) / seconds);
            float done = 1f - left * left;
            float step = (done - activeSwingLeapt) * activeSwing.Leap;
            activeSwingLeapt = done;   // counted even when refused below, or it would be made up in one jump later
            if (step <= 0f || !(deltaTime > 0f) || IsQuickBoosting || !IsGrounded) return Vector3.Zero;

            Vector3 forward = MechMath.Flat(Transform.Forward);
            if (forward.Length < 1e-3f) return Vector3.Zero;
            forward = forward.Normalized;
            // Stop at an enemy: the CharacterController stops at walls by itself, but it would shove a golem along.
            // The ball is a little thinner than the mech (radius 0.9), so a golem beside it does not hold it back, and low:
            // most golems are 0.5 to 1 m tall.
            // The controller keeps the speed it is given for whole physics steps, so what this frame can really cover is
            // the speed times the steps it may last, which is more than `step` above 60 fps.
            float steps = (float)Math.Ceiling(deltaTime / PhysicsStep - 0.01f);
            float covered = step * Math.Max(1f, steps) * PhysicsStep / deltaTime;
            RaycastHit enemy;
            if (Physics.SphereCast(FeetPosition() + Vector3.Up * LeapProbeHeight, LeapProbeRadius, forward, out enemy,
                                   covered + LeapStopGap, LayerMask.GetMask(PhysicsLayer.Enemy), Entity))
                step *= MechMath.Clamp01((enemy.Distance - LeapStopGap) / covered);
            return forward * step;
        }
        const float LeapProbeHeight = 0.8f, LeapProbeRadius = 0.7f, LeapStopGap = 0.35f;   // metres; the height is from the feet
        const float PhysicsStep = 1f / 60f;   // seconds (ECSPhysicsSystem's kFixedDeltaTime)

        // --- Log Swings ---------------------------------------------------------------------- //

        // UpdateBodyAnimation, every frame: ticking the box prints the whole list, to be copied before Stop.
        void UpdateSwingLog()
        {
            bool logging = motionValues != null && motionValues.LogSwings;
            if (logging && !wasLoggingSwings) LogSwingList();
            wasLoggingSwings = logging;
        }

        void LogSwingList()
        {
            MotionValues v = motionValues;
            Log.Info("Motion values: Use Swing Values " + (v.UseSwingValues ? "on" : "off") + ", Slow Walking "
                     + (v.SlowWalking ? "on" : "off") + ", Swings Leap " + (v.SwingsLeap ? "on" : "off") + ", Mace Style " + v.MaceStyle + ", heavy " + Num(v.HeavyWindUp) + " s "
                     + Num(v.HeavyDamage) + "%, wide x" + Num(v.WideHitWidth) + ", leap " + Num(v.LeapSeconds) + " s");
            if (v.Swings == null) return;
            foreach (MechSwing s in v.Swings)
                if (s != null)
                    Log.Info("  " + s.Name + ": damage " + Num(s.Damage) + "%, wind-up " + Num(s.WindUp) + " s, recovery " + Num(s.Recovery)
                             + " s, freeze " + Num(s.Freeze) + " s, push " + Num(s.Push) + " m, shake x" + Num(s.Shake) + ", width x"
                             + Num(s.HitWidth) + ", walk " + Num(s.WalkSpeed) + "%, leap " + Num(s.Leap) + " m");
        }

        // MeleeHit and AllRoundMeleeHit, once per enemy hit, after the damage: what it did and what the enemy has left.
        void LogSwingHit(Entity victim, float damage)
        {
            hitVictims++;
            if (loggedHit == null) return;
            loggedVictims++;
            CombatHealth health = CombatHealth.Find(victim);
            Log.Info(SwingLogStart() + Num(damage) + " damage to " + victim.Name
                     + (health == null ? "" : health.IsDead ? ", killed" : ", " + Num(health.CurrentHealth) + " health left"));
        }

        // "Sword Slash 1, 0.45 s after the click: ". The time is measured, so it shows whether Wind Up came out right.
        string SwingLogStart()
        {
            return (loggedHit.Swing != null ? loggedHit.Swing.Name : loggedHit.SwingState + " (no swing values)") + ", "
                   + (Time.ElapsedTime - loggedHit.ClickedAt).ToString("0.00", CultureInfo.InvariantCulture) + " s after the click: ";
        }

        // Always a point for decimals, whatever the PC's language.
        static string Num(float value) { return value.ToString("0.##", CultureInfo.InvariantCulture); }
    }
}
