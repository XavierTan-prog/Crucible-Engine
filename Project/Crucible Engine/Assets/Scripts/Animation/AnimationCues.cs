/* Start Header ************************************************************************/
/*!
\file       AnimationCues.cs
\author     Chewn Thing Kwan, kwan.c@digipen.edu
\date       22 December 2026
\brief      Cues on clips (animation plan step 8): an animation event that carries an asset plays it
            by itself, a sound or an effect prefab, where the event says. Nothing to write per clip:
            drop the asset on the event in the Animator panel's Timeline.

            Who plays them: the actor's own script hands every event it hears to AnimationCues.Play.
            MechPlayer and Enemy do, so every part of the mech and of every golem plays its cues; any
            other actor gets an AnimationCuePlayer on its top entity. A second listener on the same
            actor is harmless: the same asset from the same part within SameCueSeconds plays once.

            What the event says:
              - its asset: a sound (an audio file), or an effect prefab (played with Effect.Play);
                any other kind of asset is left to the scripts;
              - Text: where. A bone (node) of the part's model by name (Marker_Muzzle ...), else a
                foot by its label (L, R; Animator.FootPosition), else the part itself;
              - Number: the sound's volume (0..1) or the effect's size; 0 means 1.
            A moment plays when its clip passes it, a window when it begins (nothing at its end).

            Sounds play in 3D where the cue is (they do not follow the part), on the SFX bus: full
            volume within SoundMinDistance of the camera, quieter out to SoundMaxDistance, none from
            further than SoundWithin. At most MostVoices cue sounds at once from every actor; when all
            are taken, a cue heard louder than the quietest one playing takes its place (as
            footsteps do, FootstepEffects.ChooseVoice). Effects play there, turned as the bone is (a
            marker's +Y is the way the weapon fires) or as the part is, within EffectWithin of the
            camera.

            An effect prefab needs EffectLife on its top entity, which ends each copy (Effect.cs).
            One without it would leave every copy in the scene, so the first copy is looked at the
            frame after it was made (when its scripts have started): without an EffectLife, it is
            removed, the prefab is not played again this Play session, and a warning says why. Not
            for anything that takes part in the game (a pickup, an enemy, a shot): every machine
            plays its own cues, from its own animators. Like every animation event, nothing plays in
            the Editor outside Play.
*/
/* End Header **************************************************************************/
using System;
using System.Collections.Generic;

namespace Crucible.Scripts
{
    public static class AnimationCues
    {
        /// <summary>Off: no cue plays (a scripted scene that wants silence, a test).</summary>
        public static bool Enabled = true;
        /// <summary>The most cue sounds playing at once, from every actor.</summary>
        public static int MostVoices = 8;
        /// <summary>Metres from the camera: full volume up to the min, quieter beyond, and no quieter past the max.</summary>
        public static float SoundMinDistance = 8f, SoundMaxDistance = 40f;
        /// <summary>No sound from a cue further than this from the camera (metres).</summary>
        public static float SoundWithin = 45f;
        /// <summary>No effect from a cue further than this from the camera (metres).</summary>
        public static float EffectWithin = 80f;
        /// <summary>The same asset from the same part this soon again plays once (seconds).</summary>
        public static float SameCueSeconds = 0.05f;

        /// <summary>Cue sounds and effects played this Play session (QA).</summary>
        public static int SoundsPlayed { get; private set; }
        public static int EffectsPlayed { get; private set; }

        // How a cue is played: the engine's, replaced by the tests.
        internal static Func<AudioClip, Vector3, float, Entity> PlaySoundAt = (clip, at, volume) => Audio.PlayClipAtPoint(clip, at, volume, AudioBus.SFX);
        internal static Func<Prefab, Vector3, Quaternion, float, Entity> PlayEffectAt = (prefab, at, turn, size) => Effect.Play(prefab, at, turn, size);

        // What each asset id is, asked of the engine once per asset. Refused: an effect without an EffectLife.
        const byte KindOther = 1, KindSound = 2, KindEffect = 3, KindRefused = 4;
        static readonly Dictionary<ulong, byte> kinds = new Dictionary<ulong, byte>();
        static readonly Dictionary<ulong, AudioClip> sounds = new Dictionary<ulong, AudioClip>();
        static readonly Dictionary<ulong, Prefab> effects = new Dictionary<ulong, Prefab>();
        static readonly Dictionary<ulong, bool> effectsEnd = new Dictionary<ulong, bool>();   // a copy was seen with its EffectLife

        // The cue sounds playing now, each with how loud it was going to be heard.
        sealed class Voice
        {
            public Entity Entity;
            public float Loudness;
        }
        static readonly List<Voice> voices = new List<Voice>();
        static float[] heard = new float[16];

        // The last cues played, for SameCueSeconds.
        struct Recent
        {
            public ulong Asset;
            public uint Index, Generation;
            public float At;
        }
        static readonly List<Recent> recent = new List<Recent>();
        internal static int RecentCount { get { return recent.Count; } }   // (tests)

        // Effect copies not yet looked at for an EffectLife (a copy's scripts start the frame after it is made).
        sealed class Made
        {
            public Entity Copy;
            public ulong Asset;
            public int Frame;
            public string Where;
        }
        static readonly List<Made> made = new List<Made>();

        static float lastNow = -1f;

        /// <summary>
        /// Plays the event's cue if it has one (a sound or an effect prefab as its asset). Call it from the
        /// actor's OnAnimationEvent with every event it hears. True if something played.
        /// </summary>
        public static bool Play(AnimationEvent e)
        {
            if (!Enabled) return false;
            float now = Time.ElapsedTime;
            if (now < lastNow) Reset();   // a new Play session: the clock started again (statics outlive a session)
            lastNow = now;
            if (made.Count > 0) LookAtCopies(Time.FrameCount);
            if (e.Asset == 0 || e.Kind == AnimationEventKind.Ended) return false;
            Entity part = e.Source;
            if (part == null || !part.IsAlive) return false;
            byte kind = KindOf(e);
            if (kind != KindSound && kind != KindEffect) return false;
            if (Repeated(e.Asset, part, now)) return false;

            Vector3 at; Quaternion turn;
            Place(part, e.Text, out at, out turn);
            Camera camera = Camera.Main;
            float far = camera != null ? (at - camera.Entity.Transform.WorldPosition).Length : 0f;
            float amount = e.Number > 0f ? e.Number : 1f;
            bool played = kind == KindSound ? PlaySound(sounds[e.Asset], at, Math.Min(1f, amount), far)
                                            : PlayEffect(e, effects[e.Asset], at, turn, amount, far);
            if (played) recent.Add(new Recent { Asset = e.Asset, Index = part.Index, Generation = part.Generation, At = now });
            return played;
        }

        /// <summary>
        /// Where a cue with this Text plays on a part: the bone of its model called that, else the foot with that
        /// label, else the part itself (with its turn).
        /// </summary>
        public static void Place(Entity part, string text, out Vector3 at, out Quaternion turn)
        {
            at = part.Transform.WorldPosition;
            turn = part.Transform.WorldRotation;
            if (string.IsNullOrEmpty(text) || !part.HasComponent<Animator>()) return;
            Animator animator = part.Animator;
            Vector3 position; Quaternion rotation;
            int bone = animator.FindBone(text);
            if (bone >= 0 && animator.GetBone(bone, out position, out rotation)) { at = position; turn = rotation; return; }
            if (animator.FootPosition(text, out position)) at = position;
        }

        // The asset's kind (and the asset itself), from the engine the first time.
        static byte KindOf(AnimationEvent e)
        {
            byte kind;
            if (kinds.TryGetValue(e.Asset, out kind)) return kind;
            AudioClip sound = e.AssetSound;
            Prefab effect = sound == null ? e.AssetPrefab : null;
            kind = sound != null ? KindSound : effect != null ? KindEffect : KindOther;
            if (sound != null) sounds[e.Asset] = sound;
            if (effect != null) effects[e.Asset] = effect;
            kinds[e.Asset] = kind;
            return kind;
        }

        // Played already from this part within SameCueSeconds? (Also forgets the old ones. None is from the future:
        // a clock that went back is a new session, and Reset forgot them.)
        static bool Repeated(ulong asset, Entity part, float now)
        {
            bool repeated = false;
            for (int i = recent.Count - 1; i >= 0; i--)
            {
                if (now - recent[i].At > SameCueSeconds) { recent.RemoveAt(i); continue; }
                if (recent[i].Asset == asset && recent[i].Index == part.Index && recent[i].Generation == part.Generation) repeated = true;
            }
            return repeated;
        }

        static bool PlaySound(AudioClip clip, Vector3 at, float volume, float far)
        {
            if (clip == null || !(volume > 0f) || far > SoundWithin) return false;
            float minDistance = Math.Max(0.1f, SoundMinDistance);
            float maxDistance = Math.Max(minDistance + 0.1f, SoundMaxDistance);
            float loudness = FootstepEffects.HeardLoudness(volume, far, minDistance, maxDistance);

            for (int i = voices.Count - 1; i >= 0; i--)
                if (voices[i].Entity == null || !voices[i].Entity.IsAlive) voices.RemoveAt(i);
            if (heard.Length < voices.Count) heard = new float[voices.Count * 2];
            for (int i = 0; i < voices.Count; i++) heard[i] = voices[i].Loudness;
            int choice = FootstepEffects.ChooseVoice(heard, voices.Count, MostVoices, loudness);
            if (choice == FootstepEffects.NoVoice) return false;
            if (choice >= 0)
            {
                // Every voice taken: this cue is heard louder than the quietest one, which makes way.
                Entity cut = voices[choice].Entity;
                voices.RemoveAt(choice);
                if (cut.HasComponent<AudioSource>()) cut.AudioSource.Stop();   // its entity goes once it has stopped
                else Entity.Destroy(cut);
            }

            Entity voice = PlaySoundAt(clip, at, volume);
            if (voice == null) return false;
            if (voice.HasComponent<AudioSource>())
            {
                voice.AudioSource.MinDistance = minDistance;   // the one-shot plays later this frame, with these
                voice.AudioSource.MaxDistance = maxDistance;
            }
            voices.Add(new Voice { Entity = voice, Loudness = loudness });
            ++SoundsPlayed;
            return true;
        }

        static bool PlayEffect(AnimationEvent e, Prefab prefab, Vector3 at, Quaternion turn, float size, float far)
        {
            if (prefab == null || far > EffectWithin) return false;
            Entity copy = PlayEffectAt(prefab, at, turn, size);
            if (copy == null) return false;
            if (!effectsEnd.ContainsKey(e.Asset))
                made.Add(new Made { Copy = copy, Asset = e.Asset, Frame = Time.FrameCount, Where = Describe(e) });
            ++EffectsPlayed;
            return true;
        }

        // The copies made on an earlier frame: an EffectLife ends them (that prefab is fine from now on); without
        // one, nothing would, so they go now and the prefab plays no more.
        static void LookAtCopies(int frame)
        {
            for (int i = made.Count - 1; i >= 0; i--)
            {
                Made m = made[i];
                if (m.Copy == null || !m.Copy.IsAlive) { made.RemoveAt(i); continue; }   // gone already: the next copy is looked at
                if (m.Frame == frame) continue;                                         // its scripts start next frame
                made.RemoveAt(i);
                if (m.Copy.GetComponent<EffectLife>() != null) { effectsEnd[m.Asset] = true; continue; }
                Entity.Destroy(m.Copy);
                byte kind;
                if (kinds.TryGetValue(m.Asset, out kind) && kind == KindRefused) continue;
                kinds[m.Asset] = KindRefused;
                Prefab prefab;
                string name = effects.TryGetValue(m.Asset, out prefab) && prefab != null ? prefab.Name : m.Asset.ToString("X");
                Log.Warning("[AnimationCues] The effect prefab '" + name + "' (" + m.Where + ") has no EffectLife on its top " +
                            "entity, so its copies would never end: it is not played as a cue. Give it an EffectLife.");
            }
        }

        static string Describe(AnimationEvent e)
        {
            Entity part = e.Source;
            string who = part != null && part.IsAlive ? part.Name : "?";
            return "the " + e.Name + " event of " + e.Clip + ", on " + who;
        }

        /// <summary>Forgets every asset's kind, the voices and the copies to look at (a new Play session; tests).</summary>
        public static void Reset()
        {
            kinds.Clear(); sounds.Clear(); effects.Clear(); effectsEnd.Clear();
            voices.Clear(); recent.Clear(); made.Clear();
            SoundsPlayed = 0; EffectsPlayed = 0;
            lastNow = -1f;
        }
    }
}
