/* Start Header ************************************************************************/
/*!
\file       FootstepEffects.cs
\author     Chewn Thing Kwan, kwan.c@digipen.edu
\date       21 December 2026
\brief      A footstep's sound and dust, where the foot came down (animation plan step 7e: weight).

            Put it on an actor's top entity (a golem, the mech): it hears the Footstep events of
            every part below it, which come from
              - the clips: the legs' walk, jog, run, strafe and back clips have one at each
                touchdown (Tools/animation_events.py measures them from the feet), the golems'
                idle at its foot taps; Text "L" / "R", or "FL" "FR" "BL" "BR" on four legs;
              - the engine: a planted foot that steps by itself (the body turned on the spot;
                AnimatedModel Foot Step Distance) sends one too, with the same Text.
            At that foot (Animator.FootPosition; the legs' own place if the foot is not known) it plays:
              - one of the sounds (picked at random, at Pitch, a little higher or lower each time), in 3D,
                only within Sound Within metres of the camera; feet landing together (a golem's
                diagonal pair) sound once. At most MostVoices footsteps sound at once in the whole
                game; when they are all taken, a step that will be heard louder than the quietest one
                playing (nearer the camera, or set louder) takes its place, so a crowd of golems
                further off never drowns out the steps nearest the player;
              - a puff of dust: this actor's own copy of the Dust prefab (a ParticleEmitter, saved
                stopped), made the first time and kept under the actor, is moved to the foot and
                Emits its Burst Count particles. Nothing is spawned for a step, so nothing is left
                over; the copy goes when the actor goes. Dust Size scales its particles' size and
                speed and its spread, and below 1 how many there are;
              - a camera shake if Shake is above 0, fading to nothing at Shake Within metres.
            Every slot is optional: an empty one plays nothing.

            Decoration only, and local: every machine plays its own, from its own animators. Never
            rely on it for anything the game's rules need.
*/
/* End Header **************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public sealed class FootstepEffects : EntityScript
    {
        [Tooltip("A footstep sound; each step picks one of the sounds set here at random")] public AudioClip sound;
        public AudioClip sound2;
        public AudioClip sound3;
        public AudioClip sound4;
        [Tooltip("0..1")] public float volume = 0.5f;
        [Tooltip("1 = as recorded; higher sounds smaller and lighter")] public float pitch = 1f;
        [Tooltip("How much higher or lower each step may sound (0.08 = up to 8 %)")] public float pitchVariation = 0.08f;
        [Tooltip("Metres from the camera (which hears): full volume up to here, quieter further off. On the player's mech, more than the camera's distance from its feet (about 10 m), so its own steps are heard in full")]
        public float soundMinDistance = 4f;
        [Tooltip("Metres: no quieter beyond this")] public float soundMaxDistance = 30f;
        [Tooltip("No sound from a foot further than this from the camera (metres)")] public float soundWithin = 35f;
        [Tooltip("The dust: a prefab whose top entity has a ParticleEmitter, saved stopped (e.g. Prefabs/VFX/Footstep_Dust). Its Burst Count is one puff's particles. One copy is made for this actor, kept under it and moved to each foot")]
        public Prefab dust;
        [Tooltip("x the dust's particle size, speed and spread as the prefab has them, and below 1 its particle count (smaller for a small actor)")] public float dustSize = 1f;
        [Tooltip("No dust from a foot further than this from the camera (metres)")] public float dustWithin = 40f;
        [Tooltip("Camera shake at each step, near the camera (a weapon's is about 0.1 to 0.3); 0 = none")] public float shake = 0f;
        public float shakeSeconds = 0.12f;
        [Tooltip("Metres from the camera at which the shake has faded to nothing")] public float shakeWithin = 15f;

        /// <summary>The most footstep sounds playing at once, from every actor.</summary>
        public static int MostVoices = 8;
        /// <summary>Footsteps heard so far, sounds played and dust puffs made (QA).</summary>
        public int StepsHeard { get; private set; }
        public int SoundsPlayed { get; private set; }
        public int PuffsPlayed { get; private set; }

        // The footstep sounds playing now, from every actor, each with how loud it was going to be heard.
        sealed class Voice
        {
            public Entity Entity;
            public float Loudness;
        }
        static readonly List<Voice> voices = new List<Voice>();
        static float[] heard = new float[16];
        static readonly Random random = new Random();
        float lastSoundAt = -10f;

        // This actor's dust: one emitter, moved to each foot. It has one place a frame, so feet that land
        // in the same frame (a golem's diagonal pair) take turns, a frame apart.
        const float DustLift = 0.15f;       // metres above the sole (x Dust Size)
        const int MostDustWaiting = 4;
        Entity dustEntity;
        ParticleEmitter dustEmitter;
        int dustCount;
        bool dustFailed;
        int dustFrame = -1;
        readonly List<Vector3> dustWaiting = new List<Vector3>();

        public override void OnAnimationEvent(AnimationEvent e)
        {
            if (e.Name != MechAnimation.Events.Footstep || !e.IsMoment) return;
            Entity legs = e.Source;
            if (legs == null || !legs.IsAlive) return;
            ++StepsHeard;
            Vector3 at;
            if (!legs.Animator.FootPosition(e.Text, out at)) at = legs.Transform.WorldPosition;
            Camera camera = Camera.Main;
            float far = camera != null ? (at - camera.Entity.Transform.WorldPosition).Length : 0f;
            PlaySound(at, far);
            if (dust != null && far <= dustWithin) PlayDust(at);
            if (shake > 0f && shakeWithin > 0f && far < shakeWithin)
                CombatVfx.ShakeCamera(shake * (1f - far / shakeWithin), shakeSeconds);
        }

        public override void OnUpdate(float deltaTime)
        {
            // A foot that waited for the emitter (another foot had it this frame): its puff now.
            if (dustWaiting.Count > 0 && Time.FrameCount != dustFrame)
            {
                Vector3 at = dustWaiting[0];
                dustWaiting.RemoveAt(0);
                EmitDust(at);
            }
        }

        // ----------------------------------------------------------------------------------- sound

        void PlaySound(Vector3 at, float far)
        {
            if (volume <= 0f || far > soundWithin) return;
            float now = Time.ElapsedTime;
            if (now - lastSoundAt < 0.05f) return;   // feet landing together: one sound
            AudioClip clip = PickSound();
            if (clip == null) return;
            float minDistance = Math.Max(0.1f, soundMinDistance);
            float maxDistance = Math.Max(minDistance + 0.1f, soundMaxDistance);
            float loudness = HeardLoudness(MechMath.Clamp01(volume), far, minDistance, maxDistance);

            for (int i = voices.Count - 1; i >= 0; i--)
                if (voices[i].Entity == null || !voices[i].Entity.IsAlive) voices.RemoveAt(i);
            if (heard.Length < voices.Count) heard = new float[voices.Count * 2];
            for (int i = 0; i < voices.Count; i++) heard[i] = voices[i].Loudness;
            int choice = ChooseVoice(heard, voices.Count, MostVoices, loudness);
            if (choice == NoVoice) return;
            if (choice >= 0)
            {
                // Every voice taken: this step is heard louder than the quietest one, which makes way.
                Entity cut = voices[choice].Entity;
                voices.RemoveAt(choice);
                if (cut.HasComponent<AudioSource>()) cut.AudioSource.Stop();   // its entity goes once it has stopped
                else Destroy(cut);
            }

            Entity voice = Audio.PlayClipAtPoint(clip, at, MechMath.Clamp01(volume));
            if (voice == null) return;
            lastSoundAt = now;
            if (voice.HasComponent<AudioSource>())
            {
                AudioSource source = voice.AudioSource;
                source.MinDistance = minDistance;
                source.MaxDistance = maxDistance;
                float swing = MechMath.Clamp(pitchVariation, 0f, 0.5f);
                source.Pitch = MechMath.Clamp(pitch, 0.25f, 4f) * (1f + (float)(random.NextDouble() * 2.0 - 1.0) * swing);
            }
            voices.Add(new Voice { Entity = voice, Loudness = loudness });
            ++SoundsPlayed;
        }

        /// <summary>
        /// How loud a sound of this volume is heard this far from the camera, with the rolloff
        /// PlayClipAtPoint gives it (AudioSource's Logarithmic): full within minDistance, then
        /// minDistance / distance, no quieter than at maxDistance.
        /// </summary>
        public static float HeardLoudness(float volume, float distance, float minDistance, float maxDistance)
        {
            if (!(minDistance > 0f)) minDistance = 0.1f;
            if (!(maxDistance > minDistance)) maxDistance = minDistance;
            float d = distance > minDistance ? distance : minDistance;   // NaN counts as near
            if (d > maxDistance) d = maxDistance;
            return Math.Max(0f, volume) * minDistance / d;
        }

        /// <summary>ChooseVoice: a voice is free.</summary>
        public const int FreeVoice = -1;
        /// <summary>ChooseVoice: every voice is taken by one heard at least as loud: no sound.</summary>
        public const int NoVoice = -2;

        /// <summary>
        /// May a step heard this loud sound, with `count` voices playing (heard[0 .. count-1]) and at most
        /// `most` at once? FreeVoice: yes. NoVoice: no. Otherwise the index of the quietest voice playing,
        /// which is quieter than this step and makes way for it.
        /// </summary>
        public static int ChooseVoice(float[] heard, int count, int most, float loudness)
        {
            if (count < Math.Max(1, most)) return FreeVoice;
            int quietest = -1;
            for (int i = 0; i < count; i++)
                if (quietest < 0 || heard[i] < heard[quietest]) quietest = i;
            return quietest >= 0 && heard[quietest] < loudness ? quietest : NoVoice;
        }

        AudioClip PickSound()
        {
            int count = (sound != null ? 1 : 0) + (sound2 != null ? 1 : 0) + (sound3 != null ? 1 : 0) + (sound4 != null ? 1 : 0);
            if (count == 0) return null;
            int pick = random.Next(count);
            foreach (AudioClip clip in new[] { sound, sound2, sound3, sound4 })
            {
                if (clip == null) continue;
                if (pick-- == 0) return clip;
            }
            return null;
        }

        // ------------------------------------------------------------------------------------ dust

        void PlayDust(Vector3 at)
        {
            if (!MakeDust()) return;
            if (Time.FrameCount == dustFrame)
            {
                if (dustWaiting.Count < MostDustWaiting) dustWaiting.Add(at);   // its turn next frame
                return;
            }
            EmitDust(at);
        }

        void EmitDust(Vector3 at)
        {
            if (dustEntity == null || !dustEntity.IsAlive || dustEmitter == null)
            {
                dustEntity = null;
                dustEmitter = null;
                return;
            }
            float size = dustSize > 0f ? dustSize : 1f;
            dustEntity.Transform.WorldPosition = at + Vector3.Up * (DustLift * size);
            dustEntity.Transform.WorldRotation = Quaternion.Identity;   // spread over level ground, however the actor leans
            dustEmitter.Emit(dustCount);
            dustFrame = Time.FrameCount;
            ++PuffsPlayed;
        }

        // This actor's dust emitter, made from the Dust prefab the first time it is needed, under this entity
        // (so it goes when the actor goes). Its particles' size and speed are Dust Size times the prefab's,
        // and so is its spread (its shape grows with its world scale, whatever this actor's own scale); a
        // smaller actor's puff has fewer particles too (DustCount).
        bool MakeDust()
        {
            if (dustEntity != null && dustEntity.IsAlive) return true;
            dustEntity = null;
            dustEmitter = null;
            if (dustFailed || dust == null) return false;
            Entity made = dust.Instantiate(Entity);
            if (made == null) { dustFailed = true; return false; }
            if (!made.HasComponent<ParticleEmitter>())
            {
                Log.Warning("[FootstepEffects] " + Entity.Name + ": the Dust prefab '" + dust.Name +
                            "' has no ParticleEmitter on its top entity - no dust");
                Destroy(made);
                dustFailed = true;
                return false;
            }
            float size = dustSize > 0f ? dustSize : 1f;
            ParticleEmitter emitter = made.ParticleEmitter;
            emitter.Stop();   // it only Emits: never a run of its own
            emitter.SizeMin = emitter.SizeMin * size;
            emitter.SizeMax = emitter.SizeMax * size;
            emitter.SpeedMin = emitter.SpeedMin * size;
            emitter.SpeedMax = emitter.SpeedMax * size;
            made.Transform.Scale = made.Transform.Scale * DustScale(size, WorldScale(Entity));
            dustCount = DustCount(emitter.BurstCount, size);
            dustEntity = made;
            dustEmitter = emitter;
            dustFrame = Time.FrameCount;   // made this frame: its first puff waits for the next, when the particle system knows it
            return true;
        }

        /// <summary>One puff's particles: the prefab's Burst Count, times Dust Size below 1 (at least 2).</summary>
        public static int DustCount(int burstCount, float size)
        {
            int count = Math.Max(1, burstCount);
            if (size < 1f) count = Math.Max(Math.Min(2, count), (int)Math.Round(count * Math.Max(size, 0f)));
            return count;
        }

        /// <summary>The dust copy's own scale, so that under a parent this big (world) its spread is `size` times the prefab's.</summary>
        public static float DustScale(float size, float parentWorldScale)
        {
            return size / (parentWorldScale > 1e-4f ? parentWorldScale : 1e-4f);
        }

        static float WorldScale(Entity entity)
        {
            float scale = 1f;
            for (int depth = 0; entity != null && entity.IsAlive && depth < 64; depth++)
            {
                scale *= Math.Abs(entity.Transform.Scale.X);
                entity = entity.Transform.Parent;
            }
            return scale;
        }
    }
}
