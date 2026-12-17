/* Start Header ************************************************************************/
/*!
\file       EffectLayer.cs
\brief      One layer of an effect's timeline: put it on a CHILD of an effect prefab to give
            that child a start delay and a length. Without it a child plays from the effect's
            start to its end, as always.

                Start Delay   seconds after the effect starts that this layer starts
                Length        seconds it then lasts; 0 = until the effect ends

            What "starts" means for what is on the layer's entity (and on entities under it that
            have no layer of their own):
              a mesh      is shown, and its Effect Age counts from this moment (so a graph that
                          dissolves by Effect Progress plays from the layer's start)
              particles   are started (and stopped at the layer's end: those alive finish)
              a light     is switched on
              a trail, a beam   are switched on
            Until then, and after its length, they are off.

            A layer can also DO something as it starts, with nothing on its entity at all:
              Sound        a clip played at the layer's place
              Shake        the player's camera shakes (strength and seconds as a weapon's
                           firing shake), if the camera is within Shake Within metres
              Flash        a colour washed over the player's screen for a moment
                           (ScreenEffects.Flash), if the camera is within Flash Within metres

            EffectLife on the effect's top entity starts the layers at every play, a reused copy
            (Effect.Play) included. A layer under no EffectLife starts itself once, when it
            appears. Decoration only, and local: the shake and the flash are this machine's.
*/
/* End Header **************************************************************************/
using System;

namespace Crucible.Scripts
{
    public sealed class EffectLayer : EntityScript
    {
        /// <summary>Seconds after the effect starts that this layer starts.</summary>
        public float startDelay = 0f;
        /// <summary>Seconds the layer lasts once started. 0 = until the effect ends.</summary>
        public float length = 0f;

        /// <summary>A sound played at the layer's place as it starts. None = no sound.</summary>
        public AudioClip sound;
        public float soundVolume = 1f;

        /// <summary>The camera shake as the layer starts (a weapon's firing shake is about 0.1 to 0.3). 0 = none.</summary>
        public float shake = 0f;
        public float shakeSeconds = 0.25f;
        /// <summary>Only when the camera is within this many metres of the layer. 0 = wherever it is.</summary>
        public float shakeWithin = 30f;

        /// <summary>How much of the flash colour is washed over the screen as the layer starts, 0..1. 0 = none.</summary>
        public float flash = 0f;
        public Color flashColour = new Color(1f, 1f, 1f);
        public float flashSeconds = 0.15f;
        /// <summary>Only when the camera is within this many metres of the layer. 0 = wherever it is.</summary>
        public float flashWithin = 15f;

        float age;
        bool armed, started, ended;
        int armedFrame = -1;

        /// <summary>Has the layer started in this play of the effect?</summary>
        public bool HasStarted { get { return started; } }
        /// <summary>Is the layer still to start, or running with an end of its own still to come?</summary>
        public bool IsPending { get { return armed && (!started || (length > 0f && !ended)); } }
        /// <summary>When the layer is over, in seconds from the effect's start; 0 when it has no end of its own.</summary>
        public float EndsAt { get { return length > 0f ? Math.Max(0f, startDelay) + length : 0f; } }

        /// <summary>
        /// Starts the layer's time over: called by EffectLife at every play of the effect. A
        /// second call in the same frame does nothing (so that its sound is not played twice).
        /// </summary>
        public void Arm()
        {
            if (armedFrame == Time.FrameCount) return;
            armedFrame = Time.FrameCount;
            armed = true;
            age = 0f;
            started = false;
            ended = false;
            if (startDelay > 0f) Show(Entity, false, true);
            else Begin();
        }

        public override void OnUpdate(float deltaTime)
        {
            if (!armed) Arm();                 // under no EffectLife: it starts itself, once
            if (ended) return;
            age += deltaTime;
            if (!started && age >= startDelay) Begin();
            if (started && length > 0f && age >= Math.Max(0f, startDelay) + length)
            {
                ended = true;
                Show(Entity, false, true);
            }
        }

        void Begin()
        {
            started = true;
            Show(Entity, true, true);
            Vector3 here = Entity.Transform.WorldPosition;
            if (sound != null) Audio.PlayClipAtPoint(sound, here, Math.Max(0f, soundVolume));
            if (shake > 0f && shakeSeconds > 0f && CameraWithin(here, shakeWithin)) MechPlayer.ShakeCamera(shake, shakeSeconds);
            if (flash > 0f && flashSeconds > 0f && CameraWithin(here, flashWithin))
                ScreenEffects.Flash(ScreenEffect.Tint(flashColour, Math.Min(1f, flash)), flashSeconds);
        }

        static bool CameraWithin(Vector3 point, float metres)
        {
            if (!(metres > 0f)) return true;
            Camera camera = Camera.Main;
            if (camera == null) return false;
            return (camera.Entity.Transform.WorldPosition - point).Length <= metres;
        }

        // Switches on or off what a layer shows: on this entity and on those under it that have
        // no layer of their own (they answer to their own).
        static void Show(Entity entity, bool on, bool top)
        {
            if (entity == null || !entity.IsAlive) return;
            if (!top && entity.GetComponent<EffectLayer>() != null) return;
            if (entity.HasComponent<MeshRenderer>()) entity.SetEnabled<MeshRenderer>(on);
            if (entity.HasComponent<Light>()) entity.SetEnabled<Light>(on);
            if (entity.HasComponent<ParticleEmitter>())
            {
                if (on) entity.ParticleEmitter.Restart(); else entity.ParticleEmitter.Stop();
            }
            for (int i = 0; i < entity.Transform.ChildCount; i++) Show(entity.Transform.GetChild(i), on, false);
            if (top)
            {
                Trail.SetEmittingAll(entity, on);
                Beam.SetOnAll(entity, on);
            }
        }
    }
}
