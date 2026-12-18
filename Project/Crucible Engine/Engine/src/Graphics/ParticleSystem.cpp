/*************************************************************************
* \file:         ParticleSystem.cpp
* \author:       Chewn Thing Kwan
* \par:          Email: kwan.c@digipen.edu
* \date          05 October 2026
* \version       1.3
* \brief
*                See ParticleSystem.h for what this system does and why
*                particles are not entities.
*
* \history
*    -v1.0       initial implementation
*    -v1.2       a finished non-looping run sets ParticleEmitter::playing
*                to false during Play (Tan Chun Kwang Xavier)
*    -v1.3       sub-emitters (ParticleEmitter::subEmitter)
**************************************************************************/

#include "ParticleSystem.h"

#include <algorithm>
#include <cmath>
#include <limits>

#include "ECS/World.h"
#include "ECS/HierarchyTransformSystem.h"
#include "ECS/Systems/ECSSystemManager.h"
#include "Graphics/RenderSystem.h"
#include "Graphics/EffectPreview.h"
#include "Graphics/Particles/ParticleCurves.h"
#include "Graphics/Particles/ParticleMesh.h"
#include "Graphics/Particles/ParticleMotion.h"
#include "Resources/ResourceManager.h"

namespace Crucible {

    namespace {

        constexpr float kGravity = 9.81f;
        constexpr float kTwoPi   = 6.28318530718f;

        // xorshift32: tiny, fast, and good enough to scatter particles. Never returns 0 from a
        // non-zero state.
        std::uint32_t Next(std::uint32_t& state) {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return state;
        }
        float Rand01(std::uint32_t& state) { return static_cast<float>(Next(state) >> 8) * (1.0f / 16777216.0f); }
        float RandRange(std::uint32_t& state, float a, float b) { return a + (b - a) * Rand01(state); }

        // Inspector colours are sRGB; the renderer works in linear light.
        glm::vec3 ToLinear(const glm::vec3& srgb) {
            return glm::pow(glm::clamp(srgb, glm::vec3(0.0f), glm::vec3(1.0f)), glm::vec3(2.2f));
        }

        // The matrix's rotation with any scale removed (columns normalized).
        glm::mat3 RotationOf(const glm::mat4& m) {
            glm::mat3 r(m);
            for (int c = 0; c < 3; ++c) {
                const float len = glm::length(r[c]);
                r[c] = len > 1e-6f ? r[c] / len : glm::vec3(c == 0 ? 1.0f : 0.0f, c == 1 ? 1.0f : 0.0f, c == 2 ? 1.0f : 0.0f);
            }
            return r;
        }

    }   // anonymous namespace

    void ParticleSystem::Describe(SystemDesc& desc) const {

        desc.Uses<EmitterQuery>()                    // reads WorldTransform + ParticleEmitter
            .Writes<ParticleEmitter>()               // playing = false when a run finishes, after the query
            .Reads<SceneHidden>()                    // editor scene visibility: the batch is flagged, the simulation is unchanged
            .Reads<HierarchyNode>()                  // a sub-emitter is fed by the emitter on its parent entity
            .RunAfter<HierarchyTransformSystem>()    // WorldTransform must already be this frame's
            .Affinity(SystemAffinity::MainThread);   // touches the Renderer/ResourceManager

    }   // ParticleSystem::Describe()

    void ParticleSystem::Update(World& world, [[maybe_unused]] SystemContext& ctx) {

        if (!m_query) { m_query.emplace(world.CreateQuery<const WorldTransform, const ParticleEmitter>()); }

        ++m_frame;
        m_liveParticles = 0;
        m_lights.clear();
        const float dt = std::max(world.DeltaTime(), 0.0f);
        m_clock += static_cast<double>(dt);   // runs whenever particles move: in Edit mode and while Paused too
        const bool  simulating = m_systems && m_systems->IsSimulationActive();   // Play, not Edit / Pause

        // Sub-emitters (ParticleEmitter::subEmitter) are fed by the particles of the emitter on their
        // parent entity. They are found first and updated last: an emitter only writes down what its
        // particles did (Emitter::sources) while something is fed by them, and it has to have moved
        // this frame before that something reads it.
        m_subs.clear();
        m_fed.clear();
        m_query->ForEach([&](Entity entity, const WorldTransform&, const ParticleEmitter& settings) {
            if (settings.subEmitter == ParticleSubEmitter::Off) { return; }
            const HierarchyNode* node = world.Read<HierarchyNode>(entity);
            m_subs.push_back(Sub{ entity, node ? node->parent : Entity{}, 1 });
        });
        if (!m_subs.empty()) { OrderSubEmitters(); }

        // One emitter's frame. sub: it is a sub-emitter (null for an ordinary emitter).
        const auto updateEmitter = [&](Entity entity, const WorldTransform& worldTransform, const ParticleEmitter& asSet, const Sub* sub) {

            if (!worldTransform.valid) { return; }

            // The Editor's Effect Preview (EffectPreview.h) may play an emitter that is not set
            // playing, hold it still, start it over or run it on: outside Play, where no script can.
            const EffectPreview::Item* preview = EffectPreview::Find(entity);
            if (preview && !preview->drivesParticles) { preview = nullptr; }
            ParticleEmitter previewed;
            if (preview) { previewed = asSet; previewed.playing = preview->playing; }
            const ParticleEmitter& settings = preview ? previewed : asSet;

            // Find (or start) this entity's pool. A reused slot with a new generation is a
            // different entity: start clean.
            if (entity.index >= m_emitters.size()) { m_emitters.resize(static_cast<size_t>(entity.index) + 1); }
            Emitter& state = m_emitters[entity.index];
            if (!state.inUse || state.generation != entity.generation) {
                if (!state.inUse) { m_active.push_back(entity.index); }
                state = Emitter{};
                state.inUse      = true;
                state.generation = entity.generation;
                state.rng        = (static_cast<std::uint32_t>(settings.seed) * 2654435761u) ^ (entity.index * 40503u + 1u);
                if (state.rng == 0) { state.rng = 1; }
            }
            state.seenFrame = m_frame;

            // Emit / Restart asked for since the last update (gameplay runs before PreRender).
            const Request* request = nullptr;
            for (const Request& r : m_requests) {
                if (r.entity == entity) { request = &r; break; }
            }
            if (request && request->restart) {
                state.time       = 0.0f;
                state.spawnDebt  = 0.0f;
                state.burstDone  = false;              // Simulate fires the burst this frame (if playing)
                state.wasPlaying = settings.playing;   // so Simulate does not see a second "start"
            }
            if (preview && preview->restart) {
                state.particles.clear();               // a preview starts from nothing
                state.time       = 0.0f;
                state.spawnDebt  = 0.0f;
                state.burstDone  = false;
                state.wasPlaying = settings.playing;
            }
            const float step = (preview && preview->hold) ? 0.0f : dt;

            // How fast the emitter itself is moving, for particles born this frame to inherit.
            const glm::vec3 emitterPosition(worldTransform.matrix[3]);
            state.velocity = state.hasLastPosition ? ParticleMotion::EmitterVelocity(state.lastPosition, emitterPosition, dt)
                                                   : glm::vec3(0.0f);
            state.lastPosition    = emitterPosition;
            state.hasLastPosition = true;

            // A sub-emitter is fed by what the particles of its parent's emitter did this frame.
            // (Looked up here, after m_emitters may have grown: it points into it.)
            const Emitter* parent = sub ? UpdatedThisFrame(sub->parent) : nullptr;
            const bool     feeds  = FeedsASubEmitter(entity);   // and this one feeds another

            state.sources.clear();
            const std::size_t old = Simulate(state, settings, worldTransform.matrix, step, feeds, parent ? &parent->sources : nullptr);
            // A preview's jump forward: the same simulation, run on in small steps.
            if (preview && preview->advance > 0.0f) {
                float left = std::min(preview->advance, EffectPreview::kMostAdvance);
                while (left > 0.0f) {
                    const float slice = std::min(left, 1.0f / 30.0f);
                    Simulate(state, settings, worldTransform.matrix, slice, false, nullptr);
                    left -= slice;
                }
            }
            if (request && request->emit > 0) {
                Spawn(state, settings, worldTransform.matrix, request->emit);   // playing or not; maxParticles still applies
            }
            if (feeds) {
                // Those born this frame have covered their first stretch too (in the world, as
                // Simulate writes the others down).
                const glm::mat3 basis(worldTransform.matrix);
                for (std::size_t i = old; i < state.particles.size(); ++i) {
                    const Particle& p = state.particles[i];
                    state.sources.push_back(settings.worldSpace
                        ? ParticleSubEmit::Born(p.position, p.velocity, p.age)
                        : ParticleSubEmit::Born(glm::vec3(worldTransform.matrix * glm::vec4(p.position, 1.0f)), basis * p.velocity, p.age));
                }
            }
            Submit(state, settings, worldTransform.matrix, world.HasComponent<SceneHidden>(entity));
            m_liveParticles += static_cast<std::uint32_t>(state.particles.size());

            if (sub) {
                // A sub-emitter has no run of its own: it goes on for as long as its parent can feed
                // it. Once the parent has stopped and its last particle has gone (or there is no
                // emitter on the parent at all) it is switched off, like a finished run, so that
                // IsAlive turns false when its own last particles fade. When the parent plays again
                // it is switched back on - but only if it was this system that switched it off.
                const ParticleEmitter* above = world.Read<ParticleEmitter>(sub->parent);
                const bool nothingLeft = !above || (!above->playing && (!parent || parent->particles.empty()));
                if (simulating && settings.playing) {
                    state.fedOut = nothingLeft;
                    if (nothingLeft) { m_finished.push_back(entity); }
                } else if (simulating && state.fedOut && above && above->playing) {
                    state.fedOut = false;
                    m_resumed.push_back(entity);
                }
                return;
            }

            // A non-looping run past its Duration spawns nothing more: switch it off (Unity's
            // isPlaying). Checked every frame, so a run that ended while Paused is switched off
            // on resume. The write waits until the query is done.
            const float duration = std::max(settings.duration, 0.05f);   // as Simulate
            if (simulating && settings.playing && !settings.loop && state.time >= duration) {
                m_finished.push_back(entity);
            }
        };

        m_query->ForEach([&](Entity entity, const WorldTransform& worldTransform, const ParticleEmitter& settings) {
            if (settings.subEmitter != ParticleSubEmitter::Off) { return; }   // after its parent, below
            updateEmitter(entity, worldTransform, settings, nullptr);
        });
        for (std::size_t i = 0; i < m_subs.size(); ++i) {   // the one that feeds before the one that is fed
            const Sub              sub            = m_subs[i];
            const WorldTransform*  worldTransform = world.Read<WorldTransform>(sub.entity);
            const ParticleEmitter* settings       = world.Read<ParticleEmitter>(sub.entity);
            if (worldTransform && settings) { updateEmitter(sub.entity, *worldTransform, *settings, &sub); }
        }

        // Finished runs: playing -> false. The particles already out keep fading; Simulate sees
        // the flag drop, so a later Play() (playing -> true) begins a fresh run with its burst.
        for (const Entity entity : m_finished) {
            if (ParticleEmitter* emitter = world.Write<ParticleEmitter>(entity)) { emitter->playing = false; }
        }
        m_finished.clear();

        // Sub-emitters whose parent plays again: playing -> true, and they are fed from the next
        // frame on.
        for (const Entity entity : m_resumed) {
            if (ParticleEmitter* emitter = world.Write<ParticleEmitter>(entity)) { emitter->playing = true; }
        }
        m_resumed.clear();

        // Requests are for this frame only: any for an entity not updated above are dropped.
        m_requests.clear();

        // Emitters whose entity is gone (destroyed, or lost its component): free their particles.
        for (size_t i = m_active.size(); i-- > 0;) {
            Emitter& state = m_emitters[m_active[i]];
            if (state.seenFrame == m_frame) { continue; }
            state = Emitter{};
            m_active[i] = m_active.back();
            m_active.pop_back();
        }

        // Lights: only the strongest few, so effects can't flood the Renderer's light list.
        if (m_lights.size() > kMaxParticleLights) {
            std::partial_sort(m_lights.begin(), m_lights.begin() + kMaxParticleLights, m_lights.end(),
                [](const LightCandidate& a, const LightCandidate& b) { return a.score > b.score; });
            m_lights.resize(kMaxParticleLights);
        }
        for (const LightCandidate& candidate : m_lights) { m_renderer.SubmitLight(candidate.light); }

    }   // ParticleSystem::Update()

    void ParticleSystem::OrderSubEmitters() {

        // By entity, so that one can be found from another's `parent`.
        std::sort(m_subs.begin(), m_subs.end(), [](const Sub& a, const Sub& b) { return a.entity.index < b.entity.index; });
        const auto find = [&](Entity entity) -> const Sub* {
            const auto it = std::lower_bound(m_subs.begin(), m_subs.end(), entity.index,
                [](const Sub& s, std::uint32_t index) { return s.entity.index < index; });
            return (it != m_subs.end() && it->entity == entity) ? &*it : nullptr;
        };

        // A sub-emitter whose parent is itself a sub-emitter has to come after it: count how many
        // there are above each (a hierarchy has no loops; the limit is only there to be sure).
        for (Sub& sub : m_subs) {
            const Sub* above = find(sub.parent);
            while (above && sub.depth < kDeepestSubEmitter) {
                ++sub.depth;
                above = find(above->parent);
            }
            m_fed.push_back(sub.parent.index);
        }
        std::stable_sort(m_subs.begin(), m_subs.end(), [](const Sub& a, const Sub& b) { return a.depth < b.depth; });
        std::sort(m_fed.begin(), m_fed.end());

    }   // ParticleSystem::OrderSubEmitters()

    bool ParticleSystem::FeedsASubEmitter(Entity entity) const {

        return !m_fed.empty() && std::binary_search(m_fed.begin(), m_fed.end(), entity.index);

    }   // ParticleSystem::FeedsASubEmitter()

    const ParticleSystem::Emitter* ParticleSystem::UpdatedThisFrame(Entity entity) const {

        if (!entity.IsValid() || entity.index >= m_emitters.size()) { return nullptr; }
        const Emitter& state = m_emitters[entity.index];
        return (state.inUse && state.generation == entity.generation && state.seenFrame == m_frame) ? &state : nullptr;

    }   // ParticleSystem::UpdatedThisFrame()

    ParticleSystem::Request& ParticleSystem::RequestFor(Entity entity) {

        for (Request& r : m_requests) {
            if (r.entity == entity) { return r; }
        }
        m_requests.push_back(Request{ entity });
        return m_requests.back();

    }   // ParticleSystem::RequestFor()

    void ParticleSystem::Emit(Entity entity, int count) {

        if (count <= 0) { return; }
        Request& r = RequestFor(entity);
        r.emit = static_cast<int>(std::min<long long>(static_cast<long long>(r.emit) + count, kMaxParticlesPerEmitter));

    }   // ParticleSystem::Emit()

    void ParticleSystem::Restart(Entity entity) {

        RequestFor(entity).restart = true;

    }   // ParticleSystem::Restart()

    std::uint32_t ParticleSystem::GetParticleCount(Entity entity) const {

        if (entity.index >= m_emitters.size()) { return 0; }
        const Emitter& state = m_emitters[entity.index];
        if (!state.inUse || state.generation != entity.generation) { return 0; }
        return static_cast<std::uint32_t>(state.particles.size());

    }   // ParticleSystem::GetParticleCount()

    float ParticleSystem::ConeFarRadius(const ParticleEmitter& settings) {

        // +-90 would be a flat cone with an infinite far end (tan); 89 is already 57 m per metre.
        const float angle = glm::radians(std::clamp(settings.coneAngleDeg, -89.0f, 89.0f));
        const float near_ = std::max(settings.shapeRadius, 0.0f);   // "near"/"far" are macros in <windows.h>
        return std::max(near_ + std::max(settings.coneLength, 0.01f) * std::tan(angle), 0.0f);

    }   // ParticleSystem::ConeFarRadius()

    void ParticleSystem::Spawn(Emitter& state, const ParticleEmitter& settings, const glm::mat4& matrix, int count,
                               float firstBirth, float birthStep, float dt, const BirthPlace* place) {

        const int cap  = std::clamp(settings.maxParticles, 0, kMaxParticlesPerEmitter);
        const int room = cap - static_cast<int>(state.particles.size());
        count = std::min(count, room);
        if (count <= 0) { return; }

        const glm::mat3 rotation  = RotationOf(matrix);
        const float     cosSpread = std::cos(glm::radians(std::clamp(settings.spreadDeg, 0.0f, 180.0f)));
        const float     spin      = glm::radians(std::max(settings.spinDeg, 0.0f));
        // The share of the emitter's own velocity each particle starts with (world space only). A
        // sub-emitter's particles are born from a particle of its parent: the share is of that
        // particle's velocity (in either space; SpawnFromParent hands it over in the right one).
        const glm::vec3 inherited = (place ? place->velocity : state.velocity) * std::clamp(ParticleMotion::Safe(settings.inheritVelocity), 0.0f, 1.0f);
        // Each particle is born at its own moment within the frame and brought up to the frame's
        // end (ParticleMotion.h, "births spread over the frame"): from where the emitter was at
        // that moment (world space), by its own velocity and by gravity as Simulate has it.
        const ParticleMotion::FrameBirths births{ firstBirth, birthStep };
        // (A sub-emitter's are already put where their parent's particle was at that moment.)
        const glm::vec3 emitterVelocity = (settings.worldSpace && !place) ? state.velocity : glm::vec3(0.0f);
        glm::vec3       gravity(0.0f, -kGravity * settings.gravityScale, 0.0f);
        if (!settings.worldSpace) { gravity = glm::transpose(rotation) * gravity; }

        for (int n = 0; n < count; ++n) {

            Particle p;

            // Where: a point in the emitter's local space, by shape.
            glm::vec3 local(0.0f);
            glm::vec3 dir(0.0f, 1.0f, 0.0f);
            bool      shapeSetsDirection = false;

            switch (settings.shape) {
                case ParticleShape::Point: {
                    break;
                }
                case ParticleShape::Sphere: {
                    // Rejection sampling: uniform inside the unit sphere.
                    glm::vec3 v;
                    do {
                        v = glm::vec3(RandRange(state.rng, -1.0f, 1.0f), RandRange(state.rng, -1.0f, 1.0f), RandRange(state.rng, -1.0f, 1.0f));
                    } while (glm::dot(v, v) > 1.0f);
                    local = v * std::max(settings.shapeRadius, 0.0f);
                    break;
                }
                case ParticleShape::Box: {
                    local = glm::vec3(RandRange(state.rng, -1.0f, 1.0f), RandRange(state.rng, -1.0f, 1.0f), RandRange(state.rng, -1.0f, 1.0f))
                          * glm::max(settings.boxExtents, glm::vec3(0.0f));
                    break;
                }
                case ParticleShape::Circle: {
                    // Uniform over a flat disc in the local XZ plane (facing +Y). The square root
                    // spreads them evenly by area: a ring twice as far out is twice as long, so it
                    // gets twice the particles - without it they bunch up in the middle.
                    // Then straight out from the centre, along the disc. `out` comes from the angle,
                    // not the position, so a particle right at the centre still has a direction.
                    const float     r = std::max(settings.shapeRadius, 0.0f) * std::sqrt(Rand01(state.rng));
                    const float     phi = Rand01(state.rng) * kTwoPi;
                    const glm::vec3 out(std::cos(phi), 0.0f, std::sin(phi));
                    local = out * r;
                    dir = out;
                    shapeSetsDirection = true;
                    break;
                }
                case ParticleShape::Cone: {
                    // A cut-off cone: the near disc (shapeRadius) here, the far disc coneLength along
                    // +Y (ConeFarRadius: wider, narrower, or closed to a point). Start on the near
                    // disc, evenly by area like Circle: s is how far out (0 = centre, 1 = rim), `out`
                    // which side. Then aim at the same spot on the far disc - same side, same s - so
                    // the middle goes straight, the rim follows the cone's wall, and every path runs
                    // through the cone's tip: a spray looks thrown from one point behind the emitter,
                    // a narrowing cone gathers into one point in front of it.
                    const float     s = std::sqrt(Rand01(state.rng));
                    const float     phi = Rand01(state.rng) * kTwoPi;
                    const glm::vec3 out(std::cos(phi), 0.0f, std::sin(phi));
                    const float     length = std::max(settings.coneLength, 0.01f);
                    local = out * (std::max(settings.shapeRadius, 0.0f) * s);
                    const glm::vec3 target = out * (ConeFarRadius(settings) * s) + glm::vec3(0.0f, length, 0.0f);
                    dir = glm::normalize(target - local);   // never zero: target is `length` above
                    shapeSetsDirection = true;
                    break;
                }
            }

            // Which way (all but Cone, Circle): uniformly inside a cone of half-angle spreadDeg around local +Y.
            if (!shapeSetsDirection) {
                const float cosTheta = RandRange(state.rng, cosSpread, 1.0f);
                const float sinTheta = std::sqrt(std::max(1.0f - cosTheta * cosTheta, 0.0f));
                const float phi      = Rand01(state.rng) * kTwoPi;
                dir = glm::vec3(sinTheta * std::cos(phi), cosTheta, sinTheta * std::sin(phi));
            }
            const float speed = RandRange(state.rng, settings.speedMin, settings.speedMax);

            if (settings.worldSpace) {
                p.position = glm::vec3(matrix * glm::vec4(local, 1.0f));
                p.velocity = rotation * dir * speed + inherited;
            } else {
                p.position = local;          // stays in the emitter's space; placed in the world on submit
                p.velocity = dir * speed;
                if (place) { p.velocity += inherited; }
            }
            if (place) { p.position += place->offset; }   // around the parent's particle, not around the emitter

            p.lifetime = std::max(RandRange(state.rng, settings.lifetimeMin, settings.lifetimeMax), 0.01f);
            p.size     = std::max(RandRange(state.rng, settings.sizeMin, settings.sizeMax), 0.0f);
            p.age      = std::min(ParticleMotion::BringUpToDate(p.position, p.velocity, emitterVelocity, gravity,
                                                                ParticleMotion::BornBeforeFrameEnd(births, n, dt)), p.lifetime);
            if (spin > 0.0f) {
                p.rotation = Rand01(state.rng) * kTwoPi;
                p.spin     = RandRange(state.rng, -spin, spin);
            }
            // Its own random number: not from state.rng, which every emitter's look depends on.
            p.random = ParticleMotion::BirthRandom(state.births++, static_cast<std::uint32_t>(settings.seed));
            state.particles.push_back(p);
        }

    }   // ParticleSystem::Spawn()

    void ParticleSystem::SpawnFromParent(Emitter& state, const ParticleEmitter& settings, const glm::mat4& matrix,
                                         const std::vector<ParticleSubEmit::Source>& sources, float dt) {

        const bool  trail = settings.subEmitter == ParticleSubEmitter::Trail;
        const float rate  = trail ? ParticleSubEmit::TrailRate(settings.rate) : 0.0f;
        const int   burst = trail ? 0 : std::clamp(settings.burstCount, 0, kMaxParticlesPerEmitter);
        if (sources.empty() || !(dt > 0.0f) || (rate <= 0.0f && burst <= 0)) { return; }

        const std::size_t cap = static_cast<std::size_t>(std::clamp(settings.maxParticles, 0, kMaxParticlesPerEmitter));

        // Where they are born is the parent's particle, not this emitter. Of this emitter's own
        // transform only the rotation and scale count: the size of its shape, the way its particles
        // are thrown. Spawn is handed the place in the space this emitter simulates in.
        const glm::vec3 own(matrix[3]);
        glm::mat4 toLocal(1.0f);
        if (!settings.worldSpace) {
            toLocal = glm::inverse(matrix);
            for (int c = 0; c < 4; ++c) {
                for (int r = 0; r < 4; ++r) {
                    if (!std::isfinite(toLocal[c][r])) { return; }   // a transform squashed flat: there is nowhere to put them
                }
            }
        }
        const glm::mat3 toLocalWay(toLocal);
        const auto placeAt = [&](const ParticleSubEmit::Source& source, const glm::vec3& world) {
            BirthPlace at;
            at.offset   = settings.worldSpace ? world - own : glm::vec3(toLocal * glm::vec4(world, 1.0f));
            at.velocity = settings.worldSpace ? source.velocity : toLocalWay * source.velocity;
            return at;
        };
        // Spawn (BornBeforeFrameEnd) turns this back into `earlier` seconds for each particle it makes.
        const auto moment = [&](float earlier) { return 1.0f - std::clamp(earlier / dt, 0.0f, 1.0f); };

        for (const ParticleSubEmit::Source& source : sources) {
            if (state.particles.size() >= cap) { break; }   // full: every one of the rest would be turned away
            if (trail) {
                const ParticleSubEmit::Births births = ParticleSubEmit::TrailBirths(source, rate);
                for (std::int64_t k = births.first; k <= births.last && state.particles.size() < cap; ++k) {
                    const ParticleSubEmit::Birth birth = ParticleSubEmit::TrailBirth(source, rate, k);
                    const BirthPlace             at    = placeAt(source, birth.position);
                    Spawn(state, settings, matrix, 1, moment(birth.earlier), 0.0f, dt, &at);
                }
            } else if (source.died) {
                const ParticleSubEmit::Birth birth = ParticleSubEmit::DeathBirth(source);
                const BirthPlace             at    = placeAt(source, birth.position);
                Spawn(state, settings, matrix, burst, moment(birth.earlier), 0.0f, dt, &at);
            }
        }

    }   // ParticleSystem::SpawnFromParent()

    std::size_t ParticleSystem::Simulate(Emitter& state, const ParticleEmitter& settings, const glm::mat4& matrix, float dt,
                                         bool keepSources, const std::vector<ParticleSubEmit::Source>* fedBy) {

        // (Re)started: begin a fresh run.
        if (settings.playing && !state.wasPlaying) {
            state.time      = 0.0f;
            state.spawnDebt = 0.0f;
            state.burstDone = false;
        }
        state.wasPlaying = settings.playing;

        // ---- Move and age what is alive. Dead particles are replaced by the last one (order in
        // the pool doesn't matter; the Renderer sorts when blending needs it).
        glm::vec3 gravity(0.0f, -kGravity * settings.gravityScale, 0.0f);
        if (!settings.worldSpace) { gravity = glm::transpose(RotationOf(matrix)) * gravity; }   // into the emitter's space
        const float damping = std::exp(-std::max(settings.drag, 0.0f) * dt);
        // A swirling wind that carries each particle along where it is (ParticleMotion.h). It is
        // added to how the particle moves, not to its own velocity, so drag does not wear it down
        // and it cannot build up.
        const ParticleMotion::Turbulence turbulence =
            ParticleMotion::PrepareTurbulence(settings.turbulence, settings.turbulenceScale, settings.turbulenceSpeed, m_clock);

        // keepSources: a sub-emitter is fed by these particles, so what each of them does this frame
        // is written down for it, in the world whatever space they are simulated in.
        const glm::mat3 basis(matrix);
        const auto inWorld  = [&](const glm::vec3& position) { return settings.worldSpace ? position : glm::vec3(matrix * glm::vec4(position, 1.0f)); };
        const auto wayWorld = [&](const glm::vec3& velocity) { return settings.worldSpace ? velocity : basis * velocity; };

        for (size_t i = 0; i < state.particles.size();) {
            Particle& p = state.particles[i];
            const float ageBefore = p.age;
            p.age += dt;
            if (p.age >= p.lifetime) {
                if (keepSources) { state.sources.push_back(ParticleSubEmit::Died(inWorld(p.position), wayWorld(p.velocity), ageBefore, p.lifetime, dt)); }
                p = state.particles.back();
                state.particles.pop_back();
                continue;
            }
            const glm::vec3 before = p.position;
            p.velocity  = (p.velocity + gravity * dt) * damping;
            p.position += p.velocity * dt;
            if (turbulence.on) { p.position += ParticleMotion::TurbulenceVelocity(turbulence, p.position) * dt; }
            p.rotation += p.spin * dt;
            if (keepSources) { state.sources.push_back(ParticleSubEmit::Moved(inWorld(before), inWorld(p.position), wayWorld(p.velocity), ageBefore, p.age)); }
            ++i;
        }

        // maxParticles lowered in the Inspector: drop the excess.
        const size_t cap = static_cast<size_t>(std::clamp(settings.maxParticles, 0, kMaxParticlesPerEmitter));
        if (state.particles.size() > cap) { state.particles.resize(cap); }
        const std::size_t old = state.particles.size();   // every particle after these is born this frame

        // ---- Spawn.
        if (!settings.playing || dt <= 0.0f) { return old; }

        // A sub-emitter is fed by its parent's particles, not by a run of its own: no burst at a
        // start, no rate of its own, no Duration.
        if (settings.subEmitter != ParticleSubEmitter::Off) {
            if (fedBy) { SpawnFromParent(state, settings, matrix, *fedBy, dt); }
            return old;
        }

        const float duration = std::max(settings.duration, 0.05f);
        if (!state.burstDone) {
            Spawn(state, settings, matrix, std::max(settings.burstCount, 0));
            state.burstDone = true;
        }
        if (settings.loop || state.time < duration) {
            // What the rate owes for this frame's time is born spread over the frame, not all at
            // its end: a fast emitter then leaves an even trail, not a bead a frame.
            const float                       perFrame = std::max(settings.rate, 0.0f) * dt;
            const ParticleMotion::FrameBirths births   = ParticleMotion::SpreadBirths(state.spawnDebt, perFrame);
            state.spawnDebt += perFrame;
            const int owed = static_cast<int>(state.spawnDebt);
            state.spawnDebt -= static_cast<float>(owed);
            Spawn(state, settings, matrix, owed, births.first, births.step, dt);
        }
        state.time += dt;
        if (settings.loop && state.time >= duration) {
            state.time      = std::fmod(state.time, duration);
            state.burstDone = false;   // the next run bursts again
        }
        return old;

    }   // ParticleSystem::Simulate()

    void ParticleSystem::Submit(Emitter& state, const ParticleEmitter& settings, const glm::mat4& matrix, bool sceneHidden) {

        if (state.particles.empty()) { return; }

        const glm::vec3 colourStart = ToLinear(settings.colourStart);
        const glm::vec3 colourEnd   = ToLinear(settings.colourEnd);
        // Over a particle's life: a list with keys is used instead of the start and end values
        // (ParticleCurves.h). Sorted once here, a few numbers each; read for every particle below.
        const ParticleCurves::Gradient colourOverLife = ParticleCurves::PrepareGradient(settings.colourOverLife);   // linear light, as ToLinear
        const ParticleCurves::Curve    alphaOverLife  = ParticleCurves::PrepareCurve(settings.alphaOverLife);
        const ParticleCurves::Curve    sizeOverLife   = ParticleCurves::PrepareCurve(settings.sizeOverLife);
        const float     brightness  = std::max(settings.brightness, 0.0f);
        const float     stretch     = std::max(settings.stretch, 0.0f);
        // Align To Velocity: the shader turns each particle the way it travels, so it is told
        // which way that is: the particle's own velocity plus what the wind adds, as Simulate
        // moves it. (The wind is only looked up again for emitters that have this ticked.)
        const bool                       aligned = settings.alignToVelocity;
        const ParticleMotion::Turbulence wind    = aligned
            ? ParticleMotion::PrepareTurbulence(settings.turbulence, settings.turbulenceScale, settings.turbulenceSpeed, m_clock)
            : ParticleMotion::Turbulence{};
        const int       cols        = std::max(settings.flipbookCols, 1);
        const int       rows        = std::max(settings.flipbookRows, 1);
        const float     frames      = static_cast<float>(cols * rows);
        const glm::mat3 basis(matrix);   // local -> world for directions (keeps the emitter's scale)

        // Mesh particles (ParticleMesh.h): with a mesh, the particle pass draws that mesh once for each
        // particle (one instanced draw for the emitter) instead of a square. Not lit, no shadow.
        const MeshHandle     mesh         = (m_resources && settings.meshAsset != 0) ? m_resources->GetMesh(settings.meshAsset) : MeshHandle{};
        const bool           asMeshes     = mesh.IsValid();
        const glm::quat      ownTurn      = (asMeshes && !settings.worldSpace) ? ParticleMesh::TurnOf(basis) : glm::quat(1.0f, 0.0f, 0.0f, 0.0f);
        const glm::vec3      shapeAsSet(settings.meshScale);
        const glm::vec3      meshShape    = (glm::any(glm::isnan(shapeAsSet)) || glm::any(glm::isinf(shapeAsSet))) ? glm::vec3(1.0f)
                                                                                                                   : glm::max(shapeAsSet, glm::vec3(0.0f));
        // How far any point of the mesh is from the particle's place, for a particle of size 1 (for the bounds).
        float meshReach = 0.0f;
        if (asMeshes) {
            glm::vec3 low(-0.5f), high(0.5f);
            if (!m_renderer.GetMeshBounds(mesh, low, high)) { low = glm::vec3(-0.5f); high = glm::vec3(0.5f); }
            meshReach = glm::length(glm::max(glm::abs(low), glm::abs(high)) * meshShape);
        }

        m_gpuScratch.clear();
        m_gpuScratch.reserve(state.particles.size());

        glm::vec3 boundsMin(std::numeric_limits<float>::max());
        glm::vec3 boundsMax(std::numeric_limits<float>::lowest());
        float     maxReach = 0.0f;       // largest half-size of any quad, for padding the bounds
        glm::vec3 lightSum(0.0f);
        float     lightWeight = 0.0f;

        for (const Particle& p : state.particles) {

            const float t = std::clamp(p.age / p.lifetime, 0.0f, 1.0f);   // 0 = just born, 1 = about to die

            glm::vec3 position = p.position;
            glm::vec3 velocity = p.velocity;
            glm::vec3 heading(0.0f);   // the way it travels, in the world; zero = not turned
            if (aligned) {
                // Worked out where the particle is simulated (its position there is where the wind is read).
                const glm::vec3 travel = p.velocity + ParticleMotion::TurbulenceVelocity(wind, p.position);
                heading = ParticleMotion::TravelDirection(settings.worldSpace ? travel : basis * travel);
            }
            if (!settings.worldSpace) {
                position = glm::vec3(matrix * glm::vec4(position, 1.0f));
                velocity = basis * velocity;
            }

            GpuParticle gpu;
            const float sizeScale = sizeOverLife.count > 0 ? ParticleCurves::Evaluate(sizeOverLife, t)
                                                           : glm::mix(1.0f, std::max(settings.endSizeScale, 0.0f), t);
            const float size = p.size * std::max(sizeScale, 0.0f);
            const glm::vec3 colour = colourOverLife.count > 0 ? ParticleCurves::Evaluate(colourOverLife, t)
                                                              : glm::mix(colourStart, colourEnd, t);
            const float alpha = alphaOverLife.count > 0 ? ParticleCurves::Evaluate(alphaOverLife, t)
                                                        : glm::mix(settings.alphaStart, settings.alphaEnd, t);
            gpu.posSize = glm::vec4(position, size);
            gpu.color   = glm::vec4(colour * brightness, std::clamp(alpha, 0.0f, 1.0f));
            if (asMeshes) {
                // A mesh (Particle.slang, particleMeshVert): its turn in place of the square's stretch
                // and angle, the mesh's shape in place of the flipbook frame and the heading.
                const glm::quat turn = ParticleMesh::Turn(aligned, heading, p.random, p.rotation, ownTurn);
                gpu.axisRot = glm::vec4(turn.x, turn.y, turn.z, turn.w);
                gpu.misc    = glm::vec4(0.0f, meshShape);
            } else {
                gpu.axisRot = glm::vec4(velocity * stretch, p.rotation);
                gpu.misc    = glm::vec4(std::min(std::floor(t * frames), frames - 1.0f), heading);
            }
            // For a material's surface (ParticleStage.slang): how it moves in the world, and where it is in its life.
            gpu.velocity = glm::vec4(velocity, glm::length(velocity));
            gpu.life     = glm::vec4(t, p.age, p.random, p.lifetime);
            m_gpuScratch.push_back(gpu);

            boundsMin = glm::min(boundsMin, position);
            boundsMax = glm::max(boundsMax, position);
            maxReach  = std::max(maxReach, asMeshes ? size * meshReach
                                                    : size * 0.75f + glm::length(velocity) * stretch * 0.5f);   // 0.75 ~ half the diagonal

            const float w = 1.0f - t;   // young particles are the hot ones
            lightSum    += position * w;
            lightWeight += w;
        }

        // One batch for the particle pass: squares, or (desc.mesh) the mesh drawn once for each particle.
        {
            ParticleDrawDesc desc;
            desc.mesh         = mesh;
            desc.texture      = (m_resources && settings.textureAsset != 0) ? m_resources->GetTexture(settings.textureAsset, true) : TextureHandle{};
            desc.additive     = settings.blend == ParticleBlend::Additive;
            desc.flipbookCols = static_cast<std::uint32_t>(cols);
            desc.flipbookRows = static_cast<std::uint32_t>(rows);
            desc.boundsMin    = boundsMin - glm::vec3(maxReach);
            desc.boundsMax    = boundsMax + glm::vec3(maxReach);
            desc.sceneHidden  = sceneHidden;   // hidden in the editor's Scene view only; still simulated and still lit
            desc.softDistance = std::isfinite(settings.softDistance) ? std::max(settings.softDistance, 0.0f) : 0.0f;
            // A material: its surface is what each particle looks like, instead of the texture (if its shader can do that).
            desc.material     = (m_resources && settings.materialAsset != 0) ? m_resources->GetMaterial(settings.materialAsset) : MaterialHandle{};
            m_renderer.SubmitParticles(desc, m_gpuScratch.data(), static_cast<std::uint32_t>(m_gpuScratch.size()));
        }

        // One light for the whole emitter, at the middle of its hot particles. Its strength follows
        // the population: full when the effect is at its usual size and fresh, fading as it dies.
        if (settings.emitLight && lightWeight > 1e-4f && settings.lightIntensity > 0.0f && settings.lightRange > 0.0f) {
            const float averageLife = 0.5f * (settings.lifetimeMin + settings.lifetimeMax);
            const float usual = std::max({ static_cast<float>(std::max(settings.burstCount, 0)),
                                           std::max(settings.rate, 0.0f) * averageLife * 0.5f, 1.0f });
            const float strength = std::min(lightWeight / usual, 1.0f);

            LightCandidate candidate;
            candidate.light.type        = LightType::Point;
            candidate.light.position    = lightSum / lightWeight;
            candidate.light.colour      = glm::clamp(settings.lightColour, glm::vec3(0.0f), glm::vec3(1.0f));
            candidate.light.intensity   = settings.lightIntensity * strength;
            candidate.light.range       = settings.lightRange;
            candidate.light.castShadows = false;
            candidate.score             = candidate.light.intensity * settings.lightRange;
            m_lights.push_back(candidate);
        }

    }   // ParticleSystem::Submit()

}   // NAMESPACE CRUCIBLE
