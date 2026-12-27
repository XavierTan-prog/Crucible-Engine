/*************************************************************************
* \file:         EnemySpinnerAttack.cs
* \brief         The charge (part of Enemy): a Charge move (EnemyAbilities.cs)
*                winds up, dashes along a lane and hits what it runs into.
*
* \details
*    The Spinner's charge, for any enemy with a Charge move. Its numbers come
*    from the move as it starts (BeginCharge). previewSpinnerWindup is the
*    Spinner's AI: it positions for a clear lane (the Request Spinner Charge
*    node, the horde) and its prefab fields below are the charge it gets when
*    its EnemyData has no moves.
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    public sealed partial class Enemy
    {
        public bool previewSpinnerWindup;
        // The Spinner's charge with no EnemyData moves (else the Charge move's numbers replace these):
        public float spinnerWindup = 0.9f;
        public float spinnerRecovery = 0.8f;
        public float spinnerCooldown = 3.5f;
        public float chargeDamage = 18f;
        public float chargeSpeed = 12f;
        public float chargeDuration = .75f;
        public float contactRadius = .8f;
        public float knockbackSpeed = 32f;
        public float knockbackDuration = .65f;
        public float visualHopHeight = .32f;
        public float visualHopFrequency = 2.5f;

        public enum SpinnerPhase { Idle, Windup, Charge, Recovery }
        public SpinnerPhase SpinnerStage { get; private set; }
        Vector3 chargeDirection, bodyRest;
        Quaternion bodyRotation;
        bool attemptedContact, laneBlocked;
        float retrySpecialAt;

        public bool TrySpinnerWindup()
        {
            if (!previewSpinnerWindup || Time.ElapsedTime < retrySpecialAt) return false;
            retrySpecialAt = Time.ElapsedTime + .15f;
            return RequestAttack();
        }

        ChargeAttack chargeMove;          // the Charge move being played, or null
        float chargeAge;
        bool chargeSpins;

        // A Charge move's numbers, onto the charge fields (the telegraph and the horde read them).
        void UseChargeNumbers(ChargeAttack attack)
        {
            chargeSpeed = attack.Speed;
            chargeDuration = attack.DashSeconds;
            contactRadius = attack.HitRadius;
            knockbackSpeed = attack.KnockbackSpeed;
            knockbackDuration = attack.KnockbackSeconds;
            spinnerRecovery = attack.RecoverySeconds;
            chargeDamage = HitDamage;
        }

        // As a Charge move starts: a clear, supported lane to the target and the special-attack slot.
        internal bool BeginCharge(ChargeAttack attack)
        {
            if (attackTarget == null) return false;
            UseChargeNumbers(attack);
            Entity victim = attackTarget.Entity;
            if (!CanHoldForSpecial() || !MechMath.Finite(chargeSpeed * chargeDuration)
                || !(chargeSpeed > 0f && chargeDuration > 0f && contactRadius > 0f)) return false;
            Vector3 offset = Flat(victim.Transform.WorldPosition - Position);
            chargeDirection = offset.Length > .01f ? offset.Normalized : Facing;
            laneBlocked = !LaneSupported(Position, chargeDirection, Math.Min(offset.Length, chargeSpeed * chargeDuration));
            if (laneBlocked) return false;
            if (!AdmitSpecialAttack()) return false;
            HoldForSpecial();
            ClearPressure();
            attemptedContact = false;
            if (body != null) { bodyRest = body.Transform.Position; bodyRotation = body.Transform.Rotation; }
            SpinnerStage = SpinnerPhase.Windup;
            chargeMove = attack;
            chargeSpins = attack.Spin;
            return true;
        }

        // The release: the dash starts.
        internal void StartCharge()
        {
            if (chargeMove == null) return;
            SpinnerStage = SpinnerPhase.Charge;
            chargeAge = 0f;
            StartDirectedMovement(chargeDirection, chargeSpeed, chargeDuration);
        }

        internal bool HasChargeLaneFrom(Vector3 from)
        {
            Vector3 delta = Flat(Target.Transform.WorldPosition - from);
            return delta.Length < .01f || LaneSupported(from, delta.Normalized, Math.Min(delta.Length, chargeSpeed * chargeDuration));
        }

        public void AwaitSpecialOpening()
        {
            Vector3 goal;
            var horde = useHordeCoordination ? EnemyHordeCoordinator.Active : null;
            if (horde != null && horde.TryPressurePosition(this, out goal))
            {
                CurrentAction = "Position for charge";
                Move(Intent.Pressure, goal);
            }
            else Move(laneBlocked ? Intent.Chase : Intent.HoldFacing);
        }

        // Every frame of a Charge move: the spin during the wind-up, then the dash and the recovery.
        // True while the dash or the recovery is still going.
        internal bool TickCharge(float dt, bool released)
        {
            if (chargeMove == null) return false;
            switch (SpinnerStage)
            {
                case SpinnerPhase.Windup:
                    CurrentAction = "Telegraph charge";
                    float progress = Math.Min(1f, age / Math.Max(.001f, ReleaseTime));
                    if (chargeSpins) SpinVisual(720f * progress * progress);
                    return false;
                case SpinnerPhase.Charge:
                    CurrentAction = "Charge";
                    chargeAge += dt;
                    if (chargeSpins) SpinVisual(chargeAge * 1200f);
                    Vector3 from, to;
                    bool moving = AdvanceDirectedMovement(dt, out from, out to);
                    if (TryChargeContact(from, to) || !moving)
                    {
                        SetPlanarSpeed(Vector3.Zero);
                        ReleaseSpecialAttack();
                        RestoreSpinVisual();
                        SpinnerStage = SpinnerPhase.Recovery;
                        chargeAge = 0f;
                    }
                    return true;
                case SpinnerPhase.Recovery:
                    CurrentAction = "Charge recovery";
                    chargeAge += dt;
                    return chargeAge < spinnerRecovery;
            }
            return false;
        }

        internal void EndCharge()
        {
            if (SpinnerStage != SpinnerPhase.Idle) EndSpinner();
            chargeMove = null;
        }

        /// <summary>A Charge move is being played (its lane is the warning).</summary>
        public bool Charging { get { return chargeMove != null && attacking; } }

        // The character motor is not reliably returned by Jolt body queries. Sweep the
        // measured path against its vertical capsule, just as projectiles test their target.
        bool TryChargeContact(Vector3 from, Vector3 to)
        {
            Entity victim = attackTarget.Entity;
            if (attemptedContact || attackTarget is Enemy) return false;
            Vector3 centre = AimPoint(victim);
            Vector3 travel = Flat(to - from);
            float lengthSq = Vector3.Dot(travel, travel);
            float t = lengthSq > 1e-6f ? MechMath.Clamp01(Vector3.Dot(Flat(centre - from), travel) / lengthSq) : 0f;
            Vector3 closest = from + (to - from) * t;
            CharacterController capsule = victim.GetComponent<CharacterController>();
            float radius = capsule != null ? capsule.Radius : 0f;
            float halfAxis = capsule != null ? Math.Max(0f, capsule.Height * .5f - radius) : 0f;
            if (capsule == null && victim.HasComponent<Collider>())
            {
                Vector3 size = victim.Collider.WorldSize;
                radius = Math.Max(.01f, Math.Min(size.X, size.Z) * .5f);
                halfAxis = Math.Max(0f, size.Y * .5f - radius);
            }
            Vector3 delta = Flat(closest - centre);
            float dy = Math.Max(0f, Math.Abs(closest.Y - centre.Y) - halfAxis);
            float reach = contactRadius + radius;
            if (Vector3.Dot(delta, delta) + dy * dy > reach * reach || !ClearPathFrom(closest, victim, true)) return false;
            attemptedContact = true;
            if (!attackTarget.ApplyDamageFrom(chargeDamage, chargeDirection, chargeSpins ? HitStyle.Whirl : HitStyle.Other)) return false;
            IKnockbackReceiver shoved = attackTarget as IKnockbackReceiver;   // the mech (CombatContracts.cs)
            if (shoved != null) shoved.ApplyKnockback(chargeDirection, knockbackSpeed, knockbackDuration);
            IHurtFeedback hurt = attackTarget as IHurtFeedback;
            if (hurt != null) hurt.ConfirmHurtBy(Entity);
            return true;
        }

        void SpinVisual(float degrees)
        {
            if (body == null) return;
            float hop = visualHopHeight * Math.Abs((float)Math.Sin(age * Math.PI * visualHopFrequency));
            body.Transform.Position = bodyRest + Vector3.Up * (hop / Math.Max(.001f, Math.Abs(Transform.Scale.Y)));
            body.Transform.Rotation = bodyRotation * Quaternion.Euler(0f, degrees, 0f);
        }

        void RestoreSpinVisual()
        {
            if (body == null || !body.IsAlive) return;
            body.Transform.Position = bodyRest;
            body.Transform.Rotation = bodyRotation;
        }

        void EndSpinner()
        {
            RestoreSpinVisual();
            ReleaseSpecialAttack();
            ReleaseSpecialMovement();
            SpinnerStage = SpinnerPhase.Idle;
        }
    }
}
