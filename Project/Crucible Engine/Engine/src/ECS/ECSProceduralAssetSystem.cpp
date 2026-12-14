/*!
 * \file    ECSProceduralAssetSystem.cpp
 * \author  Jean David Vidal Cruzado (jeandavidvidal.c@digipen.edu)
 * \date    8 December 2026
 * \version 1.1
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
 */
#include "ECS/ECSProceduralAssetSystem.h"

#include <cmath>
#include <string>
#include <utility>

#include "Diagnostics/Logger.h"
#include "ECS/World.h"
#include "Graphics/RenderExtractSystem.h"
#include "Graphics/RenderSystem.h"
#include "Physics/PhysicsComponents.h"   // Collider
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

    bool SameVec(const Math::vec3& a, const Math::vec3& b) { return a.x == b.x && a.y == b.y && a.z == b.z; }

}   // ANONYMOUS NAMESPACE

namespace Crucible {

    std::uint32_t ECSProceduralAssetSystem::AutoSeed(const ProcGen::TreeRecipe& recipe, const Math::vec3& position) {

        // The cell on a 1 m grid, across the ground (height ignored): small nudges keep the look.
        const std::uint32_t hash = HashCell(static_cast<std::int32_t>(std::floor(position.x)),
                                            static_cast<std::int32_t>(std::floor(position.z)));
        const ProcGen::VariantParams& variants = recipe.variants;
        if (variants.useRandom) {
            // A few variants, not one per tree: every tree is a mesh of its own otherwise.
            // (Phase 3c mixes in the level seed, so each level gets its own set.)
            const std::uint32_t count = static_cast<std::uint32_t>(variants.randomCount > 0 ? variants.randomCount : 1);
            return 1u + hash % count;
        }
        if (variants.approvedSeeds.empty()) return 1u;
        return variants.approvedSeeds[hash % variants.approvedSeeds.size()];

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

    }   // ECSProceduralAssetSystem::Update()

    void ECSProceduralAssetSystem::Shutdown() noexcept {

        m_variants.clear();   // frees every mesh (UploadedMesh)
        m_records.clear();
        m_query.reset();

    }   // ECSProceduralAssetSystem::Shutdown()

    // The variant for `key`: generated the first time it is asked for, and again when
    // its recipe was reloaded (a new object from the ResourceManager).
    ECSProceduralAssetSystem::Variant& ECSProceduralAssetSystem::FindOrMake(
        const VariantKey& key, const std::shared_ptr<const ProcGen::TreeRecipe>& recipe) {

        Variant& variant = m_variants[key];
        if (variant.recipe == recipe) return variant;   // made from this recipe already (even if it came out empty)

        // A tree takes a few milliseconds: fine on load and on a recipe save, not every frame.
        const ProcGen::TreeGenerator generator(*recipe);
        const ProcGen::GenResult result = generator.Generate(key.seed);
        const std::string name = recipe->name + " #" + std::to_string(key.seed);

        variant.recipe   = recipe;
        variant.nearMesh = ProcGen::UploadedMesh(m_renderer, result.mesh, name);
        variant.farMesh  = ProcGen::UploadedMesh(m_renderer, result.farMesh, name + " far");
        variant.collider.reset();
        if (!result.colliders.empty()) variant.collider = result.colliders.front();
        return variant;

    }   // ECSProceduralAssetSystem::FindOrMake()

}   // namespace Crucible
