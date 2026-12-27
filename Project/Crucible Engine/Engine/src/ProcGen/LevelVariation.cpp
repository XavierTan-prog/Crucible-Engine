/*!
 * \file    LevelVariation.cpp
 * \author  Jean David Vidal Cruzado (jeandavidvidal.c@digipen.edu)
 * \date    28 December 2026
 * \version 1.0
 *
 * \brief   Implementation of LevelVariation.h.
 *
 * \par AI assistance
 *   Drafted with Claude (Anthropic) to the author's design; reviewed and
 *   tested by the author.
 *
 * \par History
 *   - v1.0  first version
 */
#include "ProcGen/LevelVariation.h"

#include <algorithm>

#include "ProcGen/TreeRecipe.h"   // VariantParams

namespace Crucible::ProcGen {

    namespace {

        LevelVariation  s_variation;
        GenerationStats s_stats;

        // Spreads a number over all 32 bits (MurmurHash3's finaliser).
        std::uint32_t Mix(std::uint32_t h) {
            h ^= h >> 16; h *= 0x85EBCA6Bu;
            h ^= h >> 13; h *= 0xC2B2AE35u;
            h ^= h >> 16;
            return h;
        }

    }   // ANONYMOUS NAMESPACE

    LevelVariation&  CurrentVariation() { return s_variation; }
    GenerationStats& CurrentStats()     { return s_stats; }

    void ResetLevel() {
        s_variation = {};
        s_stats     = {};
    }

    std::uint32_t PickSeed(VariantParams const& variants, LevelVariation const& level, std::uint32_t placeHash) {

        std::size_t const wanted = variants.useRandom ? static_cast<std::size_t>((std::max)(variants.randomCount, 1))
                                                      : variants.approvedSeeds.size();
        if (wanted == 0) return 1u;   // nothing approved yet

        std::size_t const used = level.maxVariants > 0 ? (std::min)(wanted, static_cast<std::size_t>(level.maxVariants)) : wanted;
        std::uint32_t const place = level.levelSeed != 0 ? Mix(placeHash ^ level.levelSeed) : placeHash;
        std::size_t const slot = place % used;

        if (variants.useRandom) {
            if (level.levelSeed == 0) return static_cast<std::uint32_t>(1 + slot);
            // Kept within a positive int, so a seed can be typed into the Inspector to see it again.
            return 1u + Mix(level.levelSeed + static_cast<std::uint32_t>(slot) * 0x9E3779B9u) % 0x7FFFFFFEu;
        }

        // The level uses `used` approved seeds in a row, starting where its seed says.
        std::size_t const first = level.levelSeed != 0 ? Mix(level.levelSeed) % wanted : 0;
        return variants.approvedSeeds[(first + slot) % wanted];
    }

}   // namespace Crucible::ProcGen
