/* Start Header ************************************************************************/
/*!
\file       AnimationEventLogger.cs
\brief      Writes the animation events this entity and every entity below it hear to the
            Console: animation plan step 3's check, and a way to see what a clip's events do.

            Add it to a mech or a golem (its top entity, so it hears every part), press Play and
            watch the Console. A line per event:

                [Animation event] frame 412, 6.871 s: Legs  LegsBiped_Jog (Locomotion)  Footstep [L]  at 0.000 s = frame 0

            i.e. which part, which clip (and the controller state playing it), the event, and
            where it sits in its clip (seconds, and the frame at 30 fps, the Set 1 clips' rate:
            the frame the Animator panel's Timeline will show). A window says "began" or "ended".

            The events come from the files beside the models (<MODEL>.animevents, made by
            Tools/animation_events.py from the Blender markers and the feet). Things to see:
              - a looping clip fires its events every cycle (the jog: L, R, L, R ...);
              - Speed 0 (a hit stop) and Pause fire nothing, and carry on where they stood;
              - a long frame fires every event it passed, in order.

            Only Footstep or only one name: set Only Named. Footsteps are many; untick Footsteps to
            hide them.
*/
/* End Header **************************************************************************/
using System;

namespace Crucible.Scripts
{
    public sealed class AnimationEventLogger : EntityScript
    {
        [Tooltip("Only events of this name (Footstep, Fire, Cancel ...); empty = all")] public string onlyNamed = "";
        [Tooltip("Footsteps too (there are many)")] public bool footsteps = true;
        [Tooltip("Windows' began / ended too, not only moments")] public bool windows = true;
        [Tooltip("The clips' frame rate, for the frame numbers (Set 1: 30)")] public float clipFps = 30f;

        int heard;

        public override void OnAnimationEvent(AnimationEvent e)
        {
            if (!string.IsNullOrEmpty(onlyNamed) && e.Name != onlyNamed) return;
            if (!footsteps && e.Name == "Footstep") return;
            if (!windows && !e.IsMoment) return;
            ++heard;
            string part = e.Source != null && e.Source.IsAlive ? e.Source.Name : "(gone)";
            string kind = e.Began ? " began" : e.Ended ? " ended" : "";
            float fps = clipFps > 0f && !float.IsInfinity(clipFps) ? clipFps : 30f;
            Log.Info("[Animation event] frame " + Time.FrameCount + ", " + Time.ElapsedTime.ToString("0.000") + " s: " + part +
                     "  " + e.Clip + (e.State.Length > 0 ? " (" + e.State + ")" : "") + (e.Layer > 0 ? " layer " + e.Layer : "") +
                     "  " + e.Name + kind + (e.Text.Length > 0 ? " [" + e.Text + "]" : "") +
                     "  at " + e.Time.ToString("0.000") + " s = frame " + Math.Round(e.Time * fps) +
                     (e.Duration > 0f ? " (for " + Math.Round(e.Duration * fps) + " frames)" : ""));
        }

        public override void OnDestroy()
        {
            Log.Info("[Animation event] " + heard + " heard by " + Entity.Name);
        }
    }
}
