/* Start Header ************************************************************************/
/*!
\file       RunSwing.cs
\brief      The torso's arm swing while the mech auto-runs out of combat, in step with the
            legs (22 Dec 2026).

            The torsos' controllers (AC_TORSO_Specialist, AC_TORSO_Spinner) have a RunSwing
            layer that moves only the arms' bones: four clips (forward, backwards, the two side
            leaps: TorsoSpecialist_RunSwing_... / TorsoSpinner_RunSwing_...), each played at the
            place its RunPhase parameter says instead of by the clock (the controller's "Time
            from"). Here, every frame, RunPhase is given the legs' own place in their run cycle
            (0 = the left foot lands), so the arms keep time with the feet whatever clip the legs
            blend and however their stride is stretched; Strafe and Forward choose the clip, as
            they do for the legs; and the layer is faded in while the swing is wanted and out
            otherwise, so the torso's idle, its attacks and its recoil are untouched under it.

            One per mech, called every frame after the legs were told what to do (MechPlayer):

                runSwing.Update(torsoAnimator, legsAnimator, wanted, strafe, ahead, deltaTime);

            `wanted`: auto-running on the ground, on legs that step (not the ball legs: a ball
            has no stride to keep time with), with the torso free (no attack, no Spin). A torso
            without the layer is left alone. Local to this machine (a layer's weight is never
            sent), like the pose hook.
*/
/* End Header **************************************************************************/
using System;

namespace Crucible.Scripts
{
    public sealed class RunSwing
    {
        /// <summary>Seconds the swing takes to come in and to go out.</summary>
        public float FadeSeconds = 0.25f;

        Animator torso;         // the torso it was set up for (a swapped torso starts it afresh)
        uint torsoIndex, torsoGeneration;   // ... told apart by its entity: FindChild hands out a new Entity, and so a new Animator, every call
        int layer = -2;         // -2 = not looked up yet; -1 = this torso has no RunSwing layer
        float weight;
        float lastLegs = -1f;   // the legs' NormalizedTime last frame (-1: none)

        /// <summary>How much of the swing shows now, 0..1.</summary>
        public float Weight { get { return weight; } }

        /// <summary>Every frame. `strafe` and `ahead` as MechAnimation.Strafe / Ahead give them (what the legs get).</summary>
        public void Update(Animator torsoAnimator, Animator legs, bool wanted, float strafe, float ahead, float deltaTime)
        {
            if (torsoAnimator == null) { torso = null; layer = -2; weight = 0f; lastLegs = -1f; return; }
            Entity entity = torsoAnimator.Entity;
            if (torso == null || entity.Index != torsoIndex || entity.Generation != torsoGeneration)
            {
                torsoIndex = entity.Index; torsoGeneration = entity.Generation;
                layer = -2; weight = 0f; lastLegs = -1f;
            }
            torso = torsoAnimator;
            if (layer == -2)
            {
                int found = torso.GetLayerIndex(MechAnimation.RunSwingLayer);
                if (found < 1 && torso.LayerCount <= 0) return;   // its controller is not there yet: next frame
                layer = found < 1 ? -1 : found;
            }
            if (layer < 0) return;

            float target = wanted && legs != null ? 1f : 0f;
            float step = FadeSeconds > 1e-4f ? Math.Max(0f, deltaTime) / FadeSeconds : 1f;
            weight = target > weight ? Math.Min(target, weight + step) : Math.Max(target, weight - step);
            MechAnimation.RunSwingWeight(torso, layer, weight);
            if (legs == null || (weight <= 0f && target <= 0f)) { lastLegs = -1f; return; }

            // Where the legs are in their cycle. The torso shows this in this frame's animation update, by when the
            // legs have moved on about as far as they did last frame: so it is told that much ahead. (A change of
            // the legs' state restarts their count: no step then.)
            float now = legs.NormalizedTime;
            float moved = lastLegs >= 0f ? now - lastLegs : 0f;
            if (!(moved >= 0f) || moved > 0.25f) moved = 0f;
            lastLegs = now;
            float phase = now + moved;
            MechAnimation.RunSwingPlace(torso, phase - (float)Math.Floor(phase), strafe, ahead);
        }
    }
}
