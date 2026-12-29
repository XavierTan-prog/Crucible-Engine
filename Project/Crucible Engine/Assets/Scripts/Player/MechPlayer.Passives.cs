/*************************************************************************
* \file:         MechPlayer.Passives.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          26 December 2026
* \version       1.0
* \brief         MechPlayer, part: what the worn passives do to the mech
*                (Progress/Passive.cs), and its attack speed.
*
* \details
*    Attack speed has two halves:
*      - the wait after a shot (PaceAttack, called once an attack is
*        accepted). A reload keeps its own time;
*      - the swings and the axe's throw. Their clips play faster or slower
*        through the animators' AttackSpeed parameter, which stands at the
*        pace all the time. The scripts ask the animator when a hit comes, so
*        the damage follows by itself. A swing with Motion Values has its own
*        wind-up and recovery, shortened in PaceSwing (MechPlayer.Swings.cs).
*    The pace never changes in the middle of an attack: its times are read
*    from the clips when it starts.
*
*    Not covered: how fast a thrown axe flies, the pauses inside a salvo, and
*    the Spinner's Spin, which has damage per second.
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed partial class MechPlayer
    {
        const string LiveSource = "passives now";
        const float SlowestAttacks = 0.25f, FastestAttacks = 3f;

        float attackPace = 1f;       // x the usual attack speed
        float clipPace = 1f;         // the same, or 1 with a torso whose clips can't change their speed
        int pacedLoadout = -1;       // LoadoutVersion the animators were last set for
        float passiveWalk = 1f;      // x the walking speed
        float movedAt;               // Time.ElapsedTime
        float mostHealth = -1f;      // with No Healing: the health it may have; below 0 = no limit

        /// <summary>Seconds since the player last steered or dashed.</summary>
        public float StoodStillFor(float now) { return now - movedAt; }

        void UpdatePassives(float now)
        {
            // The steering and not the speed: in a hit stop the mech stands although the player is walking.
            if (lastMoveInput || IsQuickBoosting) movedAt = now;
            float attack = 1f, speed = 1f;   // they multiply, as their Changes do (MechStats.cs)
            if (!Health.IsDead)
                foreach (WornPassive one in PlayerProgress.Worn)
                {
                    one.Attack = one.Speed = 0f;
                    one.Active = false;
                    one.Passive.Update(this, one, now);
                    attack *= Math.Max(0f, 1f + one.Attack / 100f);
                    speed *= Math.Max(0f, 1f + one.Speed / 100f);
                }
            MechStats.SetLive(LiveSource, MechStat.Attack, attack);
            // Together with the speed bonuses of the cards it stops at the same limit.
            float bonus = Math.Max(0.01f, Math.Min(MostSpeedBonus, MechStats.Apply(MechStat.MoveSpeed, 1f)));
            passiveWalk = Math.Max(0f, Math.Min(speed, MostSpeedBonus / bonus));
            UpdateAttackPace();
        }

        /// <summary>A golem was defeated, whoever did it (ExpShards.Drop).</summary>
        public void NoteKill()
        {
            foreach (WornPassive one in PlayerProgress.Worn) one.Passive.OnKill(one, Time.ElapsedTime);
        }

        // ---- No Healing ----------------------------------------------------------------------

        // Whatever was healed since the last frame is taken off again. MechHealth can't lower the health without
        // counting it as damage taken, but a lower maximum cuts it to fit.
        void HoldHealth()
        {
            if (mostHealth < 0f || Health.IsDead || Health.Current <= mostHealth) return;
            float maximum = Health.Maximum;
            Health.SetMaximum(mostHealth, false);
            Health.SetMaximum(maximum, false);
        }

        // After ApplyNewStats, so the health that comes with a higher maximum stays. A respawn starts without a limit.
        void NoteHealth() { mostHealth = PlayerProgress.NoHealing && !Health.IsDead ? Health.Current : -1f; }

        // ---- Attack speed --------------------------------------------------------------------

        void UpdateAttackPace()
        {
            float pace = MechMath.Clamp(MechStats.Apply(MechStat.AttackSpeed, 1f), SlowestAttacks, FastestAttacks);
            if (pace == 1f && attackPace == 1f && pacedLoadout == LoadoutVersion) return;
            if (activeSwing != null || pendingMelee.Count > 0 || maceCombo.Running) return;   // the attack under way ends as it began
            attackPace = pace;
            pacedLoadout = LoadoutVersion;   // a part that is swapped in brings its own animator, also one that was paced before
            clipPace = MechAnimation.AttackSpeed(AnimatorOf(TorsoVisual()), pace) ? pace : 1f;
            MechAnimation.AttackSpeed(legsAnimator, clipPace);
            MechAnimation.AttackSpeed(PartModelAnimator(MechSocket.Head), clipPace);
            MechAnimation.AttackSpeed(PartModelAnimator(MechSocket.ArmL), clipPace);
            MechAnimation.AttackSpeed(PartModelAnimator(MechSocket.ArmR), clipPace);
        }

        // NoteRangedAttack, once an attack is accepted: the wait after it. Swings and the axe set theirs later themselves.
        void PaceAttack(MechWeapon weapon, float now)
        {
            if (attackPace == 1f || !(weapon.Def.Damage > 0f)) return;   // the Shield does no damage: blocking more often would be free
            float wait = weapon.ShotInterval / attackPace;
            if (weapon.IsReloading(now)) wait = Math.Max(wait, weapon.Def.Reload);
            weapon.SetReadyIn(now, wait);
        }

        // ---- Ram -------------------------------------------------------------------------------

        // CancelMeleeForDash, on the frame a dash starts, when its wait has just been set.
        void SlowDashRecharge()
        {
            float wait = Math.Max(0f, quickBoostRecovery);
            quickBoostRecoveryTimer = Math.Max(0f, quickBoostRecoveryTimer + MechStats.Apply(MechStat.DashRecharge, wait) - wait);
        }

        /// <summary>One frame of a dash: every golem in its way that is not in done yet is hit and thrown to its side.</summary>
        public void RamGolems(RamPassive ram, List<Entity> done)
        {
            if (!IsQuickBoosting || MechHitStop.IsFrozen(Entity)) return;
            Vector3 origin = Transform.WorldPosition, forward = quickBoostDirection;
            Vector3 right = Vector3.Cross(forward, Vector3.Up).Normalized;
            float damage = ram.Damage * DamageMultiplier;
            var targets = new List<MechCombatTargets.Target>(MechCombatTargets.All);   // a copy: a kill takes itself out of the list
            foreach (MechCombatTargets.Target target in targets)
            {
                if (!target.Entity.IsAlive || !target.Entity.IsActive || WasRammed(done, target.Entity)) continue;
                Vector3 offset = target.Entity.Transform.WorldPosition + Vector3.Up - origin;
                float ahead = Vector3.Dot(offset, forward), side = Vector3.Dot(offset, right);
                if (ahead < -0.5f || ahead > ram.Reach || Math.Abs(side) > ram.HalfWidth || Math.Abs(offset.Y) > 2.5f) continue;
                if (!HasWeaponLine(origin, target.AimPosition)) continue;   // behind a wall

                done.Add(target.Entity);
                // Mostly aside: a golem that is pushed straight ahead stays in the way and stops the dash.
                Vector3 aside = (right * (side >= 0f ? 1f : -1f) + forward * 0.4f).Normalized;
                var golem = CombatHealth.Find(target.Entity) as IMeleeHitReceiver;
                if (golem == null) target.OnDamage(damage, origin);
                else if (!golem.ApplyMeleeHit(damage, aside * ram.PushSpeed, aside * meleeKillImpulseSpeed + Vector3.Up * meleeKillLiftSpeed, ram.PushSeconds)) continue;
                ConfirmHit(target.Entity, MechHitKind.Melee, null, 0, false);   // no hit stop: it would hold up the dash
            }
        }

        static bool WasRammed(List<Entity> done, Entity golem)
        {
            foreach (Entity one in done) if (MechCombatTargets.Same(one, golem)) return true;
            return false;
        }
    }
}
