/*!
 * \file    GenRandom.h
 * \author  Jean David Vidal Cruzado (jeandavidvidal.c@digipen.edu)
 * \date    6 December 2026
 * \version 1.0
 *
 * \brief   Seeded random numbers for procedural generation: the same seed
 *          gives the same numbers on every machine and compiler.
 *
 * \details
 *   GenRandom is PCG32 (M. O'Neill, "PCG: A Family of Simple Fast
 *   Space-Efficient Statistically Good Algorithms for Random Number
 *   Generation", 2014): 64 bits of state, 32-bit output (XSH RR).
 *
 *   Why not std::mt19937 + std::uniform_real_distribution: the standard
 *   fixes the engine's output but not the distributions', so MSVC and GCC
 *   can turn one seed into different values - a different tree on each
 *   player's machine. Every conversion here (to [0, 1), to a range, to an
 *   integer) is our own code, so the output is fixed everywhere.
 *
 *   Streams: Fork(salt) makes an independent child generator from this
 *   one's seed and the salt alone, however many numbers this one has
 *   already given. Each generation stage takes its own fork (trunk,
 *   branches, crown, colours), so changing how many numbers one stage
 *   draws (e.g. more branches) leaves the other stages' numbers as they
 *   were: an approved seed keeps its trunk and crown while a recipe is
 *   tuned.
 *
 *   MakeSeed(recipe name, seed) mixes a recipe's name into a variant's
 *   seed, so Pine #4 and Broadleaf #4 don't share their numbers.
 *
 *   Plain value type: copying a GenRandom copies its position.
 *
 * \par AI assistance
 *   Drafted with Claude (Anthropic) to the author's design; reviewed and
 *   tested by the author.
 *
 * \par History
 *   - v1.0  first version
 */
#pragma once

#include <cstdint>
#include <string_view>

namespace Crucible::ProcGen {

    /// SplitMix64 finaliser: spreads the bits of a 64-bit value (used to derive seeds).
    constexpr std::uint64_t MixBits(std::uint64_t value) {
        value += 0x9E3779B97F4A7C15ull;
        value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9ull;
        value = (value ^ (value >> 27)) * 0x94D049BB133111EBull;
        return value ^ (value >> 31);
    }

    /// The seed for one variant of a recipe: the recipe's name (FNV-1a) mixed with the variant's seed.
    constexpr std::uint64_t MakeSeed(std::string_view recipeName, std::uint32_t seed) {
        std::uint64_t hash = 0xCBF29CE484222325ull;               // FNV-1a 64-bit offset basis
        for (char c : recipeName) {
            hash ^= static_cast<std::uint8_t>(c);
            hash *= 0x100000001B3ull;                             // FNV-1a 64-bit prime
        }
        return MixBits(hash ^ seed);
    }

    /// Seeded PCG32 generator with platform-independent conversions (see the file comment).
    class GenRandom {
    public:
        /// A generator for `seed`; `stream` picks one of 2^63 independent sequences for that seed.
        explicit GenRandom(std::uint64_t seed, std::uint64_t stream = 0)
            : m_seed(seed), m_stream(stream), m_increment((stream << 1u) | 1u) {
            NextU32();
            m_state += seed;
            NextU32();
        }

        /// The next 32 random bits.
        std::uint32_t NextU32() {
            std::uint64_t const old = m_state;
            m_state = old * 6364136223846793005ull + m_increment;
            auto const shifted = static_cast<std::uint32_t>(((old >> 18u) ^ old) >> 27u);
            auto const rotate = static_cast<std::uint32_t>(old >> 59u);
            return (shifted >> rotate) | (shifted << ((0u - rotate) & 31u));
        }

        /// A float in [0, 1): 24 random bits, so every value is exact and 1 is never reached.
        float Next01() { return static_cast<float>(NextU32() >> 8u) * (1.0f / 16777216.0f); }

        /// A float in [min, max) (min when the two are equal).
        float Range(float min, float max) { return min + (max - min) * Next01(); }

        /// An integer in [min, maxInclusive], without modulo bias (the two are swapped if reversed).
        int RangeInt(int min, int maxInclusive) {
            if (maxInclusive < min) { int const t = min; min = maxInclusive; maxInclusive = t; }
            auto const span = static_cast<std::uint32_t>(static_cast<std::int64_t>(maxInclusive) - min + 1);
            if (span == 0u) return static_cast<int>(NextU32());   // the whole int range
            std::uint32_t const threshold = (0u - span) % span;   // rejects the uneven top slice
            for (;;) {
                std::uint32_t const r = NextU32();
                if (r >= threshold) return static_cast<int>(static_cast<std::int64_t>(min) + r % span);
            }
        }

        /// True with probability `chance` (0..1).
        bool Chance(float chance) { return Next01() < chance; }

        /// An independent generator from this one's seed and `salt` only (not from its position).
        GenRandom Fork(std::uint32_t salt) const {
            std::uint64_t const salted = MixBits(m_seed ^ (static_cast<std::uint64_t>(salt) * 0x9E3779B97F4A7C15ull));
            return GenRandom(salted, MixBits(m_stream + salt));
        }

        /// The seed this generator was made with.
        std::uint64_t Seed() const { return m_seed; }

    private:
        std::uint64_t m_seed;        //!< as constructed (Fork starts from it)
        std::uint64_t m_stream;      //!< as constructed (Fork starts from it)
        std::uint64_t m_increment;   //!< PCG's odd increment, from the stream
        std::uint64_t m_state = 0;   //!< PCG's state
    };

}   // namespace Crucible::ProcGen
