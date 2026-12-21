/*************************************************************************
* \file:         AnimationEvent.cs
* \author:       Chewn Thing Kwan
* \par:          Email: kwan.c@digipen.edu
* \date          20 December 2026
* \version       1.2
* \brief         What EntityScript.OnAnimationEvent gets: an event on a clip
*                that an animation has just passed (animation plan step 3).
*                Part of Crucible.ScriptCore.dll.
*
* \details
*        public override void OnAnimationEvent(AnimationEvent e)
*        {
*            if (e.Is("Hit")) DealDamage();                     // a moment
*            if (e.Name == "Active") hitArea.On = e.Began;       // a window: began / ended
*            if (e.Is("Footstep")) Thud(e.Text);                 // "L" or "R"
*        }
*
*    The events live beside the model, by clip name (<model>.animevents),
*    and fire as the clip's own clock passes them: Speed 0 (a hit stop) and
*    Pause hold them with the pose. Heard by the scripts of the entity whose
*    animation it is (e.Source) and of each of its ancestors, so a mech's
*    script hears its arm's Hit; at the start of the frame after the
*    animation passed it, before OnUpdate; only while Playing.
*
*    From the engine's AnimationEventMessage (Animation/AnimationEventMessage.h).
*
*    v1.1  Layer: which of the controller's layers played the clip (0 the
*          base layer; animation plan step 6, 21 Dec 2026). A layer's
*          events fire while its weight is above 0.
*    v1.2  AssetPrefab / AssetSound: the event's asset (dropped on it in the
*          Animator panel's Timeline) as an effect prefab or a sound, or null
*          for anything else, so a script can play it (AnimationCues.cs plays
*          them for the mech and the golems; animation plan step 8, 22 Dec
*          2026). C++ side: AnimatorBindings.cpp (AssetKindInternal).
*
**************************************************************************/
using System.Runtime.CompilerServices;

namespace Crucible
{
    /// <summary>What kind of animation event: a moment, or a window beginning or ending.</summary>
    public enum AnimationEventKind
    {
        /// <summary>A moment: the clip's clock passed it (Hit, Fire, Footstep ...).</summary>
        Moment = 0,
        /// <summary>A window began: the clock entered it (Active, Trail, Cancel ...).</summary>
        Began = 1,
        /// <summary>A window ended: the clock left it, or its clip stopped playing.</summary>
        Ended = 2
    }

    /// <summary>An event on a clip that an animation passed. Unity's AnimationEvent.</summary>
    public struct AnimationEvent
    {
        /// <summary>The event's name: "Hit", "Footstep" ...</summary>
        public string Name { get; private set; }
        /// <summary>A moment, or a window that began or ended.</summary>
        public AnimationEventKind Kind { get; private set; }
        /// <summary>The entity whose animation it is (the part: an arm, the legs). It may be gone since: check IsAlive.</summary>
        public Entity Source { get; private set; }
        /// <summary>The clip's name in the model.</summary>
        public string Clip { get; private set; }
        /// <summary>The controller state that played it ("" for a clip played without a controller).</summary>
        public string State { get; private set; }
        /// <summary>Where the event is in its clip, in seconds (a window: where it starts).</summary>
        public float Time { get; private set; }
        /// <summary>A window's length in seconds; 0 for a moment.</summary>
        public float Duration { get; private set; }
        /// <summary>The event's own number (set in the events file), 0 if none.</summary>
        public float Number { get; private set; }
        /// <summary>The event's own text (a footstep's side: "L", "R" ...), "" if none.</summary>
        public string Text { get; private set; }
        /// <summary>The event's asset id (an effect prefab, a sound), 0 if none.</summary>
        public ulong Asset { get; private set; }
        /// <summary>Which of the controller's layers played the clip: 0 the base layer, 1 the first layer above it ...
        /// (as Animator.GetLayerIndex). 0 for a clip played without a controller.</summary>
        public int Layer { get; private set; }

        /// <summary>True for a moment.</summary>
        public bool IsMoment { get { return Kind == AnimationEventKind.Moment; } }
        /// <summary>True when a window began.</summary>
        public bool Began { get { return Kind == AnimationEventKind.Began; } }
        /// <summary>True when a window ended.</summary>
        public bool Ended { get { return Kind == AnimationEventKind.Ended; } }

        /// <summary>A moment, or a window beginning, called `name` (the usual question).</summary>
        public bool Is(string name)
        {
            return Kind != AnimationEventKind.Ended && Name == name;
        }

        internal AnimationEvent(AnimationEventKind kind, Entity source, string name, string clip, string state,
                                float time, float duration, float number, string text, ulong asset, int layer = 0) : this()
        {
            Kind = kind;
            Source = source;
            Name = name ?? string.Empty;
            Clip = clip ?? string.Empty;
            State = state ?? string.Empty;
            Time = time;
            Duration = duration;
            Number = number;
            Text = text ?? string.Empty;
            Asset = asset;
            Layer = layer;
        }

        /// <summary>The event's asset as a prefab (an effect to play), or null: no asset, or another kind of asset.</summary>
        public Prefab AssetPrefab
        {
            get { return AssetKind == KindPrefab ? Prefab.FromId(AssetLow, AssetHigh) : null; }
        }

        /// <summary>The event's asset as a sound (an audio file), or null: no asset, or another kind of asset.</summary>
        public AudioClip AssetSound
        {
            get { return AssetKind == KindSound ? AudioClip.FromId(AssetLow, AssetHigh) : null; }
        }

        // What AssetKindInternal answers.
        const int KindPrefab = 1, KindSound = 2;
        int AssetLow { get { return unchecked((int)(uint)Asset); } }
        int AssetHigh { get { return unchecked((int)(uint)(Asset >> 32)); } }
        int AssetKind { get { return Asset == 0 ? 0 : AssetKindInternal(AssetLow, AssetHigh); } }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern int AssetKindInternal(int low, int high);

        public override string ToString()
        {
            string what = Kind == AnimationEventKind.Began ? " began" : Kind == AnimationEventKind.Ended ? " ended" : "";
            return Name + what + " (" + Clip + " at " + Time.ToString("0.000") + " s" + (Text.Length > 0 ? ", " + Text : "") + ")";
        }
    }
}
