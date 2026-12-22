#pragma once
#include "Animation/ModelPose.h"
#include "Animation/AnimationEvents.h"
#include <cmath>
#include <string_view>

namespace Crucible {
    enum class AnimatorParameterType : uint8_t { Float, Integer, Bool, Trigger };
    enum class AnimatorConditionMode : uint8_t { If, IfNot, Greater, Less, Equals, NotEqual };

    struct AnimatorValue {
        float number = 0.0f;
        int32_t integer = 0;
        bool boolean = false;
    };
    struct AnimatorParameter {
        std::string name;
        AnimatorParameterType type = AnimatorParameterType::Float;
        AnimatorValue initial;
        // Trigger only: cleared when a state change starts, if no transition used it by then.
        // Off by default, so a trigger set in one state may still fire in a later one (as before).
        bool resetOnStateChange = false;
    };
    // ---- Blend trees (animation plan step 7b, 19 Dec 2026) ----
    // A state can blend several clips by one parameter (1D) or two (2D) instead of playing one.
    enum class AnimatorBlendType : uint8_t {
        None,      // the state plays its own clip
        Simple1D,  // by one parameter: each motion sits at a threshold; the two around the value are mixed
        Freeform2D // by two parameters: each motion sits at a point; weights by gradient bands (Unity's
                   // "freeform cartesian"), so a motion right at the point plays alone
    };
    struct AnimatorMotion {
        uint32_t clip = InvalidModelIndex; // fallback number, as AnimatorState::clip
        std::string clipName;              // by name first, as AnimatorState::clipName
        float threshold = 0.0f;            // Simple1D: where on the parameter it plays alone
        glm::vec2 position{0.0f};          // Freeform2D: where in (parameterX, parameterY) it plays alone
        float speed = 1.0f;                // x this motion's own rate (its length counts as length / |speed|)
        // Step 7c: how fast the clip's planted feet move over the ground at rate 1, in model units per
        // second (measured from the feet: Tools/make_controllers.py). 0 = unknown: no stride matching.
        float groundSpeed = 0.0f;
    };
    struct AnimatorBlendTree {
        AnimatorBlendType type = AnimatorBlendType::None;
        uint32_t parameterX = InvalidModelIndex; // a Float or Integer parameter
        uint32_t parameterY = InvalidModelIndex; // Freeform2D only
        // Simple1D: thresholds strictly increasing. Freeform2D: positions all different. 1..64.
        std::vector<AnimatorMotion> motions;
        // ---- Stride matching (step 7c) ----
        // A Float parameter holding the real ground speed (m/s in the world), or InvalidModelIndex for
        // none. With it, the cycle plays faster or slower so the feet cover that ground, but only by
        // cadenceMin..cadenceMax times; the rest of a speed change is left to the stride (foot planting
        // lengthens it). Needs the motions' groundSpeed and the instance's ground scale.
        uint32_t strideParameter = InvalidModelIndex;
        float cadenceMin = 1.0f, cadenceMax = 1.0f;
    };

    struct AnimatorState {
        std::string name;
        uint32_t clip = InvalidModelIndex; // rest pose is a valid state
        // The clip's name in the model. When set it wins over `clip`: a re-export that adds or
        // reorders clips keeps the right one (see ResolveAnimatorClips). Empty = by number only.
        std::string clipName;
        float speed = 1.0f;
        bool loop = true;
        // With a blend tree, the motions play and `clip` is only what an older reader plays.
        // All motions share one cycle: the state's place is a fraction of it (0..1), each motion is
        // sampled at that fraction of its own clip, and one cycle lasts the weighted mix of the
        // motions' lengths. So feet stay in step across the blend and a weight change never jumps.
        AnimatorBlendTree blend;
        // A Float parameter that multiplies `speed` while the state plays, or InvalidModelIndex for none (22 Dec 2026):
        // an attack-speed buff, a chain whose later hits play faster. Read every update, so it may change while the
        // state plays; a value that is not a number counts as 1. StateLength and EventTime use its value now.
        // (Last, so that code which lists a state's first members in order still means the same.)
        uint32_t speedParameter = InvalidModelIndex;
        // A Float parameter that GIVES the state's place in its cycle instead of the clock (Unity's "Motion Time"),
        // or InvalidModelIndex (22 Dec 2026): 0 = the clip's start, 0.5 = half way, 1 = its end; a looping state
        // takes the fraction (2.25 = a quarter in). For a clip that must stay in step with something else: the
        // torso's arm swing with the legs' stride. The state's speed and the playback speed then do not move it
        // (a playback speed of 0, a hit stop, still holds it). Its events fire as the place moves forward.
        uint32_t timeParameter = InvalidModelIndex;
        bool IsBlendTree() const { return blend.type != AnimatorBlendType::None; }
    };
    struct AnimatorCondition {
        uint32_t parameter = InvalidModelIndex;
        AnimatorConditionMode mode = AnimatorConditionMode::If;
        AnimatorValue threshold;
    };
    struct AnimatorTransition {
        uint32_t from = InvalidModelIndex; // Any State
        uint32_t to = InvalidModelIndex;
        float duration = 0.2f;             // seconds at playback speed 1
        float offset = 0.0f;               // destination normalized start offset
        bool hasExitTime = false;
        float exitTime = 1.0f;             // entry offset + normalized cycles travelled
        bool canTransitionToSelf = false;
        // May start while a crossfade is still running, if it leaves Any State or the
        // crossfade's destination (its exit time is then measured on the destination's clock).
        bool interruptible = false;
        // The destination starts at the same point of its cycle as the state being left (the fraction
        // of its current loop) instead of at `offset`: for switching between walk / run / strafe
        // states without restarting the stride.
        bool keepPhase = false;
        std::vector<AnimatorCondition> conditions; // AND; array order sets priority
    };
    // ---- Layers (animation plan step 6, 21 Dec 2026) ----
    // How a layer goes on top of the layers below it, on the bones of its mask.
    enum class AnimatorLayerBlend : uint8_t {
        Override,   // its pose replaces theirs, by its weight
        Additive    // what its clip does since the clip's first frame (a recoil, a flinch) is added to theirs
    };
    struct AnimatorLayer;
    // Shared immutable definition, independent of ECS, renderer and editor.
    struct AnimatorController {
        uint32_t entryState = 0;
        std::vector<AnimatorParameter> parameters;
        std::vector<AnimatorState> states;
        std::vector<AnimatorTransition> transitions;
        // Layers above these states (the base layer), bottom to top (step 6). Each runs its own states and
        // clock on the same parameters. Empty for most controllers, which then behave exactly as before.
        std::vector<AnimatorLayer> layers;
    };
    struct AnimatorLayer {
        std::string name;                 // unique; "Base Layer" is the base layer's
        AnimatorLayerBlend blend = AnimatorLayerBlend::Override;
        float weight = 1.0f;              // 0..1 (scripts may change it while playing: Animator.SetLayerWeight)
        // The bones it moves, by name, each by itself (a bone's children move only if they are listed too;
        // they still follow it as children do). Empty = every bone.
        std::vector<std::string> mask;
        // Its entry state, states and transitions, as the base layer's. A state with no clip (the rest pose
        // on the base layer) shows nothing here: the layers below show through. Its `parameters` are the
        // controller's own (SyncAnimatorLayerParameters copies them in) and it has no layers of its own.
        AnimatorController machine;
    };
    inline constexpr std::string_view AnimatorBaseLayerName = "Base Layer";
    // Copies the controller's parameters into every layer (after they change): each layer's machine keeps a
    // copy so that it can run as a controller of its own.
    ENGINE_API void SyncAnimatorLayerParameters(AnimatorController&);
    ENGINE_API bool ValidateAnimatorController(const AnimatorController&, std::string& error,
                                               const ModelResource* model = nullptr);
    // Which clip of `model` each state plays: by clipName where it names exactly one clip,
    // otherwise by number. A name that is missing or not unique, or a number that disagrees
    // with the name, adds a line to `warnings`. Fails (false, `error`) only when a state can
    // play no clip of this model at all. clips[i] = InvalidModelIndex is the rest pose.
    // A blend-tree state's entry in `clips` is its first motion's clip; its motions' clips go to
    // motionClips[state] (empty for a state without a tree), resolved by the same rules.
    ENGINE_API bool ResolveAnimatorClips(const AnimatorController&, const ModelResource& model,
                                         std::vector<uint32_t>& clips, std::string& error,
                                         std::vector<std::string>* warnings = nullptr,
                                         std::vector<std::vector<uint32_t>>* motionClips = nullptr);
    // A blend tree's weights for the given parameter values (one per motion, summing to 1; empty
    // for a state without a tree). Exposed for the tests and the Editor.
    ENGINE_API void AnimatorBlendWeights(const AnimatorBlendTree&, float x, float y, std::vector<float>& weights);

    // Mutable value-owned instance. Keep the definition/model alive and immutable
    // until Reset. Copies have independent parameters, clocks and blend buffers.
#ifdef _MSC_VER
#pragma warning(push)
#pragma warning(disable : 4251) // Engine and clients use the same STL/toolchain, as ResourceManager does.
#endif
    class ENGINE_API AnimatorInstance {
    public:
        bool Reset(const AnimatorController&, const ModelResource&, std::string* error = nullptr,
                   float playbackSpeed = 1.0f, std::vector<std::string>* warnings = nullptr);
        // advance=false samples the held state without transitions, clock changes
        // or trigger consumption. Negative speed reverses clips, not fade time.
        bool Update(double deltaSeconds, float playbackSpeed, bool advance, ModelPose& output);
        bool CrossFade(uint32_t state, float duration, float offset = 0.0f,
                       float playbackSpeed = 1.0f);
        bool SetFloat(std::string_view name, float value);
        bool SetInteger(std::string_view name, int32_t value);
        bool SetBool(std::string_view name, bool value);
        bool SetTrigger(std::string_view name);
        bool ResetTrigger(std::string_view name);
        const AnimatorValue* Parameter(uint32_t index) const;
        bool Initialized() const { return m_definition != nullptr; }
        uint32_t CurrentState() const { return m_current; }
        uint32_t NextState() const { return m_next; }
        // Seconds into the current state's clip; for a blend tree, the fraction of its cycle (0..1).
        float Time() const { return m_clock.time; }
        double NormalizedProgress() const { return m_clock.progress; }
        float TransitionWeight() const;
        const AnimatorController* Definition() const { return m_definition; }
        // The state named `name`, or InvalidModelIndex.
        uint32_t FindState(std::string_view name) const;
        // The model clip a state plays here (after name binding), or InvalidModelIndex. For a blend
        // tree, the clip of its heaviest motion right now.
        uint32_t StateClip(uint32_t state) const;
        // Seconds one pass of the state takes at playback speed 1: its clip's length / |state speed|
        // (a blend tree: its cycle at the current weights). 0 for the rest pose or a speed of 0;
        // -1 for no such state.
        float StateLength(uint32_t state) const;
        // A state's own speed now: its `speed`, times its speed parameter's value if it has one (0 for no such state).
        float StateSpeed(uint32_t state) const;
        // A blend tree's motion weights now (from the current parameters). False, and empty, for a
        // state without a tree.
        bool MotionWeights(uint32_t state, std::vector<float>& weights) const;
        // ---- Stride matching (step 7c) ----
        // World metres per model unit along the ground (the entity's world scale); set every frame by
        // AnimatedModelSystem. 0 (the default) turns stride matching off.
        void SetGroundScale(float scale) { m_groundScale = std::isfinite(scale) && scale > 0 ? scale : 0.0f; }
        float GroundScale() const { return m_groundScale; }
        // A per-character cap on the cadence (AnimatedModel::strideMaxCadence): the trees' cadenceMax,
        // but no more than this (at least 1). 0 = the controllers' own range.
        void SetCadenceCap(float cap) { m_cadenceCap = std::isfinite(cap) && cap > 0 ? std::max(1.0f, cap) : 0.0f; }
        // How many times longer than the clip's the stride may be before the cadence rises
        // (AnimatedModel::strideBeforeCadence; foot planting makes the longer stride). 1 = none.
        void SetStrideAllowance(float stride) { m_strideAllowance = std::isfinite(stride) && stride > 1 ? std::min(stride, 4.0f) : 1.0f; }
        // How many times its natural rate a blend tree's cycle plays now for stride matching (1 without).
        float Cadence(uint32_t state) const;
        // How far the feet of what is on screen move over the ground per second now, in model units, at
        // the last update's playback speed (0 where no motion knows its ground speed). Crossfades mix
        // both states by weight. Foot planting divides the real speed by this to lengthen the stride.
        float GroundSpeed() const;
        // ---- Events on clips (step 3) ----
        // What the clip on screen did in the last Update, for its events (AnimationEventTracker): at
        // most two spans, in order: the newest state's clip moved (from where it was to where it is),
        // then, if a state was entered during that update, the new one at its start. Only the NEWEST
        // state counts: during a crossfade the one being faded to, from the moment the fade begins,
        // so a state being faded out fires nothing more; a blend tree reports its heaviest motion's
        // clip. Empty when the update did not advance; a state entered meanwhile (Play while paused)
        // is reported by the next one that does. Reading it changes nothing.
        const std::vector<ClipEventSpan>& EventSpans() const { return m_spans; }
        // When one pass of a state reaches the first event called `name` on the clip it plays here
        // (step 5: the scripts' Animator.EventTime): seconds from the state's start at playback speed 1,
        // that is the event's place in the clip over its length, times StateLength. A window's begin,
        // or its end with `end`. A state played backwards meets its clip's events from the end, so a
        // window there begins at its later edge. A blend tree: its heaviest motion's clip now, over the
        // tree's cycle. An event past its clip's end counts at the end (where it fires). -1 when the
        // clip has no such event, `table` is null, or the state does not exist or does not move.
        float EventTime(uint32_t state, const ClipEventTable* table, std::string_view name, bool end = false) const;
        // ---- Layers (step 6) ----
        // The controller's layers above the base, bottom to top (layer 0 is the first above the base).
        size_t LayerCount() const { return m_layers.size(); }
        // A layer's own state machine as it runs (CurrentState, NextState, Time, EventSpans ... of that layer), or null.
        const AnimatorInstance* Layer(size_t layer) const { return layer < m_layers.size() ? &m_layers[layer] : nullptr; }
        // The layer named `name` (not the base), or -1.
        int FindLayer(std::string_view name) const;
        // A layer's weight now (0..1): the controller's, until SetLayerWeight changes it. 0 for no such layer.
        float LayerWeight(size_t layer) const { return layer < m_layerWeights.size() ? m_layerWeights[layer] : 0.0f; }
        // Clamped to 0..1. False for no such layer or a weight that is not a number. A layer at 0 still runs (its
        // clock and transitions go on) but shows nothing, and AnimatedModelSystem sends none of its events.
        bool SetLayerWeight(size_t layer, float weight);
    private:
        struct Clock { float time = 0.0f; double progress = 0.0; };
        Clock EntryClock(uint32_t state, float offset, float speed) const;
        // A state whose place a parameter gives (timeParameter): that place now, 0..1; -1 for any other state.
        double DrivenPlace(uint32_t state) const;
        void StepClock(uint32_t state, Clock&, double elapsed, float speed) const;
        float ClipDuration(uint32_t state) const;          // the state's own clip (not a blend tree's)
        float TreeLength(uint32_t state) const;            // seconds of one cycle at the current weights
        float MotionLength(uint32_t state, size_t motion) const;
        float ParameterNumber(uint32_t parameter) const;   // a Float or Integer value; 0 otherwise
        float NaturalGroundSpeed(uint32_t state) const;     // a tree's feet at rate 1 and state speed 1 (model units / s)
        float StateGroundSpeed(uint32_t state) const;       // ... at its state speed and cadence (no playback speed)
        void TreeWeights(uint32_t state, std::vector<float>& weights) const;
        bool SampleState(uint32_t state, const Clock&, std::vector<ModelLocalTransform>& local);
        bool Conditions(const AnimatorTransition&) const;
        // Events (step 3): which way a state's clock runs at a playback speed (+1, -1; 0 = still), and
        // the span of the state's clip as its cursor moves on `travel` cycles (StepClock's progress).
        int Direction(uint32_t state, float speed) const;
        void NoteSpan(uint32_t state, ClipEventCursor& cursor, double travel, float speed);
        bool ExitReady(const AnimatorTransition&, uint32_t state, const Clock&, double previous, bool firstUpdate) const;
        void Begin(const AnimatorTransition&, float speed);
        AnimatorValue* Find(std::string_view, AnimatorParameterType);
        // The state machine's part of an update: clocks, transitions and the events' spans (advance comes back
        // false if the time or speed is not usable).
        void Step(double elapsed, float speed, bool& advance);
        // Layers (step 6): runs each layer on the parameters and puts what it shows on `local`.
        void ApplyLayers(double elapsed, float speed, bool advance, std::vector<ModelLocalTransform>& local);
        // As a layer: its pose (an additive layer: what it does since its clips' first frames) and how much of it
        // shows (0 = nothing: an empty state; between 0 and 1 while fading to or from one).
        bool SampleLayer(std::vector<ModelLocalTransform>& out, float& amount);
        bool SampleFor(uint32_t state, const Clock&, std::vector<ModelLocalTransform>& out);   // SampleState; a delta if additive
        const AnimatorController* m_definition = nullptr;
        const ModelResource* m_model = nullptr;
        std::vector<AnimatorValue> m_parameters;
        std::vector<uint32_t> m_clips; // per state, resolved against m_model
        std::vector<std::vector<uint32_t>> m_motionClips; // per state: its blend tree's motions' clips
        std::vector<float> m_weights;                     // scratch for SampleState
        std::vector<ModelLocalTransform> m_motionLocal;   // scratch for SampleState
        uint32_t m_current = InvalidModelIndex, m_next = InvalidModelIndex;
        Clock m_clock, m_nextClock;
        double m_fadeTime = 0.0;
        float m_fadeDuration = 0.0f;
        bool m_firstUpdate = true, m_frozen = false;
        float m_groundScale = 0.0f, m_lastSpeed = 1.0f, m_cadenceCap = 0.0f, m_strideAllowance = 1.0f;
        std::vector<ModelLocalTransform> m_source, m_target, m_lastLocal;
        // Events: one cursor per playing state (m_current's, m_next's), and the last update's spans.
        ClipEventCursor m_cursor, m_nextCursor;
        std::vector<ClipEventSpan> m_spans;
        // Layers (step 6). Each layer is a whole state machine of its own, run here on a copy of the parameters.
        std::vector<AnimatorInstance> m_layers;
        std::vector<float> m_layerWeights;
        std::vector<std::vector<uint8_t>> m_layerMasks;   // per layer, per node: 1 = it moves that node (empty: all)
        std::vector<ModelLocalTransform> m_layerPose;      // scratch for ApplyLayers
        // Per parameter: a "reset when the state changes" trigger this machine resets when it changes state.
        // Empty = all of them (a controller without layers). With layers, a trigger only layers test belongs to
        // them; the base layer has the rest.
        std::vector<uint8_t> m_resetOwned;
        // As a layer:
        bool m_additive = false;
        float m_lastAmount = 0.0f;                         // how much of m_lastLocal showed
        float m_frozenAmount = 0.0f;                       // ... when a crossfade froze it as its source
        std::vector<ModelLocalTransform> m_reference;      // scratch: a state's first frame
        std::vector<std::vector<ModelLocalTransform>> m_references;   // an additive layer's clip states' first frames
    };
#ifdef _MSC_VER
#pragma warning(pop)
#endif
}
