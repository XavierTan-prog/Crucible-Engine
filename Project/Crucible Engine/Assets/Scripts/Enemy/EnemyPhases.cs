/*************************************************************************
* \file:         EnemyPhases.cs
* \brief         Boss phases: as its health falls, an enemy changes what it
*                can do (EnemyData.Phases).
*
* \details
*    An enemy starts in its first phase. Each row of Phases starts when its
*    health falls to that row's percent or below, and then:
*      - which moves it uses is up to its Behaviour graph: an In Phase (or
*        Health Below) arrow to a state with that phase's Use Move nodes;
*      - Speed and Damage Multipliers scale its walk speed and every hit;
*      - the transition: an effect and a sound on it, and an optional pause
*        where it stands still (a roar), shielded from damage if ticked;
*      - its Opening: steps played as its next attack (after the pause),
*        whatever the range or cooldowns - a slam as the phase starts.
*
*    Phases only go forward: healing does not take a boss back. A hit that
*    goes past several thresholds at once goes straight to the deepest.
*    Scripts and tests can jump with Enemy.EnterPhase(index).
*
**************************************************************************/
using System;

namespace Crucible.Scripts
{
    /// <summary>One phase of a boss: when it starts and what changes.</summary>
    [Serializable]
    public class EnemyPhase
    {
        [Tooltip("For you and the logs, e.g. \"Enraged\"")] public string Name = "";
        [Min(0f)] [Tooltip("Starts when its health falls to this % or below (0 to 100)")] public float StartsAtHealthPercent = 50f;

        [Header("Changes")]
        [Min(0f)] [Tooltip("x its walk speed (1 = as in the Movement tab)")] public float SpeedMultiplier = 1f;
        [Min(0f)] [Tooltip("x the damage of every move (1 = unchanged)")] public float DamageMultiplier = 1f;

        [Header("Transition")]
        [Min(0f)] [Tooltip("Seconds it stands still as the phase starts (a roar); 0 = none")] public float PauseSeconds;
        [ShowIf("PauseSeconds")] [Tooltip("Takes no damage during the pause")] public bool ShieldedDuringPause = true;
        [Tooltip("Spawned on it as the phase starts (empty = none)")] public Prefab Effect;
        [Tooltip("Plays as the phase starts (empty = none)")] public AudioClip Sound;
        [Tooltip("Played as its next attack once the phase starts (after the pause), whatever the range or cooldowns: a roar then a slam. Empty = none")]
        public ComboStep[] Opening;
    }

    public sealed partial class Enemy
    {
        [NonSerialized] public EnemyPhase[] phases;   // EnemyData.Phases
        int phase;                                    // 0 = the first (the data's Moves); n = phases[n - 1]
        float phaseDamageScale = 1f, phaseSpeedScale = 1f;
        float phasePauseLeft;
        bool phaseShielded;

        /// <summary>The phase it is in: 0 = its first (EnemyData.Moves), 1 = the first row of Phases, and so on.</summary>
        public int CurrentPhase { get { return phase; } }
        /// <summary>The name of the phase it is in ("" for the first).</summary>
        public string CurrentPhaseName { get { return phase > 0 && phases != null && phase <= phases.Length && phases[phase - 1] != null ? phases[phase - 1].Name : ""; } }
        /// <summary>Standing still between phases (the transition's pause).</summary>
        public bool InPhaseTransition { get { return phasePauseLeft > 0f; } }

        /// <summary>Shielded during a phase change, or by a Shield move (EnemyAbilities.cs): the hit is refused.</summary>
        public override bool ApplyDamage(float amount)
        {
            if (!IsDead && (phaseShielded || ShieldBlocks())) return false;
            return base.ApplyDamage(amount);
        }

        // After a hit: has its health fallen into a later phase?
        void CheckPhase()
        {
            if (phases == null || phases.Length == 0 || IsDead) return;
            float percent = 100f * CurrentHealth / Math.Max(1f, MaximumHealth);
            int deepest = phase;
            for (int i = phase; i < phases.Length; i++)
                if (phases[i] != null && percent <= phases[i].StartsAtHealthPercent) deepest = i + 1;
            if (deepest > phase) EnterPhase(deepest);
        }

        /// <summary>
        /// Goes to a phase now (1 = the first row of Phases), with its transition. Phases normally start
        /// by themselves as health falls; this is for scripts and tests.
        /// </summary>
        public void EnterPhase(int index)
        {
            if (phases == null || index < 1 || index > phases.Length || IsDead) return;
            EnemyPhase next = phases[index - 1];
            phase = index;
            if (next == null) return;
            Log.Info("[Enemy] " + Entity.Name + ": phase " + (index + 1) + (string.IsNullOrEmpty(next.Name) ? "" : " (" + next.Name + ")"));

            phaseDamageScale = Math.Max(0f, next.DamageMultiplier);
            ApplyMove(currentMove);                                                   // its damage scale, now
            FlowFieldAgent legs = GetComponent<FlowFieldAgent>();
            if (legs != null)
            {
                float baseSpeed = legs.Speed / Math.Max(0.0001f, phaseSpeedScale);
                phaseSpeedScale = Math.Max(0f, next.SpeedMultiplier);
                legs.Speed = baseSpeed * phaseSpeedScale;
            }

            pendingOpening = next.Opening != null && next.Opening.Length > 0 ? next.Opening : null;
            Vector3 at = Transform.WorldPosition;
            if (next.Effect != null) next.Effect.Instantiate(at, Transform.WorldRotation);
            if (next.Sound != null) Audio.PlayClipAtPoint(next.Sound, at, 1f, AudioBus.SFX);

            if (next.PauseSeconds > 0f)
            {
                if (attacking) CancelAttack();
                phasePauseLeft = next.PauseSeconds;
                phaseShielded = next.ShieldedDuringPause;
                if (agent != null) agent.Stop();
                if (HasComponent<StateGraphAgent>()) Entity.SetEnabled<StateGraphAgent>(false);
            }
        }

        // Every frame: the transition's pause runs out.
        void UpdatePhase(float deltaTime)
        {
            if (phasePauseLeft <= 0f) return;
            phasePauseLeft -= deltaTime;
            if (phasePauseLeft > 0f && !IsDead) return;
            phasePauseLeft = 0f;
            phaseShielded = false;
            if (!IsDead && !asleep && HasComponent<StateGraphAgent>()) Entity.SetEnabled<StateGraphAgent>(true);
        }
    }
}
