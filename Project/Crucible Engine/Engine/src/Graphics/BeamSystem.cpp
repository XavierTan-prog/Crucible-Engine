/*************************************************************************
  \file       BeamSystem.cpp
  \brief
    See BeamSystem.h.
*************************************************************************/
#include "Graphics/BeamSystem.h"

#include <algorithm>
#include <cmath>
#include <mutex>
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
        // entity's slot to the next): the beam's Effect Seed.
        float SeedOf(Entity entity, std::uint64_t frame) {
            std::uint32_t hash = entity.index * 0x9E3779B9u
                               ^ (entity.generation + 0x7F4A7C15u) * 0x85EBCA6Bu
                               ^ static_cast<std::uint32_t>(frame) * 0xC2B2AE35u;
            hash ^= hash >> 16; hash *= 0x7FEB352Du;
            hash ^= hash >> 15; hash *= 0x846CA68Bu;
            hash ^= hash >> 16;
            return static_cast<float>(hash >> 8) * (1.0f / 16777216.0f);
        }

        BeamStripSettings SettingsOf(const Beam& beam) {
            BeamStripSettings settings;
            settings.width    = beam.width;
            settings.endWidth = beam.endWidth;
            settings.segments = beam.segments;
            settings.uvLength = beam.uvLength;
            settings.colour   = ToLinear(beam.colour);
            return settings;
        }

        bool Same(const BeamStripSettings& a, const BeamStripSettings& b) {
            return a.width == b.width && a.endWidth == b.endWidth && a.segments == b.segments
                && a.uvLength == b.uvLength && a.colour == b.colour;
        }

        // Shots asked for (BeamSystem::Shoot) and not yet taken by a BeamSystem's Update. Scripts ask
        // during the simulation and the system takes them in PreRender, both on the main thread; the
        // lock is for anything else that may ask.
        std::mutex            g_shotLock;
        std::vector<BeamShot> g_shotsAsked;

    }   // anonymous namespace

    void BeamSystem::Shoot(const BeamShot& shot) {

        const std::scoped_lock lock(g_shotLock);
        if (g_shotsAsked.size() >= kMaxShots) { g_shotsAsked.erase(g_shotsAsked.begin()); }   // never grows without a system to take them
        g_shotsAsked.push_back(shot);

    }   // BeamSystem::Shoot()

    void BeamSystem::UpdateShots(float dt) {

        // The shots asked for since last frame.
        {
            const std::scoped_lock lock(g_shotLock);
            for (const BeamShot& asked : g_shotsAsked) {
                if (m_shots.size() >= kMaxShots) {                      // the oldest makes way
                    if (m_shots.front().mesh.IsValid()) {
                        m_renderer.UpdateDynamicMesh(m_shots.front().mesh, {}, {});
                        m_freeMeshes.push_back(m_shots.front().mesh);
                    }
                    m_shots.erase(m_shots.begin());
                }
                ActiveShot shot;
                shot.shot   = asked;
                shot.colour = ToLinear(asked.colour);
                shot.seed   = SeedOf(Entity{ static_cast<std::uint32_t>(m_shots.size()), 0u }, m_frame);
                m_shots.push_back(shot);
            }
            g_shotsAsked.clear();
        }

        const glm::vec4 noParams(1.0f, 0.0f, 0.0f, 0.0f);
        for (size_t i = 0; i < m_shots.size();) {
            ActiveShot& shot = m_shots[i];
            if (shot.fresh) { shot.fresh = false; }   // its first frame shows it at age 0
            else            { shot.age += dt; }

            BeamStripSettings settings;
            glm::mat4 model(1.0f);
            float     length = 0.0f;
            bool      shown = BeamShotLook(shot.age, shot.shot.seconds, shot.shot.width, shot.shot.endWidth, shot.colour, shot.shot.brightness, settings)
                           && BeamPlacement(shot.shot.from, shot.shot.to, model, length);
            if (shown) {
                BuildBeamStrip(length, settings, m_stripVertices, m_indices);
                shown = !m_indices.empty();
            }
            if (!shown) {
                // Gone (or it never had a length): its mesh is emptied and kept for the next beam.
                if (shot.mesh.IsValid()) {
                    m_renderer.UpdateDynamicMesh(shot.mesh, {}, {});
                    m_freeMeshes.push_back(shot.mesh);
                }
                m_shots.erase(m_shots.begin() + static_cast<std::ptrdiff_t>(i));
                continue;
            }
            if (!shot.mesh.IsValid()) {
                if (!m_freeMeshes.empty()) { shot.mesh = m_freeMeshes.back(); m_freeMeshes.pop_back(); }
                else                       { shot.mesh = m_renderer.CreateDynamicMesh("Beam shot"); }
            }
            m_vertices.clear();
            m_vertices.reserve(m_stripVertices.size());
            for (const BeamVertex& v : m_stripVertices) {
                m_vertices.push_back(Vertex{ v.position, v.normal, v.uv, v.colour, glm::vec4(v.tangent, 1.0f) });
            }
            m_renderer.UpdateDynamicMesh(shot.mesh, m_vertices, m_indices);
            m_renderer.SubmitFacingCamera(shot.mesh, m_material, model, noParams, false, glm::vec2(shot.age, shot.seed));
            ++i;
        }

    }   // BeamSystem::UpdateShots()

    void BeamSystem::Describe(SystemDesc& desc) const {

        desc.Uses<BeamQuery>()                          // WorldTransform + Beam of the beam's entity
            .Reads<SceneHidden, WorldTransform>()       // editor scene visibility; a beam's target entity (Beam.SetTarget)
            .RunAfter<AnimatedModelSystem>()            // a muzzle is where this frame's pose puts it
            .RunAfter<HierarchyTransformSystem>()       // WorldTransform must already be this frame's
            .Affinity(SystemAffinity::MainThread);      // touches the Renderer/ResourceManager

    }   // BeamSystem::Describe()

    void BeamSystem::EnsureMaterial() {

        if (m_material.IsValid()) { return; }
        // A glow with nothing to set up: added to what is behind it, white, tinted by the strip's
        // own vertex colour. A Material asset on the Beam replaces it.
        MaterialData glow;
        glow.additive    = true;
        glow.doubleSided = true;
        m_material = m_renderer.CreateMaterial(glow);

    }   // BeamSystem::EnsureMaterial()

    void BeamSystem::Hide(Record& record) {

        if (record.drawn) { m_renderer.UpdateDynamicMesh(record.mesh, {}, {}); }   // nothing stale is ever drawn
        record.drawn       = false;
        record.builtLength = -1.0f;                                               // built again when it is next shown

    }   // BeamSystem::Hide()

    void BeamSystem::Release(Record& record) {

        if (!record.mesh.IsValid()) { return; }
        Hide(record);
        m_freeMeshes.push_back(record.mesh);
        record.mesh = {};

    }   // BeamSystem::Release()

    void BeamSystem::Update(World& world, [[maybe_unused]] SystemContext& ctx) {

        if (!m_query) { m_query.emplace(world.CreateQuery<const WorldTransform, const Beam>()); }
        EnsureMaterial();
        ++m_frame;

        // In Pause no time passes for a beam: its Effect Age stays where it is.
        const bool  paused = m_playMode && m_playMode->State() == PlayState::Paused;
        const float dt     = paused ? 0.0f : (std::max)(world.DeltaTime(), 0.0f);

        m_query->ForEach([&](Entity entity, const WorldTransform& worldTransform, const Beam& beam) {
            if (!worldTransform.valid) { return; }

            // Find (or start) this entity's state. A reused slot with a new generation is a
            // different entity: it starts again.
            if (entity.index >= m_records.size()) { m_records.resize(static_cast<size_t>(entity.index) + 1); }
            std::unique_ptr<Record>& slot = m_records[entity.index];
            if (slot && slot->generation != entity.generation) { Release(*slot); slot.reset(); }
            else if (!slot) { m_active.push_back(entity.index); }
            if (!slot) {
                slot = std::make_unique<Record>();
                slot->generation  = entity.generation;
                slot->seed        = SeedOf(entity, m_frame);
                slot->restartSeen = beam.restartCount;
            }
            Record& record = *slot;
            record.seenFrame = m_frame;

            // Effect Age: from 0 each time the beam is switched on, and when a script asks (C# Beam.Restart).
            if (beam.restartCount != record.restartSeen || (beam.on && !record.wasOn)) {
                record.restartSeen = beam.restartCount;
                record.age = 0.0f;
            } else {
                record.age += dt;
            }
            record.wasOn = beam.on;
            if (!beam.on) { Hide(record); return; }

            // The two ends, in the world. The far end is the component's own `end` unless a script
            // has pinned it to a point of the world or to another entity (C# Beam.SetEnd / SetTarget).
            const glm::vec3 start = glm::vec3(worldTransform.matrix * glm::vec4(beam.start, 1.0f));
            glm::vec3       end   = glm::vec3(worldTransform.matrix * glm::vec4(beam.end, 1.0f));
            if (beam.endMode == Beam::kEndWorld) {
                end = beam.worldEnd;
            } else if (beam.endMode == Beam::kEndTarget) {
                const Entity target{ beam.targetIndex, beam.targetGeneration };
                if (target != record.target) { record.target = target; record.targetSeen = false; }   // a new target: the old one's place is not its place
                const WorldTransform* targetTransform = world.IsAlive(target) ? world.Read<WorldTransform>(target) : nullptr;
                if (targetTransform && targetTransform->valid) {
                    record.targetAt   = glm::vec3(targetTransform->matrix * glm::vec4(beam.worldEnd, 1.0f));   // worldEnd = an offset in the target's own space
                    record.targetSeen = true;
                }
                // A target that has gone (an enemy destroyed in the middle of the beam): the beam
                // stays on where the target last was, until the script says otherwise. A target
                // that was never there leaves the beam on its own `end`.
                if (record.targetSeen) { end = record.targetAt; }
            }
            if (beam.endMode != Beam::kEndTarget) { record.targetSeen = false; }

            glm::mat4 model(1.0f);
            float     length = 0.0f;
            if (!BeamPlacement(start, end, model, length)) { Hide(record); return; }

            // The strip is only built again when its shape or colour has changed (a beam that
            // follows a moving target changes length every frame; one that only moves does not).
            const BeamStripSettings settings = SettingsOf(beam);
            if (!record.drawn || length != record.builtLength || !Same(settings, record.builtSettings)) {
                BuildBeamStrip(length, settings, m_stripVertices, m_indices);
                if (m_indices.empty()) { Hide(record); return; }
                if (!record.mesh.IsValid()) {
                    if (!m_freeMeshes.empty()) { record.mesh = m_freeMeshes.back(); m_freeMeshes.pop_back(); }
                    else                       { record.mesh = m_renderer.CreateDynamicMesh("Beam"); }
                }
                m_vertices.clear();
                m_vertices.reserve(m_stripVertices.size());
                for (const BeamVertex& v : m_stripVertices) {
                    m_vertices.push_back(Vertex{ v.position, v.normal, v.uv, v.colour, glm::vec4(v.tangent, 1.0f) });
                }
                m_renderer.UpdateDynamicMesh(record.mesh, m_vertices, m_indices);
                record.drawn         = true;
                record.builtLength   = length;
                record.builtSettings = settings;
            }

            // The Beam's Material asset when it has one that loads; otherwise the built-in glow.
            MaterialHandle material = m_material;
            if (beam.materialAsset != 0 && m_resources) {
                if (const MaterialHandle own = m_resources->GetMaterial(beam.materialAsset); own.IsValid()) { material = own; }
            }
            // Hidden in the editor's Scene view (the SceneHidden tag on the entity): still
            // submitted, so the Game view draws it; only Scene-role views leave it out.
            const bool      sceneHidden = world.HasComponent<SceneHidden>(entity);
            const glm::vec4 noParams(1.0f, 0.0f, 0.0f, 0.0f);
            m_renderer.SubmitFacingCamera(record.mesh, material, model, noParams, sceneHidden, glm::vec2(record.age, record.seed));
        });

        // Shots' streaks: no entity, only two points and a short life (C# Beam.Shoot).
        UpdateShots(dt);

        // Beams whose entity is gone (destroyed, switched off, or lost its component).
        for (size_t i = m_active.size(); i-- > 0;) {
            std::unique_ptr<Record>& slot = m_records[m_active[i]];
            if (slot && slot->seenFrame == m_frame) { continue; }
            if (slot) { Release(*slot); slot.reset(); }
            m_active[i] = m_active.back();
            m_active.pop_back();
        }

    }   // BeamSystem::Update()

}   // NAMESPACE CRUCIBLE
