#include "Animation/AnimatedModelSystem.h"
#include "Animation/AnimationEventMessage.h"
#include "ECS/World.h"
#include "Resources/ResourceManager.h"
#include "Systems/PlayMode.h"
#include "Diagnostics/Logger.h"
#include "ECS/ECSPhysicsSystem.h"
#include <algorithm>
#include <cmath>

namespace Crucible {
    void AnimatedModelSystem::WarnOnce(const std::string& key, const std::string& text) {
        if (m_warned.size() < 4096 && m_warned.insert(key).second) CRU_WARN("{}", text);
    }

    AnimatedModelSystem::PendingParameters* AnimatedModelSystem::PendingFor(uint32_t index, uint32_t generation,
        const AnimatedModel& animation, const MeshRenderer& renderer, const std::shared_ptr<const AnimatorController>& definition) {
        auto& pending = m_pending[(uint64_t(generation) << 32) | index];
        if (pending.model != renderer.modelAsset || pending.controller != animation.controllerAsset ||
            pending.session != m_playMode.SessionRevision() || pending.definition != definition)
            pending = {renderer.modelAsset, animation.controllerAsset, m_playMode.SessionRevision(), definition, {}, {}, 0, 0};
        return &pending;
    }

    bool AnimatedModelSystem::SetParameter(uint32_t index, uint32_t generation, const ScriptAnimatorCommand& command) {
        if (!m_world || !m_playMode.InSession() || command.name.empty() || command.name.size() > 1024 ||
            command.operation < ScriptAnimatorOperation::Bool || command.operation > ScriptAnimatorOperation::ResetTrigger || !std::isfinite(command.number)) return false;
        const Entity entity{index, generation};
        if (!m_world->IsAlive(entity)) return false;
        const auto* animation = m_world->Read<AnimatedModel>(entity);
        const auto* renderer = m_world->Read<MeshRenderer>(entity);
        if (!animation || !renderer || !animation->controllerAsset || !renderer->modelAsset) return false;
        const auto definition = m_resources.GetAnimatorController(animation->controllerAsset);
        if (!definition) return false;
        const auto type = command.operation == ScriptAnimatorOperation::Bool ? AnimatorParameterType::Bool :
            command.operation == ScriptAnimatorOperation::Float ? AnimatorParameterType::Float :
            command.operation == ScriptAnimatorOperation::Integer ? AnimatorParameterType::Integer : AnimatorParameterType::Trigger;
        if (std::none_of(definition->parameters.begin(), definition->parameters.end(), [&](const auto& parameter) {
                return parameter.name == command.name && parameter.type == type;
            })) {
            // Once per controller and name: a typo, or a call meant for another part's controller.
            static const char* typeNames[] = {"Float", "Integer", "Bool", "Trigger"};
            const auto other = std::find_if(definition->parameters.begin(), definition->parameters.end(),
                                            [&](const auto& parameter) { return parameter.name == command.name; });
            WarnOnce("p:" + std::to_string(animation->controllerAsset) + ":" + std::to_string(int(type)) + ":" + command.name,
                     "[Animation] Controller '" + m_resources.GetName(animation->controllerAsset) + "' has no " +
                     typeNames[int(type)] + " parameter '" + command.name + "'" +
                     (other != definition->parameters.end() ? std::string(" (it is a ") + typeNames[int(other->type)] + ")" : std::string()) +
                     "; the call was ignored. Said once per controller and parameter.");
            return false;
        }
        auto& pending = *PendingFor(index, generation, *animation, *renderer, definition);
        // Last write wins per parameter, including SetTrigger/ResetTrigger.
        const auto existing = std::find_if(pending.commands.begin(), pending.commands.end(), [&](const auto& value) { return value.name == command.name; });
        if (existing != pending.commands.end()) *existing = command;
        else {
            if (pending.commands.size() >= 4096) return false;
            pending.commands.push_back(command);
        }
        return true;
    }
    bool AnimatedModelSystem::Play(uint32_t index, uint32_t generation, const std::string& state, float seconds, float offset) {
        if (!m_world || !m_playMode.InSession() || state.empty() || state.size() > 1024 || !std::isfinite(seconds) || seconds < 0 ||
            seconds > 3600 || !std::isfinite(offset) || offset < 0 || offset > 1) return false;
        const Entity entity{index, generation};
        if (!m_world->IsAlive(entity)) return false;
        const auto* animation = m_world->Read<AnimatedModel>(entity);
        const auto* renderer = m_world->Read<MeshRenderer>(entity);
        if (!animation || !renderer || !animation->controllerAsset || !renderer->modelAsset) return false;
        const auto definition = m_resources.GetAnimatorController(animation->controllerAsset);
        if (!definition) return false;
        if (std::none_of(definition->states.begin(), definition->states.end(), [&](const auto& s) { return s.name == state; })) {
            WarnOnce("s:" + std::to_string(animation->controllerAsset) + ":" + state,
                     "[Animation] Controller '" + m_resources.GetName(animation->controllerAsset) + "' has no state '" + state +
                     "'; Play / CrossFade was ignored. Said once per controller and state.");
            return false;
        }
        auto& pending = *PendingFor(index, generation, *animation, *renderer, definition);
        pending.playState = state; pending.playSeconds = seconds; pending.playOffset = offset;
        return true;
    }

    namespace {
        // Foot planting's ground probe: a ray down through the foot, the actor itself ignored.
        struct GroundProbe { const ECSPhysicsSystem* physics = nullptr; Entity ignore{}; };
        bool ProbeGround(void* user, const glm::vec3& from, const glm::vec3& to, glm::vec3& hit) {
            const auto* probe = static_cast<const GroundProbe*>(user);
            const glm::vec3 along = to - from;
            const float length = glm::length(along);
            if (!probe || !probe->physics || !(length > 1e-5f)) return false;
            EntityHit found; EntityFilter filter; filter.ignore = probe->ignore;
            if (!probe->physics->Raycast(from, along / length, found, length, filter)) return false;
            hit = found.point;
            return true;
        }
        // "Upper/Lower, Upper/Lower" -> pairs of joint nodes (a node without a mesh wins a shared name).
        uint32_t FindJoint(const ModelResource& model, const std::string& name) {
            uint32_t any = InvalidModelIndex;
            for (uint32_t i = 0; i < model.nodes.size(); ++i) {
                if (model.nodes[i].name != name) continue;
                if (model.nodes[i].mesh == InvalidModelIndex) return i;
                if (any == InvalidModelIndex) any = i;
            }
            return any;
        }
        std::string Trim(const std::string& text) {
            const auto first = text.find_first_not_of(" \t\r\n");
            if (first == std::string::npos) return {};
            return text.substr(first, text.find_last_not_of(" \t\r\n") - first + 1);
        }
        bool ParseLegs(const ModelResource& model, const std::string& text, std::vector<std::pair<uint32_t, uint32_t>>& legs, std::string& error) {
            legs.clear();
            size_t start = 0;
            while (start <= text.size()) {
                const size_t end = std::min(text.find_first_of(",;", start), text.size());
                const std::string leg = Trim(text.substr(start, end - start));
                start = end + 1;
                if (leg.empty()) { if (end >= text.size()) break; continue; }
                const size_t slash = leg.find('/');
                if (slash == std::string::npos) { error = "'" + leg + "' is not Upper/Lower"; return false; }
                const std::string upper = Trim(leg.substr(0, slash)), lower = Trim(leg.substr(slash + 1));
                const uint32_t u = FindJoint(model, upper), l = FindJoint(model, lower);
                if (u == InvalidModelIndex || l == InvalidModelIndex)
                    { error = "the model has no bone '" + (u == InvalidModelIndex ? upper : lower) + "'"; return false; }
                legs.emplace_back(u, l);
                if (end >= text.size()) break;
            }
            if (legs.empty()) { error = "no legs named"; return false; }
            return true;
        }
    }

    void AnimatedModelSystem::PlantFeet(World& world, Entity entity, const MeshRenderer& renderer, AnimatedModel& animation,
                                        const ModelResource& model, bool advance, bool playing, SystemContext& ctx) {
        // The legs are found whenever they are named (Animator.FootPosition reads them); the feet are held only
        // with footPlanting on.
        if (Trim(animation.footLegs).empty()) {
            if (!animation.footSetup.empty()) { animation.footPlanter = FootPlanter{}; animation.footSetup.clear(); }
            animation.footHasLastPosition = false;
            return;
        }
        if (!animation.poseValid) return;
        const std::string key = std::to_string(renderer.modelAsset) + "|" + std::to_string(reinterpret_cast<std::uintptr_t>(&model)) + "|" +
                                animation.footLegs + "|" + animation.footPelvis + (animation.footPlanting ? "|on" : "|off");
        if (key != animation.footSetup) {   // first time, or the model, the bones or the switch changed
            animation.footSetup = key; animation.footFailed = false; animation.footHasLastPosition = false;
            std::vector<std::pair<uint32_t, uint32_t>> legs; std::string error;
            const uint32_t pelvis = Trim(animation.footPelvis).empty() ? InvalidModelIndex : FindJoint(model, Trim(animation.footPelvis));
            if (!Trim(animation.footPelvis).empty() && pelvis == InvalidModelIndex) error = "the model has no bone '" + Trim(animation.footPelvis) + "'";
            else if (ParseLegs(model, animation.footLegs, legs, error)) animation.footPlanter.Setup(model, legs, pelvis, &error);
            // A model with none of the named bones (the player's ball legs, after a swap) is simply not planted.
            bool anyBone = false;
            for (size_t at = 0; at < animation.footLegs.size() && !anyBone;) {
                const size_t end = std::min(animation.footLegs.find_first_of(",;/", at), animation.footLegs.size());
                const std::string bone = Trim(animation.footLegs.substr(at, end - at));
                anyBone = !bone.empty() && FindJoint(model, bone) != InvalidModelIndex;
                at = end + 1;
            }
            if (!error.empty() && !anyBone) { animation.footFailed = true; error.clear(); }
            if (!error.empty()) {
                animation.footFailed = true;
                if (animation.footPlanting)   // named but not planted: quietly no feet (FootPosition says so)
                    WarnOnce("f:" + key, "[Animation] Foot planting on model '" + m_resources.GetName(renderer.modelAsset) + "': " + error +
                                         "; the feet are left to the animation. Said once per model and setting.");
            }
        }
        if (animation.footFailed || !animation.footPlanter.Ready()) return;
        if (!animation.footPlanting) { animation.footPlanter.Release(); animation.footHasLastPosition = false; return; }
        Math::mat4 entityWorld; glm::mat4 rootInverse;
        if (!world.TryGetWorldMatrix(entity, entityWorld) || !ModelRootInverse(animation.pose, renderer.modelRoot, rootInverse)) return;
        const glm::mat4 modelToWorld = glm::mat4(entityWorld) * rootInverse;
        const float scale = glm::length(glm::vec3(modelToWorld[0]));
        // The body's velocity from how far it moved since the last frame, eased (EaseFootVelocity: physics moves
        // bodies in whole 1/60 s steps); a jump of more than 5 m is a teleport.
        const glm::vec3 position(entityWorld[3]);
        const double dt = advance ? world.DeltaTime() : 0.0;
        glm::vec3 velocity = animation.footHasLastPosition ? glm::vec3(animation.footVelocity) : glm::vec3(0.0f);
        if (!animation.footHasLastPosition) animation.footSinceMove = 0.0f;
        if (animation.footHasLastPosition && dt > 0) {
            const glm::vec3 moved = position - animation.footLastPosition;
            if (glm::length(moved) > 5.0f) { animation.footPlanter.Release(); velocity = glm::vec3(0.0f); animation.footSinceMove = 0.0f; }
            else velocity = EaseFootVelocity(velocity, animation.footSinceMove, moved, dt);
        }
        animation.footLastPosition = position; animation.footVelocity = velocity; animation.footHasLastPosition = true;
        FootPlantingSettings settings;
        settings.plantHeight = animation.footPlantHeight;
        settings.maxStride = std::max(1.0f, animation.footMaxStride);
        settings.maxPelvisDrop = std::max(0.0f, animation.footMaxPelvisDrop);
        settings.settleDepth = std::isfinite(animation.footSettleDepth) ? std::max(0.0f, animation.footSettleDepth) : 0.0f;
        settings.settleSeconds = std::isfinite(animation.footSettleSeconds) ? std::max(0.0f, animation.footSettleSeconds) : 0.0f;
        settings.stepDistance = std::isfinite(animation.footStepDistance) ? std::max(0.0f, animation.footStepDistance) : 0.0f;
        settings.stepHeight = std::isfinite(animation.footStepHeight) ? std::clamp(animation.footStepHeight, 0.0f, 1.0f) : 0.0f;
        settings.stepSeconds = std::isfinite(animation.footStepSeconds) ? std::clamp(animation.footStepSeconds, 0.0f, 5.0f) : 0.0f;
        GroundProbe probe;
        const bool probing = animation.footGroundProbe && m_physics && playing;
        if (probing) {   // ignore the actor the legs belong to (its top entity; a mech's character body comes with it)
            probe.physics = m_physics; probe.ignore = entity;
            for (int depth = 0; depth < 64; ++depth) {
                const auto* node = world.Read<HierarchyNode>(probe.ignore);
                if (!node || !world.IsAlive(node->parent)) break;
                probe.ignore = node->parent;
            }
        }
        const float footSpeed = animation.controller.Initialized() ? animation.controller.GroundSpeed() : 0.0f;
        if (!animation.footPlanter.Update(model, animation.pose, modelToWorld, velocity, footSpeed, scale, dt, settings,
                                          probing ? &ProbeGround : nullptr, &probe)) {
            animation.poseValid = false; animation.pose = ModelPose{};
            return;
        }
        // A step of its own (turning on the spot) is a footfall the clip does not have: it sends the clips' own
        // Footstep, with the foot's label as its text, so sounds and dust follow it too (Play only, as clip events).
        if (playing)
            for (const auto& leg : animation.footPlanter.Legs()) {
                if (!leg.stepped) continue;
                AnimationEventMessage message;
                message.source = entity;
                message.kind = AnimationEventKind::Moment;
                message.name = "Footstep";
                message.text = leg.label;
                ctx.events.EmitEngine(std::move(message));
            }
    }

    void AnimatedModelSystem::SendEvents(Entity entity, const MeshRenderer& renderer, AnimatedModel& animation, const ModelResource* model,
                                         std::span<const ClipEventSpan> spans, bool nothingShown, SystemContext& ctx,
                                         AnimationEventTracker& tracker, std::int32_t layer) {
        const PlayState state = m_playMode.State();
        if (state == PlayState::Edit) { tracker.Clear(); return; }                  // a game thing: none in the Editor
        if (state != PlayState::Playing) return;                                    // paused: nothing moves, nothing fires
        const auto table = model ? m_resources.GetModelEventTable(renderer.modelAsset) : nullptr;
        if (!table && tracker.OpenWindows() == 0) return;                           // most models: no events at all
        auto& fired = animation.eventsFired;
        fired.clear();
        if (nothingShown) tracker.Track(table, nullptr, fired);
        else for (const auto& span : spans) tracker.Track(table, &span, fired);
        for (auto& e : fired) {
            AnimationEventMessage message;
            message.source = entity;
            message.kind = e.kind;
            message.name = std::move(e.event.name);
            message.clip = std::move(e.clipName);
            message.state = std::move(e.stateName);
            message.time = e.event.time;
            message.duration = e.event.duration;
            message.number = e.event.number;
            message.text = std::move(e.event.text);
            message.asset = e.event.asset;
            message.layer = layer;
            ctx.events.EmitEngine(std::move(message));
        }
        fired.clear();
    }

    void AnimatedModelSystem::SendLayerEvents(Entity entity, const MeshRenderer& renderer, AnimatedModel& animation,
                                              const ModelResource* model, bool shown, SystemContext& ctx) {
        auto& trackers = animation.layerEventTrackers;
        const size_t layers = animation.controller.Initialized() ? animation.controller.LayerCount() : 0;
        // Layers gone (another controller, or none): their windows end first.
        for (size_t l = layers; l < trackers.size(); ++l)
            SendEvents(entity, renderer, animation, model, {}, true, ctx, trackers[l], static_cast<std::int32_t>(l + 1));
        trackers.resize(layers);
        for (size_t l = 0; l < layers; ++l) {
            const AnimatorInstance* layer = animation.controller.Layer(l);
            const bool on = shown && layer && animation.controller.LayerWeight(l) > 0.0f;
            SendEvents(entity, renderer, animation, model, on ? std::span<const ClipEventSpan>(layer->EventSpans()) : std::span<const ClipEventSpan>(),
                       !on, ctx, trackers[l], static_cast<std::int32_t>(l + 1));
        }
    }

    void AnimatedModelSystem::Describe(SystemDesc& desc) const {
        // World::TryGetWorldMatrix (foot planting, aimed bones, stride scale) reads the hierarchy.
        desc.Uses<ModelQuery>()
            .Reads<Transform, HierarchyNode, SocketAttachment>()
            .Affinity(SystemAffinity::MainThread);
    }

    void AnimatedModelSystem::Update(World& world, SystemContext& ctx) {
        if (!m_query) m_query.emplace(world.CreateQuery<const MeshRenderer, AnimatedModel>());
        const PlayState state = m_playMode.State();
        const bool restart = m_sessionRevision != m_playMode.SessionRevision();
        const bool stopped = restart && state == PlayState::Edit;
        m_sessionRevision = m_playMode.SessionRevision();
        const ClipPreview preview = m_preview;   // the Timeline's (step 4): this update only
        m_preview.asked = false;
        m_query->ForEach([&](Entity entity, const MeshRenderer& renderer, AnimatedModel& animation) {
            const auto model = renderer.modelAsset ? m_resources.GetModel(renderer.modelAsset) : nullptr;
            const bool firstTime = !animation.initialized;
            // Same id, new definition: its file was hot reloaded, and the controller still points at the old one.
            const bool changedAsset = !animation.initialized || animation.evaluatedAsset != renderer.modelAsset
                || animation.evaluatedModel != model;
            const bool changedClip = animation.evaluatedClip != animation.clip;
            const bool changedController = animation.evaluatedController != animation.controllerAsset;
            if (changedAsset || changedController || restart) animation.playing = animation.playOnStart;
            // Layer weights scripts asked for (step 6) belong to a controller and a play session.
            if (stopped || (changedController && !firstTime)) animation.layerWeights.clear();
            animation.initialized = true;
            animation.evaluatedAsset = renderer.modelAsset;
            animation.evaluatedModel = model;
            animation.evaluatedClip = animation.clip;
            animation.evaluatedController = animation.controllerAsset;
            if (changedAsset || changedController || restart) {
                animation.controller = AnimatorInstance{};
                animation.controllerDefinition.reset();
                animation.controllerFailed = false;
                animation.worldBoneRotations.clear();   // node numbers belong to the old model / session
                animation.footPlanter.Release(); animation.footHasLastPosition = false;   // so do planted feet
                if (restart) {   // windows of the last session: no Ended into this one
                    animation.eventTracker.Clear();
                    for (auto& tracker : animation.layerEventTrackers) tracker.Clear();
                }
            }
            // The pose hook: bones a script turned are put in place after the animation, before
            // sockets and drawing read the pose (animation plan step 7a).
            const auto turnBones = [&](const ModelResource& posed) {
                if (animation.worldBoneRotations.empty() || !animation.poseValid) return;
                Math::mat4 entityWorld; glm::mat4 rootInverse;
                if (!world.TryGetWorldMatrix(entity, entityWorld) ||
                    !ModelRootInverse(animation.pose, renderer.modelRoot, rootInverse)) return;
                if (!ApplyWorldBoneRotations(posed, animation.pose, glm::mat4(entityWorld) * rootInverse, animation.worldBoneRotations)) {
                    animation.poseValid = false; animation.pose = ModelPose{};
                }
            };
            if (!model) {
                animation.time = 0.0f; animation.playing = false; animation.poseValid = false;
                animation.pose = ModelPose{};
                animation.controller = AnimatorInstance{};
                animation.controllerDefinition.reset();
                animation.poseFailed = false;
                animation.worldBoneRotations.clear();
                SendEvents(entity, renderer, animation, nullptr, {}, true, ctx, animation.eventTracker);   // nothing shown: open windows end
                SendLayerEvents(entity, renderer, animation, nullptr, false, ctx);
                return;
            }
            // The Animator panel's Timeline scrubbing a clip on this entity (Edit mode): that clip at that time,
            // instead of the entity's own animation, which waits where it is.
            if (preview.asked && state == PlayState::Edit && entity == preview.entity && preview.clip < model->animations.size()) {
                const float length = model->animations[preview.clip].duration;
                animation.poseValid = EvaluateModelPose(*model, preview.clip, std::clamp(std::isfinite(preview.seconds) ? preview.seconds : 0.0f, 0.0f, length),
                                                        animation.pose);
                if (!animation.poseValid) animation.pose = ModelPose{};
                animation.poseFailed = !animation.poseValid;
                return;
            }
            const bool advance = animation.playing && !stopped &&
                (state == PlayState::Playing || (state == PlayState::Edit && animation.previewInEditor));
            if (animation.controllerAsset) {
                const auto definition = m_resources.GetAnimatorController(animation.controllerAsset);
                if (definition != animation.controllerDefinition) {
                    animation.controller = AnimatorInstance{};
                    animation.controllerDefinition = definition;
                    animation.controllerFailed = false;
                }
                if (definition && !animation.controller.Initialized() && !animation.controllerFailed) {
                    std::string error;
                    std::vector<std::string> warnings;
                    animation.controllerFailed = !animation.controller.Reset(*definition, *model, &error, animation.speed, &warnings);
                    if (animation.controllerFailed)
                        CRU_WARN("[Animation] Controller {} is incompatible with model {}: {}", animation.controllerAsset, renderer.modelAsset, error);
                    // Clip binding notes, once per controller and model (every golem shares them).
                    for (const auto& warning : warnings)
                        WarnOnce("c:" + std::to_string(animation.controllerAsset) + ":" + std::to_string(renderer.modelAsset) + ":" + warning,
                                 "[Animation] Controller '" + m_resources.GetName(animation.controllerAsset) + "' on model '" +
                                 m_resources.GetName(renderer.modelAsset) + "': " + warning);
                }
                const auto pending = m_pending.find((uint64_t(entity.generation) << 32) | entity.index);
                if (pending != m_pending.end() && animation.controller.Initialized() && m_playMode.InSession()) {
                    const auto& values = pending->second;
                    if (values.model == renderer.modelAsset && values.controller == animation.controllerAsset &&
                        values.session == m_playMode.SessionRevision() && values.definition == definition) {
                        // A state asked for by name first, so parameters set in the same frame apply to it.
                        if (!values.playState.empty()) {
                            const auto state = animation.controller.FindState(values.playState);
                            if (state != InvalidModelIndex)
                                animation.controller.CrossFade(state, values.playSeconds, values.playOffset, animation.speed);
                        }
                        for (const auto& command : values.commands) switch (command.operation) {
                        case ScriptAnimatorOperation::Bool: animation.controller.SetBool(command.name, command.integer != 0); break;
                        case ScriptAnimatorOperation::Float: animation.controller.SetFloat(command.name, command.number); break;
                        case ScriptAnimatorOperation::Integer: animation.controller.SetInteger(command.name, command.integer); break;
                        case ScriptAnimatorOperation::Trigger: animation.controller.SetTrigger(command.name); break;
                        case ScriptAnimatorOperation::ResetTrigger: animation.controller.ResetTrigger(command.name); break;
                        }
                    }
                }
                // Stride matching (step 7c): world units per model unit along the ground.
                Math::mat4 placed;
                animation.controller.SetGroundScale(world.TryGetWorldMatrix(entity, placed) ? glm::length(glm::vec3(placed[0])) : 0.0f);
                animation.controller.SetCadenceCap(animation.strideMaxCadence);
                animation.controller.SetStrideAllowance(animation.footPlanting ? animation.strideBeforeCadence : 1.0f);
                // Layer weights from scripts (step 6), before the update that uses them.
                for (size_t l = 0; l < animation.layerWeights.size() && l < animation.controller.LayerCount(); ++l)
                    if (!std::isnan(animation.layerWeights[l])) animation.controller.SetLayerWeight(l, animation.layerWeights[l]);
                animation.poseValid = definition && !animation.controllerFailed &&
                    animation.controller.Update(world.DeltaTime(), animation.speed, advance, animation.pose);
                // Events on clips (step 3): what the controller's clips passed in this update (each layer's too).
                if (animation.poseValid) SendEvents(entity, renderer, animation, model.get(), animation.controller.EventSpans(), false, ctx,
                                                    animation.eventTracker);
                else SendEvents(entity, renderer, animation, model.get(), {}, true, ctx, animation.eventTracker);
                SendLayerEvents(entity, renderer, animation, model.get(), animation.poseValid, ctx);
                PlantFeet(world, entity, renderer, animation, *model, advance, state == PlayState::Playing, ctx);
                turnBones(*model);
                animation.time = animation.controller.Time();
                if (!animation.poseValid) animation.pose = ModelPose{};
                if (definition && !animation.controllerFailed && !animation.poseValid && !animation.poseFailed)
                    CRU_WARN("[Animation] Controller {} produced an invalid pose", animation.controllerAsset);
                animation.poseFailed = !animation.poseValid;
                return;
            }
            const bool validClip = animation.clip < model->animations.size();
            const float duration = validClip ? model->animations[animation.clip].duration : 0.0f;
            if (changedAsset || changedClip || changedController || restart) {
                animation.time = !stopped && animation.playing && animation.speed < 0.0f ? duration : 0.0f;
                // Events: a new playing of the clip, from where its clock is, counted the way it plays.
                const int way = animation.speed < 0.0f ? -1 : 1;
                const double at = duration > 0 ? double(animation.time) / duration : 0.0;
                animation.eventCursor.Start(way < 0 ? 1.0 - at : at, way);
            }
            ClipEventSpan span;
            bool moved = false;
            if (advance && validClip) {
                const float before = animation.time;
                const auto step = StepModelPlayback(animation.time, world.DeltaTime(), animation.speed, duration, animation.loop);
                animation.time = step.time;
                if (step.finished) animation.playing = false;
                // Events: how far the clip moved, in cycles (a loop: all of it; otherwise up to its end).
                const double travel = !(duration > 0) ? 0.0 : animation.loop ? world.DeltaTime() * std::abs(double(animation.speed)) / duration
                                                                        : std::abs(double(animation.time) - double(before)) / duration;
                const int way = animation.speed > 0.0f ? 1 : animation.speed < 0.0f ? -1 : 0;
                span.from = animation.eventCursor.Move(travel, way, animation.loop);
                span.to = animation.eventCursor.position;
                span.serial = animation.eventCursor.serial; span.clip = animation.clip; span.duration = duration;
                span.loop = animation.loop; span.reverse = animation.eventCursor.direction < 0; span.fresh = animation.eventCursor.fresh;
                animation.eventCursor.fresh = false; animation.eventCursor.pending = false;
                moved = true;
            }
            animation.poseValid = EvaluateModelPose(*model, validClip ? animation.clip : InvalidModelIndex,
                                                    animation.time, animation.pose);
            SendEvents(entity, renderer, animation, model.get(), moved ? std::span<const ClipEventSpan>(&span, 1) : std::span<const ClipEventSpan>(),
                       !validClip || !animation.poseValid, ctx, animation.eventTracker);
            SendLayerEvents(entity, renderer, animation, model.get(), false, ctx);   // no controller: no layers (their windows end)
            PlantFeet(world, entity, renderer, animation, *model, advance, state == PlayState::Playing, ctx);
            turnBones(*model);
            if (!animation.poseValid && !animation.poseFailed)
                CRU_WARN("[Animation] Model {} produced non-finite transforms; skipping its pose", renderer.modelAsset);
            animation.poseFailed = !animation.poseValid;
        });
        m_pending.clear(); // drops requests for removed owners and replaced models/controllers too
    }
}
