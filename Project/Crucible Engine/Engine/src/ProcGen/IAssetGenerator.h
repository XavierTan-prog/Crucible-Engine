/*!
 * \file    IAssetGenerator.h
 * \author  Jean David Vidal Cruzado (jeandavidvidal.c@digipen.edu)
 * \date    6 December 2026
 * \version 1.1
 *
 * \brief   The one interface every environment asset generator implements
 *          (trees now; rocks, ruins later).
 *
 * \details
 *   This is the system's single inheritance layer. The engine (the ECS
 *   system, the editor's generator panel, the bake tool) works with an
 *   IAssetGenerator and never needs to know which kind it has: adding a
 *   new asset type is a new generator class, with no change to them.
 *
 *   Below this layer there is no inheritance per species: a generator
 *   owns a recipe (data, e.g. TreeRecipe) and builds every variant from
 *   it, so Pine and Broadleaf are two recipes for one TreeGenerator.
 *
 *   Generate(seed) must be deterministic: the same recipe and seed give
 *   the same result on every machine (GenRandom).
 *
 * \par AI assistance
 *   Drafted with Claude (Anthropic) to the author's design; reviewed and
 *   tested by the author.
 *
 * \par History
 *   - v1.0  first version
 *   - v1.1  ENGINE_API (TreeGenerator, exported, derives from it)
 */
#pragma once

#include <cstdint>
#include <string_view>

#include "EngineExport.h"
#include "ProcGen/GenMesh.h"

namespace Crucible::ProcGen {

    /// An environment asset generator: one recipe in, any number of seeded variants out.
    class ENGINE_API IAssetGenerator {
    public:
        virtual ~IAssetGenerator() = default;

        /// Builds variant `seed` of this generator's recipe (deterministic).
        virtual GenResult Generate(std::uint32_t seed) const = 0;

        /// The kind of asset, as recipe files name it in "generator" (e.g. "Tree").
        virtual std::string_view Kind() const = 0;

        /// The recipe's name (e.g. "Pine"), mixed into every variant's seed.
        virtual std::string_view RecipeName() const = 0;

    protected:
        IAssetGenerator() = default;
        IAssetGenerator(IAssetGenerator const&) = default;
        IAssetGenerator(IAssetGenerator&&) = default;
        IAssetGenerator& operator=(IAssetGenerator const&) = default;
        IAssetGenerator& operator=(IAssetGenerator&&) = default;
    };

}   // namespace Crucible::ProcGen
