#pragma once
#include <optional>
#include "EngineExport.h"
#include "Animation/ModelPose.h"
#include "ECS/Components/Components.h"
#include "ECS/Systems/IECSSystems.h"
#include "ECS/Systems/Query.h"
#include "Systems/PlayState.h"
#include "Scripting/ScriptAnimatorBinding.h"
#include <map>
#include <set>
#include <span>
#include <string>

namespace Crucible {
    class ResourceManager;
    class PlayMode;
    class ECSPhysicsSystem;
    class AnimatedModelSystem final : public IECSSystem, public IScriptAnimatorBinding {
    public:
        AnimatedModelSystem(ResourceManager& resources, PlayMode& playMode, World* world = nullptr)
            : m_resources(resources), m_playMode(playMode), m_world(world) {}
        SystemStage Stage() const override { return SystemStage::PreRender; }
        void Describe(SystemDesc& desc) const override;
        void Update(World& world, SystemContext& ctx) override;
        void Shutdown() noexcept override { m_pending.clear(); m_world = nullptr; }
        bool SetParameter(uint32_t index, uint32_t generation, const ScriptAnimatorCommand& command) override;
        bool Play(uint32_t index, uint32_t generation, const std::string& state, float seconds, float offset) override;
        // For foot planting's ground probes (Play only). Core sets it once physics exists; null = no probes.
        void SetPhysics(const ECSPhysicsSystem* physics) { m_physics = physics; }
        // The Animator panel's Timeline (animation plan step 4): in Edit mode, `entity` shows `clip` of its
        // model at `seconds` instead of its own animation, for the next update only (the panel asks every
        // frame it previews, so closing it lets go). Nothing in the scene changes.
        void PreviewClip(Entity entity, uint32_t clip, float seconds) { m_preview = {entity, clip, seconds, true}; }
    private:
        const ECSPhysicsSystem* m_physics = nullptr;
        struct ClipPreview { Entity entity{}; uint32_t clip = InvalidModelIndex; float seconds = 0.0f; bool asked = false; };
        ClipPreview m_preview;
        // Foot planting, after the pose (animation plan step 7d).
        void PlantFeet(World& world, Entity entity, const MeshRenderer& renderer, AnimatedModel& animation,
                       const ModelResource& model, bool advance, bool playing, SystemContext& ctx);
        // Events on clips (animation plan step 3): runs `tracker` over what its clips did in this update
        // (`spans`; `nothingShown` = no clip is on screen, so open windows end) and sends what fired on the
        // engine bus (AnimationEventMessage, from controller layer `layer`: 0 the base), while Playing. In the
        // Editor it only forgets.
        void SendEvents(Entity entity, const MeshRenderer& renderer, AnimatedModel& animation, const ModelResource* model,
                        std::span<const ClipEventSpan> spans, bool nothingShown, SystemContext& ctx,
                        AnimationEventTracker& tracker, std::int32_t layer = 0);
        // The same for each of the controller's layers above the base (step 6): a layer's clips while its weight
        // is above 0 (and the pose is good); otherwise its open windows end.
        void SendLayerEvents(Entity entity, const MeshRenderer& renderer, AnimatedModel& animation, const ModelResource* model,
                             bool shown, SystemContext& ctx);
        using ModelQuery = Query<const MeshRenderer, AnimatedModel>;
        ResourceManager& m_resources;
        PlayMode& m_playMode;
        uint64_t m_sessionRevision = 0;
        std::optional<ModelQuery> m_query;
        World* m_world = nullptr;
        struct PendingParameters {
            uint64_t model = 0, controller = 0, session = 0;
            std::shared_ptr<const AnimatorController> definition;
            std::vector<ScriptAnimatorCommand> commands;
            std::string playState;           // empty = no Play asked for; the last one wins
            float playSeconds = 0, playOffset = 0;
        };
        std::map<uint64_t, PendingParameters> m_pending;
        // Said once each, so a script that calls every frame does not fill the Console.
        std::set<std::string> m_warned;
        void WarnOnce(const std::string& key, const std::string& text);
        // The pending record of an entity's current model and controller (started afresh when they changed).
        PendingParameters* PendingFor(uint32_t index, uint32_t generation, const AnimatedModel&, const MeshRenderer&,
                                      const std::shared_ptr<const AnimatorController>&);
    };
}
