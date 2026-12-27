/*!
 * \file    ECSProceduralAssetSystem.cpp
 * \author  Jean David Vidal Cruzado (jeandavidvidal.c@digipen.edu)
 * \date    8 December 2026
 * \version 1.4
 *
 * \brief   Implementation of ECSProceduralAssetSystem. See the header for
 *          what happens each frame.
 *
 * \par AI assistance
 *   Drafted with Claude (Anthropic) to the author's design; reviewed and
 *   tested by the author.
 *
 * \par History
 *   - v1.0  phase 3a: shared meshes, auto seed, collider fitting, hot reload
 *   - v1.1  a mesh or model asset on the MeshRenderer is cleared (it hid the tree), not just warned about
 *   - v1.2  phase 3c: profiler scopes round generating and uploading, and one log line with
 *           the time and mesh memory whenever variants are made
 *   - v1.3  a matte material when none is picked: the default one is fully metallic, so trees came out dark
 *   - v1.4  AutoSeed follows the level's seed and variant limit; the cost goes to ProcGen::CurrentStats
 */
#include "ECS/ECSProceduralAssetSystem.h"

#include <chrono>
#include <cmath>
#include <string>
#include <utility>

#include "Diagnostics/Logger.h"
#include "Diagnostics/Profiler.h"
#include "ECS/World.h"
#include "Graphics/RenderExtractSystem.h"
#include "Graphics/RenderSystem.h"
#include "Physics/PhysicsComponents.h"   // Collider
#include "ProcGen/LevelVariation.h"
#include "ProcGen/TreeGenerator.h"
#include "ProcGen/TreeRecipe.h"
#include "Resources/ResourceManager.h"

namespace {

    using namespace Crucible;

    // A well-mixed 32-bit hash of a grid cell (MurmurHash3's finaliser over the two coordinates).
    std::uint32_t HashCell(std::int32_t x, std::int32_t z) {
        std::uint32_t h = static_cast<std::uint32_t>(x) * 0x8DA6B343u ^ static_cast<std::uint32_t>(z) * 0xD8163841u;
        h ^= h >> 16; h *= 0x85EBCA6Bu;
        h ^= h >> 13; h *= 0xC2B2AE35u;
        h ^= h >> 16;
        return h;
    }

    // The GPU memory a mesh takes once uploaded: its vertices and its 32-bit indices.
    std::size_t MeshBytes(const ProcGen::GenMesh& mesh) {
        return mesh.positions.size() * sizeof(Vertex) + mesh.indices.size() * sizeof(std::uint32_t);
    }

    using Clock = std::chrono::steady_clock;
    double MsSince(Clock::time_point start) {
        return std::chrono::duration<double, std::milli>(Clock::now() - start).count();
    }

    bool SameVec(const Math::vec3& a, const Math::vec3& b) { return a.x == b.x && a.y == b.y && a.z == b.z; }

}   // ANONYMOUS NAMESPACE

namespace Crucible {

    std::uint32_t ECSProceduralAssetSystem::AutoSeed(const ProcGen::TreeRecipe& recipe, const Math::vec3& position) {

        // The cell on a 1 m grid, across the ground (height ignored): small nudges keep the look.
        const std::uint32_t hash = HashCell(static_cast<std::int32_t>(std::floor(position.x)),
                                            static_cast<std::int32_t>(std::floor(position.z)));
        return ProcGen::PickSeed(recipe.variants, ProcGen::CurrentVariation(), hash);

    }   // ECSProceduralAssetSystem::AutoSeed()

    void ECSProceduralAssetSystem::Describe(SystemDesc& desc) const {

        desc.Uses<ModelQuery>()                    // reads ProceduralModel and Transform, writes MeshRenderer::mesh
            .Writes<Collider>()                    // fitCollider: the trunk capsule
            .RunBefore<RenderExtractSystem>()      // which collects this frame's draws from MeshRenderer
            .Affinity(SystemAffinity::MainThread); // creates and frees Renderer meshes

    }   // ECSProceduralAssetSystem::Describe()

    void ECSProceduralAssetSystem::Update(World& world, [[maybe_unused]] SystemContext& ctx) {

        if (!m_query) m_query.emplace(world.CreateQuery<const ProceduralModel, const Transform, MeshRenderer>());
        ++m_frame;
        m_cost = {};
        std::uint32_t treesShown = 0;

        // One lookup per recipe per frame, however many trees use it.
        std::unordered_map<std::uint64_t, std::shared_ptr<const ProcGen::TreeRecipe>> recipes;

        m_query->ForEach([&](Entity entity, const ProceduralModel& model, const Transform& transform, MeshRenderer& renderer) {

            // A reused index with a new generation is a different entity: start clean.
            Record& record = m_records[entity.index];
            if (record.seenFrame != 0 && record.generation != entity.generation) record = Record{};
            record.generation = entity.generation;
            record.seenFrame  = m_frame;

            renderer.mesh = MeshHandle{};
            if (model.recipeAsset == 0) return;

            auto [found, isNew] = recipes.try_emplace(model.recipeAsset);
            if (isNew) found->second = m_resources.GetTreeRecipe(model.recipeAsset);   // warns once if it can't
            const std::shared_ptr<const ProcGen::TreeRecipe>& recipe = found->second;
            if (!recipe) return;

            const std::uint32_t seed = model.seed != 0 ? static_cast<std::uint32_t>(model.seed)
                                                       : AutoSeed(*recipe, transform.positions);
            Variant& variant = FindOrMake({ model.recipeAsset, seed }, recipe);
            variant.seenFrame = m_frame;

            // Every frame, not only when made: anything that copies the MeshRenderer
            // (a scene reload, an undo) brings back an old handle.
            renderer.mesh = variant.nearMesh.Handle();
            ++treesShown;

            // No material picked: a matte one. A material asset on the MeshRenderer still wins.
            if (renderer.materialAsset == 0) {
                if (!m_matte.IsValid()) m_matte = ProcGen::CreateMatteMaterial(m_renderer);
                renderer.material = m_matte;
            }

            // A mesh or model picked on the MeshRenderer would be drawn instead of the tree
            // (a new MeshRenderer starts as a Cube): the tree is this MeshRenderer's job now.
            if (renderer.meshAsset != 0 || renderer.modelAsset != 0) {
                renderer.meshAsset  = 0;
                renderer.modelAsset = 0;
                CRU_USER_INFO("ProceduralModel: cleared the mesh/model on entity {}'s MeshRenderer - it draws the tree now",
                              entity.index);
            }

            // The trunk capsule onto the Collider, written only when it differs (a write
            // makes physics rebuild the body).
            if (model.fitCollider && variant.collider) {
                const ProcGen::GenCapsule& capsule = *variant.collider;
                const Collider* current = std::as_const(world).GetComponent<Collider>(entity);
                if (current != nullptr &&
                    (current->m_type != ShapeType::Capsule || current->m_radius != capsule.radius ||
                     current->m_height != capsule.height || !SameVec(current->m_center, capsule.centre))) {
                    Collider& collider = *world.GetComponent<Collider>(entity);
                    collider.m_type   = ShapeType::Capsule;
                    collider.m_radius = capsule.radius;
                    collider.m_height = capsule.height;
                    collider.m_center = capsule.centre;
                }
            }
        });

        // Variants nothing showed this frame (trees removed, seed or recipe changed): free their meshes.
        for (auto it = m_variants.begin(); it != m_variants.end();) {
            it = it->second.seenFrame == m_frame ? std::next(it) : m_variants.erase(it);   // UploadedMesh frees itself
        }
        // Entities gone since last frame.
        for (auto it = m_records.begin(); it != m_records.end();) {
            it = it->second.seenFrame == m_frame ? std::next(it) : m_records.erase(it);
        }

        // What is in use now, and what the latest batch cost: scripts read it (C# ProceduralAssets).
        ProcGen::GenerationStats& stats = ProcGen::CurrentStats();
        stats.variants  = static_cast<std::uint32_t>(m_variants.size());
        stats.entities  = treesShown;
        stats.meshBytes = 0;
        for (const auto& [key, variant] : m_variants) stats.meshBytes += variant.bytes;

        // Once per batch of new variants (a level load, a recipe save). The Profiler window averages
        // over a second and has no memory column, so a one-frame cost needs this line.
        if (m_cost.made != 0) {
            stats.generateMs = m_cost.generateMs;
            stats.uploadMs   = m_cost.uploadMs;
            CRU_USER_INFO("ProceduralModel: made {} tree variant(s) in {:.2f} ms (generate {:.2f}, upload {:.2f}); "
                          "{} trees share {} variants, {:.2f} MB of meshes",
                          m_cost.made, m_cost.generateMs + m_cost.uploadMs, m_cost.generateMs, m_cost.uploadMs,
                          stats.entities, stats.variants, static_cast<double>(stats.meshBytes) / (1024.0 * 1024.0));
        }

    }   // ECSProceduralAssetSystem::Update()

    void ECSProceduralAssetSystem::Shutdown() noexcept {

        m_variants.clear();   // frees every mesh (UploadedMesh)
        m_records.clear();
        if (m_matte.IsValid()) m_renderer.DestroyMaterial(m_matte);
        m_matte = {};
        m_query.reset();

    }   // ECSProceduralAssetSystem::Shutdown()

    // The variant for `key`: generated the first time it is asked for, and again when
    // its recipe was reloaded (a new object from the ResourceManager).
    ECSProceduralAssetSystem::Variant& ECSProceduralAssetSystem::FindOrMake(
        const VariantKey& key, const std::shared_ptr<const ProcGen::TreeRecipe>& recipe) {

        Variant& variant = m_variants[key];
        if (variant.recipe == recipe) return variant;   // made from this recipe already (even if it came out empty)

        // Well under a millisecond each, but every new variant of a level is made in the same frame.
        ProcGen::GenResult result;
        {
            CRU_PROFILE_SCOPE("Trees: generate");
            const Clock::time_point start = Clock::now();
            const ProcGen::TreeGenerator generator(*recipe);
            result = generator.Generate(key.seed);
            m_cost.generateMs += MsSince(start);
        }
        const std::string name = recipe->name + " #" + std::to_string(key.seed);

        variant.recipe = recipe;
        {
            CRU_PROFILE_SCOPE("Trees: upload");
            const Clock::time_point start = Clock::now();
            variant.nearMesh = ProcGen::UploadedMesh(m_renderer, result.mesh, name);
            variant.farMesh  = ProcGen::UploadedMesh(m_renderer, result.farMesh, name + " far");
            m_cost.uploadMs += MsSince(start);
        }
        variant.bytes = MeshBytes(result.mesh) + MeshBytes(result.farMesh);
        ++m_cost.made;
        variant.collider.reset();
        if (!result.colliders.empty()) variant.collider = result.colliders.front();
        return variant;

    }   // ECSProceduralAssetSystem::FindOrMake()

}   // namespace Crucible
