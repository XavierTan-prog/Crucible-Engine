/*************************************************************************
* \file:         RenderExtractSystem.cpp
* \author:       Chewn Thing Kwan
* \par:          Email: kwan.c@digipen.edu
* \date          30 September 2026
* \version       1.2
* \brief
*                See RenderExtractSystem.h for what this system does and
*                why it exists.
*
* \history
*    -v1.0       initial implementation
*    -v1.1       a switched-off AnimatedModel draws the rest pose
*    -v1.2       the effect clock: an age and a seed for every MeshRenderer
*                entity (BeginEffect, SendEffect)
*    -v1.3       FadeThisFrame, SendFade (Hugo)
*
**************************************************************************/

#include <algorithm>
#include "RenderExtractSystem.h"

// IECSSystems.h only forward-declares World (it's a heavy header most systems don't need in
// full); CreateQuery<>() below needs the complete type.
#include "ECS/World.h"

// The concrete type behind RunAfter<HierarchyTransformSystem>() must be complete here (a
// forward declaration is not enough - see IECSSystems.h's note on RunAfter/RunBefore), hence
// this include living in the .cpp rather than the header.
#include "ECS/HierarchyTransformSystem.h"
#include "ECS/Systems/ECSSystemManager.h"   // IsSimulationActive, for the effect clock
#include "Animation/AnimatedModelSystem.h"
#include "Resources/ResourceManager.h"
#include "Graphics/EffectPreview.h"
#include "Diagnostics/Logger.h"

namespace Crucible {

    namespace { bool g_previewSun = false; }

    void RenderExtractSystem::SetPreviewSun(bool enabled) { g_previewSun = enabled; }

    void RenderExtractSystem::ReleaseDraws(ProxyRecord& record) {
        if (record.proxy.IsValid()) m_renderer.DestroyRenderProxy(record.proxy);
        for (const auto& part : record.parts) m_renderer.DestroyRenderProxy(part.proxy);
        record.proxy = {}; record.parts.clear(); record.model.reset();
        record.restPose = {}; record.modelAsset = 0;
        record.restPoseValid = false;
        record.effectSent = false;   // whatever proxies come next have to be given the effect age and seed again
        record.fadeSent   = 0.0f;    // and start out solid
    }

    void RenderExtractSystem::BeginEffect(ProxyRecord& record, Entity entity, double now) {
        record.effectStart = now;
        // The seed: a number between 0 and 1 that differs from one object to the next, and from
        // one entity to the next one that reuses its slot - a hash of the entity's index, its
        // generation and the frame.
        std::uint32_t hash = entity.index * 0x9E3779B9u
                           ^ (entity.generation + 0x7F4A7C15u) * 0x85EBCA6Bu
                           ^ static_cast<std::uint32_t>(m_frame) * 0xC2B2AE35u;
        hash ^= hash >> 16; hash *= 0x7FEB352Du;
        hash ^= hash >> 15; hash *= 0x846CA68Bu;
        hash ^= hash >> 16;
        record.effectSeed = static_cast<float>(hash >> 8) * (1.0f / 16777216.0f);
        record.effectSent = false;
        record.fade       = 0.0f;   // a new entity in the slot: the last one's fade is not its own
    }

    bool RenderExtractSystem::FadeThisFrame(Entity entity, float fade) {
        if (entity.index >= m_records.size()) { return false; }
        ProxyRecord& record = m_records[entity.index];
        if (record.seenFrame == 0 || record.generation != entity.generation) { return false; }
        const std::uint64_t next = m_frame + 1;   // scripts run before this frame's Update, which counts it
        record.fade      = record.fadeFrame == next ? std::max(record.fade, fade) : fade;
        record.fadeFrame = next;
        return true;
    }

    bool RenderExtractSystem::IsDrawnNear(Entity entity, const glm::vec3& a, const glm::vec3& b, float distance) const {
        if (entity.index >= m_records.size()) { return false; }
        const ProxyRecord& record = m_records[entity.index];
        if (record.seenFrame == 0 || record.generation != entity.generation) { return false; }
        if (record.proxy.IsValid() && m_renderer.IsRenderProxyNear(record.proxy, a, b, distance)) { return true; }
        for (const auto& part : record.parts) {
            if (m_renderer.IsRenderProxyNear(part.proxy, a, b, distance)) { return true; }
        }
        return false;
    }

    void RenderExtractSystem::SendFade(ProxyRecord& record) {
        if (record.fade == record.fadeSent) { return; }
        if (!record.proxy.IsValid() && record.parts.empty()) { return; }   // nothing to give it to yet
        if (record.proxy.IsValid()) { m_renderer.SetRenderProxyFade(record.proxy, record.fade); }
        for (const auto& part : record.parts) { m_renderer.SetRenderProxyFade(part.proxy, record.fade); }
        record.fadeSent = record.fade;
    }

    void RenderExtractSystem::SendEffect(ProxyRecord& record) {
        if (record.effectSent) { return; }
        if (!record.proxy.IsValid() && record.parts.empty()) { return; }   // nothing to give it to yet (a model still loading)
        if (record.proxy.IsValid()) { m_renderer.SetRenderProxyEffect(record.proxy, record.effectStart, record.effectSeed); }
        for (const auto& part : record.parts) { m_renderer.SetRenderProxyEffect(part.proxy, record.effectStart, record.effectSeed); }
        record.effectSent = true;
    }

    void RenderExtractSystem::Shutdown() noexcept {
        for (auto& record : m_records) ReleaseDraws(record);
        m_records.clear(); m_activeRecords.clear();
    }

    void RenderExtractSystem::ExtractModel(Entity entity, const WorldTransform& transform,
                                           const MeshRenderer& renderer, const AnimatedModel* animation,
                                           ProxyRecord& record) {
        // Compared by pointer as well as id: the same asset gets a new RenderedModel when its file
        // is hot reloaded, or when a model that was not compiled yet finally loads.
        const auto current = m_resources ? m_resources->GetRenderedModel(renderer.modelAsset) : nullptr;
        if (record.modelAsset != renderer.modelAsset || record.modelRoot != renderer.modelRoot || record.model != current) {
            ReleaseDraws(record);
            record.modelAsset = renderer.modelAsset;
            record.modelRoot = renderer.modelRoot;
            record.model = current;
            if (record.model) {
                const auto& model = *record.model->definition;
                record.restPoseValid = EvaluateModelPose(model, InvalidModelIndex, 0, record.restPose);
                if (!record.restPoseValid)
                    CRU_WARN("[Render] Model {} has an unrepresentable default pose; static model drawing is disabled", renderer.modelAsset);
                std::vector<uint32_t> pending = model.sceneRoots;
                if (renderer.modelRoot != InvalidModelIndex) {
                    pending.clear();
                    if (renderer.modelRoot < model.nodes.size()) pending.push_back(renderer.modelRoot);
                }
                while (!pending.empty()) {
                    const uint32_t index = pending.back(); pending.pop_back();
                    const auto& node = model.nodes[index];
                    pending.insert(pending.end(), node.children.begin(), node.children.end());
                    if (node.mesh == InvalidModelIndex) continue;
                    for (uint32_t primitive = 0; primitive < model.meshes[node.mesh].primitives.size(); ++primitive)
                        record.parts.push_back({index, primitive, m_renderer.CreateRenderProxy(EntityToUserData(entity))});
                }
            }
        }
        if (!record.model) return;
        // Editor scene visibility: every part of the model follows the entity's SceneHidden tag.
        const bool sceneHidden = record.hiddenFrame == m_frame;
        for (const auto& part : record.parts) m_renderer.SetRenderProxySceneHidden(part.proxy, sceneHidden);
        const auto& pose = animation ? animation->pose : record.restPose;
        glm::mat4 rootInverse;
        // A pose evaluated before a hot reload has the old model's node count.
        const bool poseFits = pose.global.size() == record.model->definition->nodes.size()
            && pose.palettes.size() == record.model->definition->nodes.size();
        const bool validPose = poseFits
            && (animation ? animation->poseValid && animation->evaluatedAsset == renderer.modelAsset : record.restPoseValid)
            && ModelRootInverse(pose, renderer.modelRoot, rootInverse);
        if (!validPose) {
            for (const auto& part : record.parts) m_renderer.SetRenderProxy(part.proxy, {}, {}, glm::mat4(1), false);
            return;
        }
        const auto& model = *record.model->definition;
        MaterialHandle global = renderer.materialAsset && m_resources
            ? m_resources->GetMaterial(renderer.materialAsset) : renderer.material;
        const auto params = record.paramsFrame == m_frame ? record.params : glm::vec4(1,0,0,0);
        for (const auto& part : record.parts) {
            const auto& node = model.nodes[part.node];
            const auto& primitive = model.meshes[node.mesh].primitives[part.primitive];
            MaterialHandle material = global;
            if (m_resources && primitive.material < renderer.materialOverrides.size() && renderer.materialOverrides[primitive.material]) {
                const auto slot = m_resources->GetMaterial(renderer.materialOverrides[primitive.material]);
                if (slot.IsValid()) material = slot;
            }
            if (!material.IsValid() && primitive.material < record.model->materials.size()) material = record.model->materials[primitive.material];
            if (!material.IsValid()) material = m_renderer.GetDefaultMaterial();
            const auto& palette = pose.palettes[part.node];
            const auto bounds = EvaluateModelPrimitiveBounds(record.model->bounds[node.mesh][part.primitive], palette);
            const bool skinned = primitive.hasSkinning && node.skin != InvalidModelIndex;
            const bool visible = renderer.visible && transform.valid && validPose && bounds.IsValid() && (!skinned || !palette.empty());
            m_renderer.SetRenderProxy(part.proxy, record.model->meshes[node.mesh][part.primitive], material,
                transform.matrix * rootInverse * pose.global[part.node], visible, params);
            m_renderer.SetRenderProxyAnimation(part.proxy, palette, bounds.min, bounds.max);
        }
    }

    void RenderExtractSystem::Describe(SystemDesc& desc) const {

        desc.Uses<ExtractQuery>()                    // reads WorldTransform + MeshRenderer
            .Uses<LightQuery>()                      // reads WorldTransform + Light
            .Uses<SkyboxQuery>()                     // reads Skybox
            .Uses<CameraQuery>()                     // reads WorldTransform + CameraComponent
            .Uses<ParamsQuery>()                     // reads MeshRenderer + MaterialParams
            .Uses<WaterQuery>()                      // reads WorldTransform + Water
            .Uses<HiddenQuery>()                     // reads SceneHidden
            .Uses<Query<const AnimatedModel>>()
            .RunAfter<AnimatedModelSystem>()
            .RunAfter<HierarchyTransformSystem>()    // WorldTransform must already be this frame's
            .Affinity(SystemAffinity::MainThread);   // touches the Renderer; not thread-safe today

    }   // RenderExtractSystem::Describe()

    void RenderExtractSystem::Update(World& world, [[maybe_unused]] SystemContext& ctx) {

        // Built once, against this World, then reused every frame (same pattern as
        // HierarchyTransformSystem's own NodeQuery / m_nodes).
        if (!m_query) { m_query.emplace(world.CreateQuery<const WorldTransform, const MeshRenderer>()); }

        // Meshes are PERSISTENT render proxies, not per-frame Submit()s: the Renderer keeps them in
        // its SpatialIndex for per-view culling and editor picking. Every frame each entity's proxy
        // is refreshed (SetRenderProxy is a no-op when nothing changed), and proxies whose entity
        // wasn't seen this frame are destroyed.
        ++m_frame;

        // Optional per-object material parameters: noted first, per entity slot, so the main loop
        // below stays one query over every MeshRenderer whether or not it has a MaterialParams.
        if (!m_paramsQuery) { m_paramsQuery.emplace(world.CreateQuery<const MeshRenderer, const MaterialParams>()); }
        m_paramsQuery->ForEach([this](Entity entity, const MeshRenderer&, const MaterialParams& materialParams) {
            if (entity.index >= m_records.size()) { m_records.resize(static_cast<size_t>(entity.index) + 1); }
            ProxyRecord& record = m_records[entity.index];
            record.params      = glm::vec4(materialParams.emissiveScale, materialParams.custom.x, materialParams.custom.y, materialParams.custom.z);
            record.paramsFrame = m_frame;
        });

        // Hidden in the editor's Scene view (SceneHidden tag): noted the same way. The proxy is only
        // flagged - MeshRenderer::visible is untouched, so the Game view still draws the entity.
        // Every tagged entity, not only those with a MeshRenderer: a Water without one (drawn on
        // the built-in Plane) is hidden the same way.
        if (!m_hiddenQuery) { m_hiddenQuery.emplace(world.CreateQuery<const SceneHidden>()); }
        m_hiddenQuery->ForEach([this](Entity entity, const SceneHidden&) {
            if (entity.index >= m_records.size()) { m_records.resize(static_cast<size_t>(entity.index) + 1); }
            m_records[entity.index].hiddenFrame = m_frame;
        });

        // Water surfaces: gathered first, so the MeshRenderer loop below knows which entities'
        // meshes are water rather than ordinary objects.
        if (!m_waterQuery) { m_waterQuery.emplace(world.CreateQuery<const WorldTransform, const Water>()); }
        m_waterItems.clear();
        m_waterQuery->ForEach([this](Entity entity, const WorldTransform& worldTransform, const Water& water) {
            if (!worldTransform.valid) { return; }
            if (entity.index >= m_records.size()) { m_records.resize(static_cast<size_t>(entity.index) + 1); }
            ProxyRecord& record = m_records[entity.index];
            record.waterFrame = m_frame;
            record.waterMesh  = MeshHandle{};

            WaterItem item;
            item.entityIndex             = entity.index;
            item.sceneHidden             = record.hiddenFrame == m_frame;
            item.model                   = worldTransform.matrix;
            item.settings.shallowColour  = water.shallowColour;
            item.settings.deepColour     = water.deepColour;
            item.settings.deepDepth      = water.deepDepth;
            item.settings.clarity        = water.clarity;
            item.settings.refraction     = water.refraction;
            item.settings.foamColour     = water.foamColour;
            item.settings.foamWidth      = water.foamWidth;
            item.settings.foamBreakup    = water.foamBreakup;
            item.settings.rippleSize     = water.rippleSize;
            item.settings.rippleSpeed    = water.rippleSpeed;
            item.settings.rippleStrength = water.rippleStrength;
            item.settings.rippleLines    = water.rippleFoam ? water.rippleLines : 0.0f;   // 0: the shader skips the strokes
            item.settings.rippleLineColour = water.rippleLineColour;
            item.settings.glints           = water.glints;
            item.settings.glintColour      = water.glintColour;
            item.settings.reflection       = water.reflection;
            item.settings.reflectionColour = water.reflectionColour;
            m_waterItems.push_back(item);
        });

        // The effect clock (see RenderExtractSystem.h) counts Playing time only: it is held still
        // while the simulation is not running (Edit, Pause), and every object's age with it.
        const bool running = !m_systems || m_systems->IsSimulationActive();
        m_renderer.SetEffectClockRunning(running);
        // `now` is the clock's time when this frame is drawn: while it runs, the Renderer adds
        // this frame's delta when it updates, after every system has run. An entity first seen
        // this frame is drawn at age 0.
        const double now = m_renderer.GetEffectTime() + (running ? std::max(world.DeltaTime(), 0.0f) : 0.0f);

        m_query->ForEach([this, &world, now, running](Entity entity, const WorldTransform& worldTransform, const MeshRenderer& meshRenderer) {
            if (entity.index >= m_records.size()) { m_records.resize(static_cast<size_t>(entity.index) + 1); }
            ProxyRecord& record = m_records[entity.index];
            if (record.seenFrame == 0) {
                record.generation = entity.generation;
                m_activeRecords.push_back(entity.index);
                BeginEffect(record, entity, now);   // its effect age starts here
            } else if (record.generation != entity.generation) {
                // The slot was reused by a new entity before the sweep noticed the old one died:
                // replace the proxy (the index is already in m_activeRecords).
                ReleaseDraws(record);
                record.generation = entity.generation;
                BeginEffect(record, entity, now);   // a new entity: a new age and seed
            }
            record.seenFrame = m_frame;
            // Not asked for this frame: solid again. In Pause no script can ask, so it is held.
            if (running && record.fadeFrame != m_frame) { record.fade = 0.0f; }

            // A Water on the same entity: this mesh is the water's surface, not an ordinary object
            // (whether or not the MeshRenderer is set visible). The proxy stays, hidden, so it is
            // not pickable in the Scene view either.
            if (record.waterFrame == m_frame) {
                record.waterMesh = (m_resources && meshRenderer.meshAsset != 0) ? m_resources->GetMesh(meshRenderer.meshAsset) : meshRenderer.mesh;
                ReleaseDraws(record);
                return;
            }

            // The Editor's Effect Preview (EffectPreview.h): this entity's meshes are drawn at the age
            // the panel says, so that an effect can be watched outside Play. (Sent again every frame
            // it is previewed; afterwards the age stays where it was left, as any age does in Edit mode.)
            const EffectPreview::Item* preview = EffectPreview::Find(entity);
            if (preview && preview->setsAge) {
                record.effectStart = now - static_cast<double>(std::max(preview->age, 0.0f));
                record.effectSent  = false;
            }
            const bool previewHidden = preview && preview->hidden;

            if (meshRenderer.modelAsset != 0) {
                // A switched-off AnimatedModel isn't evaluated: draw the rest pose, as if it weren't there.
                const AnimatedModel* animation = world.IsComponentActive<AnimatedModel>(entity) ? world.Read<AnimatedModel>(entity) : nullptr;
                ExtractModel(entity, worldTransform, meshRenderer, animation, record);
                SendEffect(record);   // to the model's parts, new ones included
                SendFade(record);
                return;
            }
            if (record.modelAsset != 0) ReleaseDraws(record);
            if (!record.proxy.IsValid()) record.proxy = m_renderer.CreateRenderProxy(EntityToUserData(entity));
            SendEffect(record);
            SendFade(record);
            m_renderer.SetRenderProxySceneHidden(record.proxy, record.hiddenFrame == m_frame);   // editor scene visibility

            // Hidden, or not yet computed this frame (e.g. spawned during PreRender - see
            // WorldTransform's own doc comment): keep the proxy, but out of culling and picking.
            if (!meshRenderer.visible || !worldTransform.valid || previewHidden) {
                m_renderer.SetRenderProxy(record.proxy, {}, {}, worldTransform.matrix, false);
                return;
            }

            // Asset ids win over handles when set (see MeshRenderer): one cached hash lookup
            // each, loading the asset on first use. This is what makes scene-loaded entities -
            // which carry ids but no handles - draw without any extra resolve step.
            MeshHandle     mesh     = meshRenderer.mesh;
            MaterialHandle material = meshRenderer.material;
            if (m_resources) {
                if (meshRenderer.meshAsset != 0)     { mesh     = m_resources->GetMesh(meshRenderer.meshAsset); }
                if (meshRenderer.materialAsset != 0) { material = m_resources->GetMaterial(meshRenderer.materialAsset); }
            }

            // Invalid material (never assigned, or its asset failed to load) falls back to the
            // Renderer's default material rather than skipping the draw - an untextured/neutral-
            // grey cube beats an invisible one.
            if (!material.IsValid()) { material = m_renderer.GetDefaultMaterial(); }

            const glm::vec4 params = record.paramsFrame == m_frame ? record.params : glm::vec4(1.0f, 0.0f, 0.0f, 0.0f);
            m_renderer.SetRenderProxy(record.proxy, mesh, material, worldTransform.matrix, mesh.IsValid(), params);

        });

        // Sweep: entities that no longer have a MeshRenderer (or no longer exist).
        for (size_t i = m_activeRecords.size(); i-- > 0;) {
            ProxyRecord& record = m_records[m_activeRecords[i]];
            if (record.seenFrame == m_frame) { continue; }
            ReleaseDraws(record);
            record = ProxyRecord{};
            m_activeRecords[i] = m_activeRecords.back();
            m_activeRecords.pop_back();
        }

        // Water: the entity's own mesh (a MeshRenderer on it, seen above), else the built-in Plane.
        if (!m_waterItems.empty() && !m_planeMesh.IsValid()) {
            for (MeshHandle primitive : m_renderer.GetPrimitiveMeshes()) {
                if (m_renderer.GetMeshName(primitive) == "Plane") { m_planeMesh = primitive; break; }
            }
        }
        for (const WaterItem& item : m_waterItems) {
            const ProxyRecord& record = m_records[item.entityIndex];
            const MeshHandle   mesh   = record.waterMesh.IsValid() ? record.waterMesh : m_planeMesh;
            if (mesh.IsValid()) { m_renderer.SubmitWater(mesh, item.model, item.settings, item.sceneHidden); }
        }

        // Lights: position = the world matrix's translation, direction = its local -Z axis (see
        // the Light component's doc comment). Normalizing the axis (done in SubmitLight) strips
        // any scale the entity or a parent carries.
        if (!m_lightQuery) { m_lightQuery.emplace(world.CreateQuery<const WorldTransform, const Light>()); }

        bool hasDirectional = false;
        m_lightQuery->ForEach([this, &hasDirectional](Entity, const WorldTransform& worldTransform, const Light& light) {

            if (!light.enabled || !worldTransform.valid) { return; }
            hasDirectional = hasDirectional || light.type == LightType::Directional;

            const glm::mat4& m = worldTransform.matrix;
            LightData data;
            data.type         = light.type;
            data.position     = glm::vec3(m[3]);
            data.direction    = -glm::vec3(m[2]);   // local +Z column, negated = forward
            data.colour       = light.colour;
            data.intensity    = light.intensity;
            data.range        = light.range;
            data.innerConeDeg = light.innerConeDeg;
            data.outerConeDeg = light.outerConeDeg;
            data.castShadows  = light.castShadows;
            m_renderer.SubmitLight(data);

        });

        // Prefab Mode's preview light: the same sun an unlit scene gets, so a prefab holding
        // only point or spot lights can still be seen.
        if (g_previewSun && !hasDirectional) {
            LightData sun;
            sun.type        = LightType::Directional;
            sun.direction   = -glm::normalize(glm::vec3(0.2f, 0.8f, 0.5f));
            sun.colour      = glm::vec3(1.0f);
            sun.intensity   = 3.0f;
            sun.castShadows = true;
            m_renderer.SubmitLight(sun);
        }

        // Environment: the scene's Skybox (last one visited wins if there are several). With none,
        // the Renderer simply keeps its defaults for the frame.
        if (!m_skyboxQuery) { m_skyboxQuery.emplace(world.CreateQuery<const Skybox>()); }

        m_skyboxQuery->ForEach([this](Entity, const Skybox& skybox) {

            EnvironmentSettings env;
            env.skybox           = (m_resources && skybox.skyboxAsset != 0)
                                       ? m_resources->GetCubemap(skybox.skyboxAsset)
                                       : skybox.cubemap;   // Invalid -> the Renderer's built-in sky
            env.drawSkybox       = skybox.visible;
            env.skyboxIntensity  = skybox.intensity;
            env.ambientSky       = skybox.ambientSky;
            env.ambientGround    = skybox.ambientGround;
            env.ambientIntensity = skybox.ambientIntensity;
            env.exposure         = skybox.exposure;
            env.ambientFromSky   = skybox.ambientFromSky;
            env.fogDensity       = skybox.fogDensity;
            env.fogColour        = skybox.fogColour;
            env.fogHeightFalloff = skybox.fogHeightFalloff;
            env.fogBaseHeight    = skybox.fogBaseHeight;
            env.fogStart         = skybox.fogStart;
            env.fogMaxOpacity    = skybox.fogMaxOpacity;
            env.volumetricFog        = skybox.volumetricFog;
            env.volumetricIntensity  = skybox.volumetricIntensity;
            env.volumetricAnisotropy = skybox.volumetricAnisotropy;
            env.volumetricDistance   = skybox.volumetricDistance;
            env.volumetricAmbient    = skybox.volumetricAmbient;
            env.volumetricSkyAmbient = skybox.volumetricSkyAmbient;
            env.contrast            = skybox.contrast;
            env.saturation          = skybox.saturation;
            env.temperature         = skybox.temperature;
            env.colourFilter        = skybox.colourFilter;
            env.vignetteIntensity   = skybox.vignetteIntensity;
            env.vignetteSoftness    = skybox.vignetteSoftness;
            env.filmGrain           = skybox.filmGrain;
            env.chromaticAberration = skybox.chromaticAberration;
            env.toonShading        = skybox.toonShading;
            env.toonThreshold      = skybox.toonThreshold;
            env.toonSoftness       = skybox.toonSoftness;
            env.toonShadeColour    = skybox.toonShadeColour;
            env.toonShadeBrightness = skybox.toonShadeBrightness;
            env.toonLitShading     = skybox.toonLitShading;
            env.toonEdgeColour     = skybox.toonEdgeColour;
            env.toonEdgeWidth      = skybox.toonEdgeWidth;
            env.toonEdgeStrength   = skybox.toonEdgeStrength;
            env.toonAmbientFlatten = skybox.toonAmbientFlatten;
            env.toonHighlight      = skybox.toonHighlight;
            env.toonReflections    = skybox.toonReflections;
            env.toonLines            = skybox.toonLines;
            env.toonLineDarkness     = skybox.toonLineDarkness;
            env.toonLineWidth        = skybox.toonLineWidth;
            env.toonLineCreaseAngle  = skybox.toonLineCreaseAngle;
            env.toonLineCreaseStrength = skybox.toonLineCreaseStrength;
            env.toonLineDepthGap     = skybox.toonLineDepthGap;
            env.toonLineBreakup      = skybox.toonLineBreakup;
            env.toonLineBreakupSize  = skybox.toonLineBreakupSize;
            env.toonLineFadeDistance = skybox.toonLineFadeDistance;
            m_renderer.SetEnvironment(env);

        });

        // Main camera: the enabled CameraComponent with the highest priority (first found on a
        // tie). None -> the Renderer is told so, and the Game view / window draw no scene.
        if (!m_cameraQuery) { m_cameraQuery.emplace(world.CreateQuery<const WorldTransform, const CameraComponent>()); }

        bool   found = false;
        int    bestPriority = 0;
        Camera best;
        m_cameraQuery->ForEach([&](Entity, const WorldTransform& worldTransform, const CameraComponent& cam) {

            if (!cam.enabled || !worldTransform.valid) { return; }
            if (found && cam.priority <= bestPriority) { return; }

            found        = true;
            bestPriority = cam.priority;
            best.SetPose(worldTransform.matrix);
            // Clamp so a half-typed Inspector value can never produce a degenerate projection.
            // The player's FOV offset (options menu) on top of the designer's value.
            best.fovY  = glm::clamp(cam.fovY + m_renderer.GetPostSettings().fovOffset, 1.0f, 179.0f);
            best.nearZ = std::max(cam.nearZ, 0.001f);
            best.farZ  = std::max(cam.farZ, best.nearZ + 0.01f);

        });

        if (found) { m_renderer.SetMainCamera(best); }
        else       { m_renderer.ClearMainCamera(); }

    }   // RenderExtractSystem::Update()

}   // NAMESPACE CRUCIBLE
