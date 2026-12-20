#pragma once
#include "EngineExport.h"
#include "Resources/ModelResource.h"
#include <string>
#include <utility>
#include <vector>

namespace Crucible {
    // Per-instance state. The shared ModelResource is never modified by evaluation.
    struct ModelPose {
        std::vector<ModelLocalTransform> local;
        std::vector<glm::mat4> global;
        // One palette per mesh NODE / skin binding, in that skin's joint order.
        std::vector<std::vector<glm::mat4>> palettes;
    };

    struct ModelPlaybackStep {
        float time = 0.0f; // relative to the clip's first key
        bool finished = false;
    };

    // Pure clock calculation; callers own Play/Pause/Stop and gate paused updates.
    // Nonnegative elapsed seconds, signed speed. Invalid elapsed time/speed
    // freezes the clock; invalid time resets to zero. Nonpositive/non-finite
    // duration finishes immediately, even when looping is selected.
    ENGINE_API ModelPlaybackStep StepModelPlayback(float time, double deltaSeconds,
        float speed, float duration, bool loop);
    // Compatibility helper for callers that already have a signed time delta.
    ENGINE_API float AdvanceModelTime(float time, float delta, float duration, bool loop);

    // All evaluation APIs require a validated engine ModelResource (GetModel).
    // Time is relative to the clip's start. Sampling clamps to the clip/key range;
    // looping belongs to the clock. InvalidModelIndex selects authored defaults.
    // Other invalid clip indices return false and leave local at those defaults.
    ENGINE_API bool SampleModelLocalPose(const ModelResource& model, uint32_t clip,
        float time, std::vector<ModelLocalTransform>& local);

    // Consumes pose.local. Future blending can edit local TRS before this step.
    // Rigid nodes and joints use the same hierarchy; palettes are mesh-local.
    // A singular/unrepresentable binding has an empty palette; other bindings
    // survive. Invalid local/global matrices return false and clear evaluated
    // arrays, so callers must skip that pose. No NaN/Inf matrices are exposed.
    ENGINE_API bool BuildModelPose(const ModelResource& model, ModelPose& pose);
    ENGINE_API bool EvaluateModelPose(const ModelResource& model, uint32_t clip,
        float time, ModelPose& pose);

    // InvalidModelIndex selects the complete model in its authored coordinates.
    // A selected subtree is rebased to its root; palettes remain mesh-local.
    ENGINE_API bool IsModelNodeInSubtree(const ModelResource& model, uint32_t node, uint32_t root);
    ENGINE_API bool ModelRootInverse(const ModelPose& pose, uint32_t root, glm::mat4& inverse);
    ENGINE_API bool ModelNodeTransform(const ModelResource& model, const ModelPose& pose,
        uint32_t root, uint32_t node, glm::mat4& transform);

    // ---- The pose hook (animation plan step 7a, 19 Dec 2026) ----
    // A bone turned by code after the animation: its WORLD rotation, which replaces the one the
    // clip gave it (its position, scale and children follow as usual).
    struct WorldBoneRotation {
        uint32_t node = InvalidModelIndex;
        glm::quat rotation{1.0f, 0.0f, 0.0f, 0.0f};
    };
    // modelToWorld: the entity's world matrix x the model root's inverse (ModelRootInverse), as the
    // renderer places the model. Applies each rotation parent-first (each bone's local rotation
    // becomes inverse(parent's rotation) x the requested one, both in model space), then rebuilds
    // the pose. Bones with an authored matrix, unknown nodes and non-finite rotations are skipped.
    // Assumes no shear and no mirroring in the chain (uniform scale is fine). An empty list
    // changes nothing. False only if the rebuilt pose is invalid (BuildModelPose's contract).
    ENGINE_API bool ApplyWorldBoneRotations(const ModelResource& model, ModelPose& pose, const glm::mat4& modelToWorld,
        const std::vector<WorldBoneRotation>& rotations);
    // Where a node of an evaluated pose is in the world, and its world rotation.
    ENGINE_API bool ModelNodeWorld(const ModelPose& pose, const glm::mat4& modelToWorld, uint32_t node,
        glm::vec3& position, glm::quat& rotation);

    // ---- Legs: two-bone IK and foot planting (animation plan step 7d, 19 Dec 2026) ----
    // Turns `upper` and its child `lower` so the point `tip` (in lower's own frame) reaches `target`
    // (model space), keeping the plane the leg bends in. `bendAxis` (model space) is used when the leg
    // is straight and has no plane of its own; zero = any. A target out of reach is reached as far as
    // the leg allows, straight towards it. weight 0..1 blends from the animated pose. Rebuilds the
    // pose. Bones with an authored matrix are left alone. False only if the pose became invalid.
    ENGINE_API bool SolveTwoBoneIK(const ModelResource& model, ModelPose& pose, uint32_t upper, uint32_t lower,
        const glm::vec3& tip, const glm::vec3& target, float weight = 1.0f, const glm::vec3& bendAxis = glm::vec3(0.0f));
    // Moves a node by `offset` in model space (e.g. the pelvis down), then rebuilds the pose.
    ENGINE_API bool OffsetModelNode(const ModelResource& model, ModelPose& pose, uint32_t node, const glm::vec3& offset);

    struct FootPlantingSettings {
        float plantHeight = 0.15f;    // model units above the model's ground (y = 0) below which an animated foot is down
        float plantSeconds = 0.04f;   // a foot that comes down is held where it touched at once; its height eases onto the plant's over this
        float releaseSeconds = 0.12f; // a foot that lifts (or lets go) blends back to the animation over this
        float maxReach = 0.98f;       // x the leg's length a planted foot may pull to before it lets go and steps
        float maxStride = 1.3f;       // the stride may lengthen up to this many times the clip's (see FootPlanter)
        float maxSlide = 1.6f;        // past this many times maxStride too fast for the legs: planting stops (a dash, a leap)
        float maxPelvisDrop = 0.0f;   // model units the pelvis may sink so planted feet stay in reach (0 = never)
        float pelvisSeconds = 0.15f;  // how quickly it sinks and comes back
        float probeUp = 1.0f, probeDown = 1.5f; // model units above / below the foot to look for the ground
        // ---- Weight (animation plan step 7e, 21 Dec 2026) ----
        // A low foot is on the ground (its stance) only while it also moves slower than stillSpeed x the
        // body's speed + stillFloor leg lengths a second (over the ground, lifting included), so a foot still reaching forward
        // near the ground (a run's last frames before contact) is not planted early, and one lifting away
        // is let go at once.
        float stillSpeed = 0.3f;
        float stillFloor = 0.15f;
        float settleDepth = 0.0f;     // model units the pelvis dips at a footfall and springs back (0 = never)
        float settleSeconds = 0.1f;   // ... from the footfall to the lowest point (the way back takes about twice that)
        float stepDistance = 0.0f;    // x the leg's length: a planted foot this far from where the pose wants it steps
                                      // there (turning in place, a shove); 0 = never: it lets go past its reach, as before
        float stepHeight = 0.12f;     // x the leg's length: how high such a step lifts the foot
        float stepSeconds = 0.25f;    // how long such a step takes
    };
    struct FootPlantingLeg {
        uint32_t upper = InvalidModelIndex, lower = InvalidModelIndex;
        glm::vec3 tip{0.0f};          // the foot, in lower's frame (found from its meshes)
        glm::vec3 bendAxis{0.0f};     // model space, from the rest pose
        float length = 0.0f;          // hip to foot, model units, rest pose
        glm::vec3 rest{0.0f};         // the foot in the rest pose, model space
        std::string label;            // where the foot is on the body: "L" or "R" (the model faces +Z, its left is +X),
                                      // "FL", "FR", "BL", "BR" with more than two legs (front = +Z), as the clips' Footstep events
        uint32_t neighbours = 0;      // bit j: leg j is on the same side or end, so the two never step at once
        // Runtime
        bool planted = false;
        float weight = 0.0f;          // how much the IK holds the foot (0 = the animation)
        glm::vec3 plant{0.0f};        // world, while planted
        glm::vec3 lastTarget{0.0f};   // world, where the foot was put last
        float wait = 0.0f;            // seconds before a foot that let go (too far) may plant again
        bool stepping = false;        // on its way to a new plant (a step of its own, not the clip's)
        float stepTime = 0.0f;
        glm::vec3 stepFrom{0.0f};     // world, where the step left from
        bool still = false;           // low and still on the ground: the clip's stance (as of the last frame that moved)
        bool hasLast = false;
        glm::vec3 lastScaled{0.0f};   // model space, where the animation (and the stride) put the foot last frame
        float release = 0.0f;         // 1 -> 0 while a foot that let go blends back to the animation, moving with the body
        glm::vec3 releaseOffset{0.0f};// model space: how far from the animation's place it was when it let go
        glm::vec3 correction{0.0f};   // model space: how far from the animation's place it was put last frame
        bool landed = false;          // came down in the last update: planted, or a step landed
        bool stepped = false;         // ... at the end of a step of its own (a turn in place, a shove)
    };
    // Called as probe(from, to, hit): the first ground hit on the segment, in the world; false = none.
    using FootGroundProbe = bool (*)(void* user, const glm::vec3& from, const glm::vec3& to, glm::vec3& hit);
    // The body's velocity for foot planting, from how far it `moved` in a frame of `dt` seconds. Physics moves
    // bodies in whole 1/60 s steps, so at other frame rates a frame moves them none, one or two steps and one
    // frame's own speed jumps between 0 and twice the real one: a move is measured over the time since the last
    // one (`sinceMove`, kept by the caller, 0 to start) and eased into `eased` over about 0.06 s; no move for
    // 0.05 s eases it toward standing.
    ENGINE_API glm::vec3 EaseFootVelocity(const glm::vec3& eased, float& sinceMove, const glm::vec3& moved, double dt);

    // Holds feet on the ground while the animation has them down, so they do not slide, and lengthens
    // the stride when the body moves faster than the clip's feet. Each frame, after the pose:
    //   - stride: s = the body's ground speed / the animation's feet speed, at most maxStride (eased over
    //     about 0.08 s, so a crossfade that changes the feet's speed fast does not jerk the feet); each foot's
    //     animated offset from under its hip, along the travel, is scaled by s (a longer step);
    //   - a foot that comes down (below plantHeight, and still on the ground: see stillSpeed) is planted
    //     where that puts it (on the ground found by the probe, if any) and held there in the world while
    //     it stays down;
    //   - a planted foot lets go when it lifts or moves on in the animation, or when holding it would
    //     stretch the leg past maxReach; it then blends back to the animation, moving with the body;
    //   - with stepDistance, a planted foot that is that far from where the pose wants it (the body turned
    //     on the spot while the clip's feet stood) steps there instead: it lifts on an arc and lands as a new
    //     plant; the foot furthest out first, never two neighbours at once (a biped one foot at a time, four
    //     legs in diagonal pairs); once no foot has stepped for 0.3 s, one still 0.4 x that far out steps home
    //     too (the tidying step after a turn);
    //   - planting stops while the body moves much faster than the legs can stride (s > maxStride x
    //     maxSlide: a dash, a leap, a teleport) or the feet do not move (footSpeed 0 while moving);
    //   - the pelvis sinks (up to maxPelvisDrop) when a planted foot would be out of reach, and with
    //     settleDepth it dips at every footfall and springs back (the swinging feet keep their height).
    class ENGINE_API FootPlanter {
    public:
        // The legs as (upper, lower) node pairs; pelvis may be InvalidModelIndex. False if a leg is not
        // an upper bone with its lower bone as a child, or has no length.
        bool Setup(const ModelResource& model, const std::vector<std::pair<uint32_t, uint32_t>>& legs, uint32_t pelvis,
                   std::string* error = nullptr);
        // modelToWorld as the renderer places the model; bodyVelocity in world units / s; footSpeed: the
        // animator's GroundSpeed() (model units / s); groundScale: world units per model unit.
        bool Update(const ModelResource& model, ModelPose& pose, const glm::mat4& modelToWorld, const glm::vec3& bodyVelocity,
                    float footSpeed, float groundScale, double deltaSeconds, const FootPlantingSettings& settings,
                    FootGroundProbe probe = nullptr, void* user = nullptr);
        void Release();                       // let every foot go at once (a teleport, a respawn)
        bool Ready() const { return !m_legs.empty(); }
        const std::vector<FootPlantingLeg>& Legs() const { return m_legs; }
        float Stride() const { return m_stride; }
        float PelvisDrop() const { return m_pelvisDrop; }
        float Settle() const { return m_settle; }   // the footfall dip now (model units, down)
        // The leg with this label (FootPlantingLeg::label), or -1.
        int FindLeg(const std::string& label) const;
        // Where a leg's foot is in a pose (as drawn, after planting), in the world. False if there is no such leg.
        bool FootWorld(const ModelPose& pose, const glm::mat4& modelToWorld, size_t leg, glm::vec3& position) const;
    private:
        std::vector<FootPlantingLeg> m_legs;
        uint32_t m_pelvis = InvalidModelIndex;
        float m_stride = 1.0f, m_pelvisDrop = 0.0f;
        float m_settle = 0.0f, m_settleRate = 0.0f;   // the footfall spring: dip (model units, down) and its rate
        float m_sinceFootfall = 1.0f;                  // seconds since the last kick (feet landing together kick once)
        float m_sinceStep = 1.0f;                      // seconds since a step of its own was last on its way
        bool m_strideSet = false;                      // m_stride has a value to ease from (not the first update)
    };
}
