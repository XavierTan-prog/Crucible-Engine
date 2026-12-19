/*************************************************************************
  \file       TrailSystem.cpp
  \brief
    See TrailSystem.h.
*************************************************************************/
#include "Graphics/TrailSystem.h"

#include <algorithm>
#include <cmath>
#include <span>

#include "ECS/World.h"
#include "ECS/HierarchyTransformSystem.h"
#include "Animation/AnimatedModelSystem.h"
#include "Graphics/RenderSystem.h"
#include "Resources/ResourceManager.h"
#include "Systems/PlayMode.h"

namespace Crucible {

    namespace {

        // Inspector colours are sRGB; vertex colours multiply linear albedo.
        glm::vec3 ToLinear(const glm::vec3& srgb) {
            return glm::pow(glm::clamp(srgb, glm::vec3(0.0f), glm::vec3(1.0f)), glm::vec3(2.2f));
        }

        // A number between 0 and 1 that differs from one entity to the next (and from one use of an
        // entity's slot to the next): the trail's Effect Seed.
        float SeedOf(Entity entity, std::uint64_t frame) {
            std::uint32_t hash = entity.index * 0x9E3779B9u
                               ^ (entity.generation + 0x7F4A7C15u) * 0x85EBCA6Bu
                               ^ static_cast<std::uint32_t>(frame) * 0xC2B2AE35u;
            hash ^= hash >> 16; hash *= 0x7FEB352Du;
            hash ^= hash >> 15; hash *= 0x846CA68Bu;
            hash ^= hash >> 16;
            return static_cast<float>(hash >> 8) * (1.0f / 16777216.0f);
        }

        TrailRibbonSettings SettingsOf(const Trail& trail) {
            TrailRibbonSettings settings;
            settings.lifetime  = trail.lifetime;
            settings.minStep   = trail.minStep;
            settings.smoothing = trail.smoothing;
            settings.uvLength  = trail.uvLength;
            settings.tailWidth = trail.tailWidth;
            settings.colour    = ToLinear(trail.colour);
            return settings;
        }

    }   // anonymous namespace

    void TrailSystem::Describe(SystemDesc& desc) const {

        desc.Uses<TrailQuery>()                         // WorldTransform + Trail of the trail's entity
            .Reads<SceneHidden, WorldTransform>()       // editor scene visibility; a reach's pivot (Trail.SetReach)
            .RunAfter<AnimatedModelSystem>()            // the blade is where this frame's pose puts it
            .RunAfter<HierarchyTransformSystem>()       // WorldTransform must already be this frame's
            .Affinity(SystemAffinity::MainThread);      // touches the Renderer/ResourceManager

    }   // TrailSystem::Describe()

    void TrailSystem::EnsureMaterial() {

        if (m_material.IsValid()) { return; }
        // A glow with nothing to set up: added to what is behind it, seen from both sides, white.
        // The ribbon's own vertex colour tints it and its vertex alpha fades it (the built-in
        // shader uses both). A Material asset on the Trail replaces it.
        MaterialData glow;
        glow.additive    = true;
        glow.doubleSided = true;
        m_material = m_renderer.CreateMaterial(glow);

    }   // TrailSystem::EnsureMaterial()

    void TrailSystem::Release(Record& record) {

        if (!record.mesh.IsValid()) { return; }
        if (record.drawn) { m_renderer.UpdateDynamicMesh(record.mesh, {}, {}); }   // nothing stale is ever drawn
        m_freeMeshes.push_back(record.mesh);
        record.mesh  = {};
        record.drawn = false;

    }   // TrailSystem::Release()

    void TrailSystem::Draw(Record& record) {

        record.ribbon.Build(record.settings, m_ribbonVertices, m_indices);
        if (m_indices.empty()) {
            if (record.drawn) { m_renderer.UpdateDynamicMesh(record.mesh, {}, {}); record.drawn = false; }
            return;
        }
        if (!record.mesh.IsValid()) {
            if (!m_freeMeshes.empty()) { record.mesh = m_freeMeshes.back(); m_freeMeshes.pop_back(); }
            else                       { record.mesh = m_renderer.CreateDynamicMesh("Trail"); }
        }

        m_vertices.clear();
        m_vertices.reserve(m_ribbonVertices.size());
        for (const TrailVertex& v : m_ribbonVertices) {
            m_vertices.push_back(Vertex{ v.position, v.normal, v.uv, v.colour, glm::vec4(v.tangent, 1.0f) });
        }
        m_renderer.UpdateDynamicMesh(record.mesh, m_vertices, m_indices);
        record.drawn = true;

        // The Trail's Material asset when it has one that loads; otherwise the built-in glow.
        MaterialHandle material = m_material;
        if (record.materialAsset != 0 && m_resources) {
            if (const MaterialHandle own = m_resources->GetMaterial(record.materialAsset); own.IsValid()) { material = own; }
        }
        const glm::mat4 identity(1.0f);   // the vertices are already in world space
        const glm::vec4 noParams(1.0f, 0.0f, 0.0f, 0.0f);
        m_renderer.Submit(record.mesh, material, identity, noParams, record.sceneHidden, glm::vec2(record.age, record.seed));

    }   // TrailSystem::Draw()

    void TrailSystem::Update(World& world, [[maybe_unused]] SystemContext& ctx) {

        if (!m_query) { m_query.emplace(world.CreateQuery<const WorldTransform, const Trail>()); }
        EnsureMaterial();
        ++m_frame;

        // In Pause no time passes for a trail: it neither fades nor lays (the blade is not moving).
        const bool  paused = m_playMode && m_playMode->State() == PlayState::Paused;
        const float dt     = paused ? 0.0f : (std::max)(world.DeltaTime(), 0.0f);

        m_query->ForEach([&](Entity entity, const WorldTransform& worldTransform, const Trail& trail) {
            if (!worldTransform.valid) { return; }

            // Find (or start) this entity's state. A reused slot with a new generation is a
            // different entity: the old one's ribbon goes on fading by itself.
            if (entity.index >= m_records.size()) { m_records.resize(static_cast<size_t>(entity.index) + 1); }
            std::unique_ptr<Record>& slot = m_records[entity.index];
            if (slot && slot->generation != entity.generation) {
                if (!slot->ribbon.Empty()) { m_fading.push_back(std::move(slot)); }
                else                       { Release(*slot); slot.reset(); }
                // (its index stays in m_active: the slot is in use again below)
            } else if (!slot) {
                m_active.push_back(entity.index);
            }
            if (!slot) {
                slot = std::make_unique<Record>();
                slot->generation = entity.generation;
                slot->seed       = SeedOf(entity, m_frame);
                slot->clearSeen  = trail.clearCount;
            }
            Record& record = *slot;
            record.seenFrame = m_frame;
            record.age      += dt;

            record.settings      = SettingsOf(trail);
            record.materialAsset = trail.materialAsset;
            // Hidden in the editor's Scene view (the SceneHidden tag on the entity): still laid and
            // submitted, so the Game view draws it; only Scene-role views leave it out.
            record.sceneHidden   = world.HasComponent<SceneHidden>(entity);
            record.base = glm::vec3(worldTransform.matrix * glm::vec4(trail.base, 1.0f));
            record.tip  = glm::vec3(worldTransform.matrix * glm::vec4(trail.tip, 1.0f));
            // A script asked for the tip to show an attack's real reach (C# Trail.SetReach): pushed
            // out to the edge of the hit area round the pivot, from where the pivot is this frame.
            if (trail.reachAhead > 0.0f) {
                const Entity pivot{ trail.reachPivotIndex, trail.reachPivotGeneration };
                const WorldTransform* pivotTransform = world.IsAlive(pivot) ? world.Read<WorldTransform>(pivot) : nullptr;
                if (pivotTransform && pivotTransform->valid) {
                    // No direction given: the way the pivot itself faces now (its -Z, as Transform.Forward).
                    glm::vec3 forward = trail.reachForward;
                    if (glm::dot(forward, forward) < 1e-8f) { forward = -glm::vec3(pivotTransform->matrix[2]); }
                    record.tip = TrailReachTip(record.tip, glm::vec3(pivotTransform->matrix[3]), forward, trail.reachAhead, trail.reachSide);
                }
            }

            // A script asked for the ribbon to be forgotten (C# Trail.Clear): at once, no fading.
            if (trail.clearCount != record.clearSeen) {
                record.clearSeen = trail.clearCount;
                record.ribbon.Clear();
            }
            record.ribbon.Update(record.base, record.tip, trail.emitting, dt, record.settings);
            Draw(record);
        });

        // Trails whose entity is gone (destroyed, switched off, or lost its component): what is
        // laid goes on fading in m_fading; a trail with nothing laid is simply forgotten.
        for (size_t i = m_active.size(); i-- > 0;) {
            std::unique_ptr<Record>& slot = m_records[m_active[i]];
            if (slot && slot->seenFrame == m_frame) { continue; }
            if (slot) {
                if (!slot->ribbon.Empty()) { m_fading.push_back(std::move(slot)); }
                else                       { Release(*slot); }
                slot.reset();
            }
            m_active[i] = m_active.back();
            m_active.pop_back();
        }

        // The ribbons left behind: fade where they are, and go when nothing is left.
        for (size_t i = m_fading.size(); i-- > 0;) {
            Record& record = *m_fading[i];
            record.age += dt;
            record.ribbon.Update(record.base, record.tip, false, dt, record.settings);   // not emitting: the head is let go where it was
            Draw(record);
            if (record.ribbon.Empty()) {
                Release(record);
                m_fading[i] = std::move(m_fading.back());
                m_fading.pop_back();
            }
        }

    }   // TrailSystem::Update()

}   // NAMESPACE CRUCIBLE
