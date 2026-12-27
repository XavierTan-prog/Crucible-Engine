/*!
 * \file    ECSProceduralAssetSystem.h
 * \author  Jean David Vidal Cruzado (jeandavidvidal.c@digipen.edu)
 * \date    8 December 2026
 * \version 1.1
 *
 * \brief   Draws every ProceduralModel: generates its tree from the recipe
 *          and seed, puts the mesh on its MeshRenderer and fits its Collider.
 *
 * \details
 *   ECSTerrainSystem's pattern, with one difference: meshes are SHARED. A
 *   level with 200 trees made from 6 approved seeds holds 6 meshes, one per
 *   (recipe, seed), generated the first frame something asks for them and
 *   freed the first frame nothing does.
 *
 *   Each frame, per ProceduralModel entity:
 *     - the recipe comes from ResourceManager::GetTreeRecipe (cached there);
 *       a recipe file that changed on disk comes back as a new object, so a
 *       pointer compare spots it and the variant is generated again;
 *     - the seed: ProceduralModel::seed, or picked from where the tree
 *       stands (see AutoSeed);
 *     - MeshRenderer::mesh is set every frame (anything that copies the
 *       MeshRenderer, a scene reload or an undo, brings back an old handle);
 *     - with fitCollider, an entity's Collider becomes the trunk capsule
 *       (written only when it differs, so physics rebuilds the body once).
 *
 *   Runs in Edit too, so trees show in the Scene view as soon as a recipe is
 *   picked. A mesh or model asset on the same MeshRenderer (a new one starts
 *   as a Cube) would be drawn instead, so it is cleared, with a console note.
 *
 * \par AI assistance
 *   Drafted with Claude (Anthropic) to the author's design; reviewed and
 *   tested by the author.
 *
 * \par History
 *   - v1.0  phase 3a: shared meshes, auto seed, collider fitting, hot reload
 *   - v1.1  a mesh or model asset on the MeshRenderer is cleared, not warned about
 *   - v1.2  phase 3c: measures itself (LoadCost): profiler scopes, and a log line when trees are made
 *   - v1.3  trees with no material of their own are drawn matte (the default material is metallic)
 *   - v1.4  the level's seed and variant limit (ProcGen/LevelVariation.h, set by scripts) steer AutoSeed
 */
#pragma once

#include <cstddef>
#include <cstdint>
#include <functional>
#include <memory>
#include <optional>
#include <unordered_map>

#include "ECS/Components/Components.h"   // Transform, MeshRenderer
#include "ECS/Systems/IECSSystems.h"
#include "ECS/Systems/Query.h"
#include "EngineExport.h"
#include "ProcGen/GenMesh.h"             // GenCapsule
#include "ProcGen/GenMeshUpload.h"       // UploadedMesh
#include "ProcGen/ProcGenComponents.h"   // ProceduralModel

namespace Crucible {

    class Renderer;
    class ResourceManager;
    namespace ProcGen { struct TreeRecipe; }

#ifdef _MSC_VER
#pragma warning(push)
#pragma warning(disable : 4251)   // STL members in an exported class; Engine.dll and its clients share one toolchain
#endif

    class ENGINE_API ECSProceduralAssetSystem final : public IECSSystem {

    public:

        ECSProceduralAssetSystem(Renderer& renderer, ResourceManager& resources)
            : m_renderer(renderer), m_resources(resources) {}

        // Spelled out: an exported class gets every implicit member compiled,
        // and it owns meshes, so a copy would free them twice.
        ECSProceduralAssetSystem(const ECSProceduralAssetSystem&)            = delete;
        ECSProceduralAssetSystem& operator=(const ECSProceduralAssetSystem&) = delete;

        /*!
         * \brief  The seed a ProceduralModel with seed 0 uses, standing at `position`.
         * \details ProcGen::PickSeed, with the running level's seed and variant limit and a
         *          hash of the position on a 1 m grid (so nudging a tree a few centimetres
         *          keeps its look).
         */
        static std::uint32_t AutoSeed(const ProcGen::TreeRecipe& recipe, const Math::vec3& position);

        // --- IECSSystem ---------------------------------------------------- //

        // Before RenderExtractSystem in PreRender: the mesh handle must be on the
        // MeshRenderer before this frame's draws are collected.
        SystemStage Stage() const override { return SystemStage::PreRender; }

        void Describe(SystemDesc& desc) const override;
        void Update(World& world, SystemContext& ctx) override;
        void Shutdown() noexcept override;   // frees every generated mesh

    private:

        /// One generated variant, shared by every entity showing it.
        struct Variant {
            std::shared_ptr<const ProcGen::TreeRecipe> recipe;    // what it was made from (a reload makes a new one)
            ProcGen::UploadedMesh                      nearMesh;
            ProcGen::UploadedMesh                      farMesh;   // for phase 3b (near/far switching)
            std::optional<ProcGen::GenCapsule>         collider;  // the trunk; none when the recipe asks for none
            std::uint64_t                              seenFrame = 0;
            std::size_t                                bytes     = 0;   // vertices + indices of both meshes
        };

        /// What making this frame's new variants cost, for the log line in Update.
        struct LoadCost {
            std::uint32_t made       = 0;      // variants made this frame
            double        generateMs = 0.0;    // TreeGenerator (CPU)
            double        uploadMs   = 0.0;    // creating the two GPU meshes and queueing their copies (CPU side)
        };

        /// Per entity: which entity it is, and when it was last seen.
        struct Record {
            std::uint32_t generation  = 0;
            std::uint64_t seenFrame   = 0;
        };

        /// Which variant: the recipe asset and the seed.
        struct VariantKey {
            std::uint64_t recipeAsset = 0;
            std::uint32_t seed        = 0;
            bool operator==(const VariantKey&) const = default;
        };
        struct VariantKeyHash {
            std::size_t operator()(const VariantKey& key) const noexcept {
                return std::hash<std::uint64_t>{}(key.recipeAsset ^ (static_cast<std::uint64_t>(key.seed) * 0x9E3779B97F4A7C15ull));
            }
        };

        using ModelQuery = Query<const ProceduralModel, const Transform, MeshRenderer>;

        // The variant for `key`, generated now if it is new or its recipe was reloaded.
        Variant& FindOrMake(const VariantKey& key, const std::shared_ptr<const ProcGen::TreeRecipe>& recipe);

        Renderer&                                   m_renderer;
        ResourceManager&                            m_resources;
        std::optional<ModelQuery>                   m_query;
        std::unordered_map<VariantKey, Variant, VariantKeyHash> m_variants;
        std::unordered_map<std::uint32_t, Record>   m_records;    // by Entity::index
        std::uint64_t                               m_frame = 0;
        MaterialHandle                              m_matte;      // for trees with no material picked
        LoadCost                                    m_cost;       // reset at the start of every Update

    };  // ECSPROCEDURALASSETSYSTEM CLASS

#ifdef _MSC_VER
#pragma warning(pop)
#endif

}   // namespace Crucible
