/*************************************************************************
* \file:         Animator.cs
* \author:       Tan Chun Kwang Xavier
* \par:          Email: chunkwangxavier.tan@digipen.edu
* \author:       Hugo Low Ren Hao (v1.1: Speed, for hit stop)
* \par:          Email: low.h@digipen.edu
* \date          30 October 2026
* \version       1.6 (18 Dec 2026: Play, CrossFade, the questions; 19 Dec: bones turned by code;
*                21 Dec: where a state's clip has its events; then where a foot is; layers)
* \brief         C# access to an entity's Animator controller parameters,
*                and its playback Speed. Part of Crucible.ScriptCore.dll.
*
* \details
*    Use it from a script as `Animator.SetBool("Running", true);`.
*    Each call goes to C++ (ManagedAnimatorParameter in Bindings/AnimatorBindings.cpp),
*    which queues the change for the animation system's next update.
*    Every setter returns false if the entity has no animator, the
*    parameter does not exist, or it has a different type. A parameter or
*    state that does not exist is also named in the Console, once.
*
*    Play / CrossFade start a state by name. They are queued like the
*    parameters (applied before them in the next update) and stay on this
*    machine: on a network object the state follows the synced parameters.
*
*    The questions (StateName, NormalizedTime, BlendWeight, StateLength ...)
*    answer what the last update left: something asked for this frame shows
*    from the next one. Before an animator's first update they answer as if
*    there were none ("" and 0).
*
*    Where a clip has its events (EventTime, EventEnd, HasEvent): seconds
*    from the start of a state to an event on the clip it plays (a Hit, a
*    Cancel, a Trail window), at Speed 1 and the state's own speed, read
*    from the events beside the model (<MODEL>.animevents, the Animator
*    panel's Timeline). For gameplay that has to know ahead when a clip
*    gets there; the event itself still arrives as OnAnimationEvent.
*
*    Bones turned by code (the pose hook): FindBone gives a bone's number,
*    GetBone where it is in the world, and SetBoneRotation gives it a WORLD
*    rotation that replaces the clip's, every frame from the next update
*    until ClearBoneRotation (its children follow; sockets and drawing see
*    it). Local to this machine. Used by RollingBall (the ball legs).
*
*    FootPosition("L") gives where a foot is in the world, as drawn (foot
*    planting included), for the legs the AnimatedModel's footLegs names,
*    planted or not. The labels are those of the clips' Footstep events:
*    "L" / "R", or "FL" "FR" "BL" "BR" for more than two legs. Used by
*    FootstepEffects (a sound and dust where the foot came down).
*
*    Layers (the Animator panel's layer bar): a controller may have layers
*    above its base layer, each its own states on the same parameters, put
*    on top of the pose below on the bones of its mask (a recoil added on
*    whatever the body does). Numbered as Unity: 0 "Base Layer", 1 the
*    first above it. GetLayerWeight / SetLayerWeight fade a layer in and
*    out (0..1) from the next update on; a weight set here is local to this
*    machine. OnAnimationEvent's e.Layer says which layer's clip it was.
*
**************************************************************************/
using System.Runtime.CompilerServices;

namespace Crucible
{
    /// <summary>
    /// Sets parameters on the Animator controller of the script's entity.
    /// Get it through EntityScript.Animator.
    /// </summary>
    // Bound to this script's entity. Only controls Animator parameters; no
    // movement, physics, input or root-motion APIs are introduced here.
    public sealed class Animator
    {
        private readonly EntityIdentity entity;
        internal Animator(EntityIdentity owner)
        {
            entity = owner;
        }

        /// <summary>The entity this component is on (Unity's .gameObject), e.g. target.Entity.Name.</summary>
        public Entity Entity { get { return new Entity(entity.Index, entity.Generation); } }
        /// <summary>Sets a Bool parameter. Returns false if it could not be set.</summary>
        public bool SetBool(string name, bool value)
        {
            return Set(name, 0, value ? 1 : 0, 0);
        }
        /// <summary>Sets a Float parameter. Returns false if it could not be set.</summary>
        public bool SetFloat(string name, float value)
        {
            return Set(name, 1, 0, value);
        }
        /// <summary>Sets an Integer parameter. Returns false if it could not be set.</summary>
        public bool SetInteger(string name, int value)
        {
            return Set(name, 2, value, 0);
        }
        /// <summary>Fires a Trigger parameter. Returns false if it could not be set.</summary>
        public bool SetTrigger(string name)
        {
            return Set(name, 3, 0, 0);
        }
        /// <summary>Clears a Trigger that has not been consumed yet.</summary>
        public bool ResetTrigger(string name)
        {
            return Set(name, 4, 0, 0);
        }
        /// <summary>
        /// Playback speed (Unity's animator.speed): 1 normal, 0 holds the current pose (hit stop),
        /// 2 double speed. Reads 1 if the entity has no animated model; setting one does nothing.
        /// Unlike the parameters, it takes effect straight away (not queued).
        /// </summary>
        public float Speed
        {
            get { float v; return GetSpeedInternal(unchecked((int)entity.Index), unchecked((int)entity.Generation), out v) != 0 ? v : 1f; }
            set { SetSpeedInternal(unchecked((int)entity.Index), unchecked((int)entity.Generation), ref value); }
        }
        /// <summary>
        /// Cuts straight to the state named `state` (Unity's Play). Returns false if there is no such state.
        /// </summary>
        public bool Play(string state)
        {
            return CrossFade(state, 0f, 0f);
        }
        /// <summary>
        /// Blends to the state named `state` over `seconds` (Unity's CrossFadeInFixedTime), starting it
        /// `offset` of the way into its clip (0..1). Interrupts a blend already running.
        /// Returns false if there is no such state or a number is out of range.
        /// </summary>
        public bool CrossFade(string state, float seconds, float offset = 0f)
        {
            if (string.IsNullOrEmpty(state)) return false;
            return PlayInternal(unchecked((int)entity.Index), unchecked((int)entity.Generation), state, seconds, offset) != 0;
        }
        /// <summary>The state playing ("" if none). While blending, the state being left.</summary>
        public string StateName { get { return StateInternal(unchecked((int)entity.Index), unchecked((int)entity.Generation), 0) ?? ""; } }
        /// <summary>The state being blended to ("" when not blending).</summary>
        public string NextStateName { get { return StateInternal(unchecked((int)entity.Index), unchecked((int)entity.Generation), 1) ?? ""; } }
        /// <summary>True if `state` is playing or being blended to.</summary>
        public bool IsInState(string state)
        {
            return !string.IsNullOrEmpty(state) && (StateName == state || NextStateName == state);
        }
        /// <summary>True while a crossfade runs.</summary>
        public bool IsBlending { get { return NextStateName.Length > 0; } }
        /// <summary>How far a crossfade has got, 0..1 (0 when not blending).</summary>
        public float BlendWeight { get { return Query(1, null, 0f); } }
        /// <summary>
        /// Cycles of the playing state since it was entered: 0.5 = half way through its clip, 1 = its end
        /// (a clip that does not loop stays at 1 or more), 2.25 = a quarter into its third loop.
        /// </summary>
        public float NormalizedTime { get { return Query(0, null, 0f); } }
        /// <summary>
        /// Seconds one pass of `state` takes at Speed 1 (its clip's length / its state speed).
        /// 0 for the rest pose; -1 if there is no such state.
        /// </summary>
        public float StateLength(string state) { return string.IsNullOrEmpty(state) ? -1f : Query(2, state, -1f); }
        /// <summary>True if the controller has a state named `state`.</summary>
        public bool HasState(string state) { return !string.IsNullOrEmpty(state) && Query(3, state, 0f) != 0f; }
        /// <summary>True if the controller has a parameter named `name` (of any type).</summary>
        public bool HasParameter(string name) { return !string.IsNullOrEmpty(name) && Query(4, name, 0f) != 0f; }

        /// <summary>
        /// Seconds from the start of `state` to the first event called `name` on the clip it plays (a window:
        /// to where it begins), at Speed 1 and the state's own speed: 0.7 for a Hit on frame 21 of a 30 fps clip
        /// at speed 1, 0.583 at speed 1.2. Played backwards, counted from the clip's end. -1 if the clip has no
        /// such event, there is no such state, or the animator has not run yet.
        /// </summary>
        public float EventTime(string state, string name) { return EventQuery(state, name, 0); }
        /// <summary>Where that event's window ends, on the same clock (a moment: the same as EventTime); -1 if none.</summary>
        public float EventEnd(string state, string name) { return EventQuery(state, name, 1); }
        /// <summary>True if the clip `state` plays has an event called `name`.</summary>
        public bool HasEvent(string state, string name) { return EventTime(state, name) >= 0f; }

        /// <summary>
        /// The number of the model's bone (node) called `name`: -1 if there is none, -2 if the model
        /// has not been evaluated yet (ask again next frame).
        /// </summary>
        public int FindBone(string name)
        {
            if (string.IsNullOrEmpty(name)) return -1;
            return FindBoneInternal(unchecked((int)entity.Index), unchecked((int)entity.Generation), name);
        }
        /// <summary>Where a bone is in the world, and its world rotation, in the pose the last update made.</summary>
        public bool GetBone(int bone, out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.Zero; rotation = Quaternion.Identity;
            return bone >= 0 && BoneWorldInternal(unchecked((int)entity.Index), unchecked((int)entity.Generation), bone,
                                                  out position, out rotation) != 0;
        }
        /// <summary>
        /// From the next update on, the bone has this WORLD rotation after the animation (replacing the
        /// clip's), every frame until ClearBoneRotation. False if the bone or the rotation is not valid.
        /// </summary>
        public bool SetBoneRotation(int bone, Quaternion worldRotation)
        {
            return bone >= 0 && SetBoneRotationInternal(unchecked((int)entity.Index), unchecked((int)entity.Generation), bone,
                                                        ref worldRotation) != 0;
        }
        /// <summary>The clip moves the bone again. -1 = every bone this animator's scripts turned.</summary>
        public bool ClearBoneRotation(int bone)
        {
            return ClearBoneRotationInternal(unchecked((int)entity.Index), unchecked((int)entity.Generation), bone) != 0;
        }

        /// <summary>
        /// Where the foot labelled `foot` ("L", "R"; "FL", "FR", "BL", "BR" with more than two legs: the
        /// clips' Footstep text) is in the world, as last drawn (foot planting included). The legs are
        /// those the AnimatedModel's Foot Legs names, planted or not. False if there is no such foot.
        /// </summary>
        public bool FootPosition(string foot, out Vector3 position)
        {
            position = Vector3.Zero;
            return !string.IsNullOrEmpty(foot) &&
                   FootWorldInternal(unchecked((int)entity.Index), unchecked((int)entity.Generation), foot, out position) != 0;
        }

        // ---- Layers (animation plan step 6) ----
        /// <summary>The controller's layers, the base layer included: 1 for a controller without layers. 0 without a controller.</summary>
        public int LayerCount { get { return (int)LayerQuery(0, 0, null, 0f); } }
        /// <summary>The number of the layer called `name`: 0 for "Base Layer", 1 for the first layer above it ...; -1 if there is none.</summary>
        public int GetLayerIndex(string name)
        {
            return string.IsNullOrEmpty(name) ? -1 : (int)LayerQuery(1, 0, name, -1f);
        }
        /// <summary>A layer's name ("Base Layer" for 0); "" if there is no such layer.</summary>
        public string GetLayerName(int layer)
        {
            return LayerNameInternal(unchecked((int)entity.Index), unchecked((int)entity.Generation), 0, layer) ?? "";
        }
        /// <summary>How much of a layer shows, 0..1 (the base layer: always 1). 0 if there is no such layer.</summary>
        public float GetLayerWeight(int layer) { return LayerQuery(2, layer, null, 0f); }
        /// <summary>How much of the layer called `name` shows, 0..1. 0 if there is no such layer.</summary>
        public float GetLayerWeight(string layer) { int i = GetLayerIndex(layer); return i < 0 ? 0f : GetLayerWeight(i); }
        /// <summary>
        /// How much of a layer above the base shows, from the next update on: 0 none, 1 all of it (clamped to
        /// 0..1). At 0 it still runs (its states change and its clock goes on) but shows nothing and sends no
        /// events. Kept until the controller changes or play stops; local to this machine (not sent over the
        /// network). False for the base layer (always 1), no such layer, or a weight that is not a number.
        /// </summary>
        public bool SetLayerWeight(int layer, float weight)
        {
            return SetLayerWeightInternal(unchecked((int)entity.Index), unchecked((int)entity.Generation), layer, ref weight) != 0;
        }
        /// <summary>SetLayerWeight by the layer's name.</summary>
        public bool SetLayerWeight(string layer, float weight)
        {
            int i = GetLayerIndex(layer);
            return i >= 1 && SetLayerWeight(i, weight);
        }
        /// <summary>The state playing in a layer ("" if none; layer 0 is StateName). While it fades, the state being left.</summary>
        public string LayerStateName(int layer)
        {
            return LayerNameInternal(unchecked((int)entity.Index), unchecked((int)entity.Generation), 1, layer) ?? "";
        }
        /// <summary>The state a layer is fading to ("" when it is not fading).</summary>
        public string LayerNextStateName(int layer)
        {
            return LayerNameInternal(unchecked((int)entity.Index), unchecked((int)entity.Generation), 2, layer) ?? "";
        }
        /// <summary>True if `state` is playing in the layer, or being faded to.</summary>
        public bool IsInLayerState(int layer, string state)
        {
            return !string.IsNullOrEmpty(state) && (LayerStateName(layer) == state || LayerNextStateName(layer) == state);
        }

        private float LayerQuery(int what, int layer, string name, float otherwise)
        {
            float v;
            return LayerInternal(unchecked((int)entity.Index), unchecked((int)entity.Generation), what, layer, name, out v) != 0 ? v : otherwise;
        }
        private float EventQuery(string state, string name, int end)
        {
            if (string.IsNullOrEmpty(state) || string.IsNullOrEmpty(name)) return -1f;
            float v;
            return EventTimeInternal(unchecked((int)entity.Index), unchecked((int)entity.Generation), state, name, end, out v) != 0 ? v : -1f;
        }
        private float Query(int what, string name, float otherwise)
        {
            float v;
            return QueryInternal(unchecked((int)entity.Index), unchecked((int)entity.Generation), what, name, out v) != 0 ? v : otherwise;
        }
        // Packs the call for C++. `operation` matches ScriptAnimatorOperation:
        // 0 Bool, 1 Float, 2 Integer, 3 Trigger, 4 ResetTrigger.
        private bool Set(string name, int operation, int integer, float number)
        {
            return SetParameterInternal(unchecked((int)entity.Index), unchecked((int)entity.Generation), name,
                                        operation, integer, number) != 0;
        }
        // Implemented in C++: ManagedAnimatorParameter() in Engine/src/Scripting/Bindings/AnimatorBindings.cpp.
        // int, rather than native bool, keeps the internal-call ABI explicit.
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern int SetParameterInternal(int index, int generation, string name, int operation,
                                                       int integer, float number);
        // Implemented in C++: ManagedAnimatorGetSpeed / ManagedAnimatorSetSpeed, same file.
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern int GetSpeedInternal(int index, int generation, out float value);
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern int SetSpeedInternal(int index, int generation, ref float value);
        // Implemented in C++: ManagedAnimatorPlay, ManagedAnimatorState, ManagedAnimatorQuery, same file.
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern int PlayInternal(int index, int generation, string state, float seconds, float offset);
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern string StateInternal(int index, int generation, int which);
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern int QueryInternal(int index, int generation, int what, string name, out float value);
        // Implemented in C++: ManagedAnimatorEventTime, same file.
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern int EventTimeInternal(int index, int generation, string state, string name, int end, out float value);
        // Implemented in C++: ManagedAnimatorFindBone, BoneWorld, SetBoneRotation, ClearBoneRotation, same file.
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern int FindBoneInternal(int index, int generation, string name);
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern int BoneWorldInternal(int index, int generation, int bone, out Vector3 position, out Quaternion rotation);
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern int SetBoneRotationInternal(int index, int generation, int bone, ref Quaternion rotation);
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern int ClearBoneRotationInternal(int index, int generation, int bone);
        // Implemented in C++: ManagedAnimatorFootWorld, same file.
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern int FootWorldInternal(int index, int generation, string foot, out Vector3 position);
        // Implemented in C++: ManagedAnimatorLayer, ManagedAnimatorLayerName, ManagedAnimatorSetLayerWeight, same file.
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern int LayerInternal(int index, int generation, int what, int layer, string name, out float value);
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern string LayerNameInternal(int index, int generation, int which, int layer);
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern int SetLayerWeightInternal(int index, int generation, int layer, ref float weight);
    }
}
