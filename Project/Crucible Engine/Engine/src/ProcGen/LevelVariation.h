/*!
 * \file    LevelVariation.h
 * \author  Jean David Vidal Cruzado (jeandavidvidal.c@digipen.edu)
 * \date    28 December 2026
 * \version 1.0
 *
 * \brief   How the running level varies its generated assets (a seed and a
 *          limit on variants), and what making them cost.
 *
 * \details
 *   Scripts set the variation (C# ProceduralAssets) before they spawn trees;
 *   ECSProceduralAssetSystem reads it when it picks the variant of a
 *   ProceduralModel whose own seed is 0, and writes the cost back.
 *
 *   One set for the engine, not per entity: it belongs to the level being
 *   played. Stop puts it back to the defaults (Core), so the Edit view does
 *   not keep the last Play's choices. Main thread only.
 *
 * \par AI assistance
 *   Drafted with Claude (Anthropic) to the author's design; reviewed and
 *   tested by the author.
 *
 * \par History
 *   - v1.0  first version
 */
#pragma once

#include <cstddef>
#include <cstdint>

#include "EngineExport.h"

namespace Crucible::ProcGen {

    struct VariantParams;

    /// What the level asks for.
    struct LevelVariation {
        std::uint32_t levelSeed   = 0;   //!< the map's seed; 0 = none (every level picks alike)
        int           maxVariants = 0;   //!< most variants one recipe may use in the level; 0 = no limit
    };

    /// What the generated assets cost (for scripts; the Console gets the same numbers).
    struct GenerationStats {
        std::uint32_t variants   = 0;      //!< different meshes in use now
        std::uint32_t entities   = 0;      //!< entities drawing them now
        std::size_t   meshBytes  = 0;      //!< GPU memory of those meshes, near and far
        double        generateMs = 0.0;    //!< the latest batch made: generating (CPU)
        double        uploadMs   = 0.0;    //!< the latest batch made: creating the GPU meshes (CPU side)
    };

    /// The level's variation, to read or change.
    ENGINE_API LevelVariation& CurrentVariation();

    /// The cost so far. Written by ECSProceduralAssetSystem.
    ENGINE_API GenerationStats& CurrentStats();

    /// Both back to their defaults (Stop).
    ENGINE_API void ResetLevel();

    /*!
     * \brief  The seed of the variant that stands at a place.
     * \param  variants  the recipe's: its approved seeds, or "random variants"
     * \param  level     the level's seed and limit
     * \param  placeHash a hash of where the asset stands
     * \details Approved seeds: one of them; with a limit, the level seed picks which
     *          few the level uses. Random variants: seeds made from the level seed,
     *          so another level grows other shapes. The same inputs always give the
     *          same seed. Never 0.
     */
    ENGINE_API std::uint32_t PickSeed(VariantParams const& variants, LevelVariation const& level, std::uint32_t placeHash);

}   // namespace Crucible::ProcGen
