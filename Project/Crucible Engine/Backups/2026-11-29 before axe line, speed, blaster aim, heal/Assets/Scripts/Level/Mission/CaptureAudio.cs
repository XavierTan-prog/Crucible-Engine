/*************************************************************************
* \file:         CaptureAudio.cs
* \brief         Capture quest sounds: a loop while the players are holding
*                a capture area, and a stinger when an area reaches 100%.
*
* \details
*    On the Sub Level Generator entity, next to MissionController and
*    ObjectiveFireworks. It only reads MissionController (each area's
*    State, AreaStateChanged), so the mission logic is unchanged.
*
*    holdLoop plays (2D, SFX bus, looping) while an area is Holding: every
*    player inside and the timer counting. It stops as soon as the area is
*    anything else:
*      Warning   a player left - the timer pauses (not reset) for the
*                grace seconds; going back in starts the loop again
*      Failed    the grace ran out - the area's progress resets to 0
*      Complete  the area reached 100%: the loop stops and completeSound
*                plays once
*    It also stops when the mission fails or ends and when this entity is
*    removed. There is no pause in the AudioSource API, so going back in
*    starts the loop from its beginning.
*
**************************************************************************/
namespace Crucible.Scripts
{
    public sealed class CaptureAudio : EntityScript
    {
        public AudioClip holdLoop;              // Audio/Capture holding loop.wav
        public float holdVolume = 0.8f;
        public AudioClip completeSound;         // Audio/Capture complete.wav
        public float completeVolume = 1f;

        MissionController controller;
        int framesWaiting;
        Entity loopVoice;

        public override void OnUpdate(float deltaTime)
        {
            if (controller == null)
            {
                controller = Entity.GetComponent<MissionController>();     // scripts attach a frame late
                if (controller == null)
                {
                    if (++framesWaiting == 120) Log.Warning("CaptureAudio: no MissionController on " + Entity.Name + " - no capture sounds");
                    return;
                }
                controller.AreaStateChanged += OnAreaStateChanged;
                Log.Info("CaptureAudio: ready - holdLoop " + (holdLoop != null ? holdLoop.Name : "NOT SET") +
                         ", completeSound " + (completeSound != null ? completeSound.Name : "NOT SET"));
            }

            bool holding = IsHolding();
            bool playing = loopVoice != null && loopVoice.IsAlive;
            if (holding && !playing) StartLoop();
            else if (!holding && playing) StopLoop();
        }

        public override void OnDestroy()
        {
            if (controller != null) controller.AreaStateChanged -= OnAreaStateChanged;
            StopLoop();
        }

        // An area is being held right now (every player inside, its timer counting).
        bool IsHolding()
        {
            if (controller.Failed || controller.State == MissionState.Complete) return false;
            foreach (MissionController.Zone z in controller.Zones)
                if (!z.IsExtract && z.State == HoldZoneState.Holding) return true;
            return false;
        }

        void OnAreaStateChanged(int order, HoldZoneState state)
        {
            if (state != HoldZoneState.Complete) return;
            StopLoop();
            Entity voice = Play2D(completeSound, completeVolume);
            Log.Info("CaptureAudio: area " + order + " complete - " + Describe(completeSound, voice));
        }

        void StartLoop()
        {
            loopVoice = Play2D(holdLoop, holdVolume);
            if (loopVoice != null) loopVoice.AudioSource.Loop = true;   // before the audio system starts it (later this frame)
            Log.Info("CaptureAudio: holding - loop " + Describe(holdLoop, loopVoice));
        }

        static string Describe(AudioClip clip, Entity voice)
        {
            if (clip == null) return "not set (assign the clip in the Inspector)";
            return voice != null ? "playing " + clip.Name : "could not play " + clip.Name + " (not an imported audio asset?)";
        }

        void StopLoop()
        {
            if (loopVoice != null && loopVoice.IsAlive) loopVoice.AudioSource.Stop();
            loopVoice = null;
        }

        Entity Play2D(AudioClip clip, float volume)
        {
            if (clip == null || volume <= 0f) return null;
            Entity voice = Audio.PlayClipAtPoint(clip, Entity.Transform.WorldPosition, System.Math.Min(1f, volume), AudioBus.SFX);
            if (voice != null) voice.AudioSource.SpatialBlend = 0f;
            return voice;
        }
    }
}
