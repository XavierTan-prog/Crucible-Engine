/*!
 * \file    TreeStages.cpp
 * \author  Jean David Vidal Cruzado (jeandavidvidal.c@digipen.edu)
 * \date    6 December 2026
 * \version 1.0
 *
 * \brief   The trunk, branch and crown stages (see TreeStages.h).
 *
 * \details
 *   Numbers that stay in code (not worth a recipe field yet) are the
 *   named constants below, each with TreeGen's value.
 *
 * \par AI assistance
 *   Drafted with Claude (Anthropic) to the author's design; reviewed and
 *   tested by the author.
 *
 * \par History
 *   - v1.0  first version (TreeGen's rules)
 */
#include "ProcGen/TreeStages.h"

#include <algorithm>
#include <cmath>

namespace Crucible::ProcGen {

    namespace {

        constexpr float kPi = 3.14159265358979f;

        // Branches.
        constexpr int   kBranchSegments  = 2;      // bends per branch
        constexpr float kBranchTipRadius = 0.25f;  // tip radius, x the branch's base radius
        constexpr float kMinBranchLength = 0.1f;   // shorterUp never shrinks a branch below this share

        // Blob crowns (TreeGen's broadleaf).
        constexpr float kBlobAngleJitter = 0.4f;   // radians either way from an even spread round the trunk
        constexpr float kMainBlobRise    = 0.9f;   // metres the main blob sits above the trunk's top
        constexpr float kSideBlobRiseMin = -0.2f;  // side blobs' height above the top, metres
        constexpr float kSideBlobRiseMax = 1.4f;

        // Cone crowns (TreeGen's pine).
        constexpr float kTierSpacing     = 0.85f;  // tiers spread over this share of the crown's span
        constexpr float kTierHeight      = 0.55f;  // the lowest tier's height, share of the span
        constexpr float kTierHeightDrop  = 0.08f;  // each tier this much shorter (share of the span)
        constexpr float kMinTierHeight   = 0.05f;  // ... but never below this share
        constexpr float kTipLean         = 0.15f;  // metres an apex may lean either way

        // Points along a gently bending line: `segments` steps of length / segments, the direction
        // nudged by up to `bend` each step (less upward than sideways). With root > 0 the line first
        // goes that far straight down from `start`, so the stem reaches into the ground.
        std::vector<glm::vec3> BentLine(GenRandom& random, glm::vec3 start, glm::vec3 direction, float length,
                                        int segments, float bend, float root) {
            std::vector<glm::vec3> points;
            points.reserve(static_cast<std::size_t>(segments) + 2u);
            if (root > 0.0f) points.push_back(start - glm::vec3(0.0f, root, 0.0f));
            points.push_back(start);
            glm::vec3 d = glm::normalize(direction);
            for (int i = 0; i < segments; ++i) {
                float const nx = random.Range(-bend, bend), ny = random.Range(-bend, bend), nz = random.Range(-bend, bend);
                d = glm::normalize(d + glm::vec3(nx, ny * 0.3f, nz));
                points.push_back(points.back() + d * (length / static_cast<float>(segments)));
            }
            return points;
        }

        float PolylineLength(std::vector<glm::vec3> const& points) {
            float total = 0.0f;
            for (std::size_t i = 1; i < points.size(); ++i) total += glm::length(points[i] - points[i - 1]);
            return total;
        }

        // A seed for a piece's surface noise, from its stage's stream.
        std::uint64_t NoiseSeed(GenRandom& random) {
            std::uint64_t const high = random.NextU32(), low = random.NextU32();
            return MixBits((high << 32u) | low);
        }

        // ------------------------------------------------------------------------------------ //
        //  Crown strategies

        class NoCrown final : public ICrownStage {
        public:
            void Grow(CrownParams const&, GenRandom&, TreeSkeleton&) const override {}
        };

        // TreeGen's broadleaf: a main blob on the trunk's top and smaller ones round it.
        class BlobCrown final : public ICrownStage {
        public:
            void Grow(CrownParams const& crown, GenRandom& random, TreeSkeleton& skeleton) const override {
                glm::vec3 const top = skeleton.Trunk().points.back();
                int const count = crown.count.Pick(random);
                float const mainSize = crown.radius.Pick(random);
                for (int i = 0; i < count; ++i) {
                    float const angle = 2.0f * kPi * static_cast<float>(i) / static_cast<float>(count) +
                                        random.Range(-kBlobAngleJitter, kBlobAngleJitter);
                    bool const main = i == 0;
                    float const out = main ? 0.0f : crown.spread.Pick(random);
                    float const rise = main ? kMainBlobRise : random.Range(kSideBlobRiseMin, kSideBlobRiseMax);
                    float const size = mainSize * (main ? 1.0f : crown.sideScale.Pick(random));
                    float const squash = crown.squash.Pick(random);

                    CrownPiece piece;
                    piece.kind = CrownPieceKind::Blob;
                    piece.centre = top + glm::vec3(std::cos(angle) * out, rise, std::sin(angle) * out);
                    piece.size = glm::vec3(size, size * squash, size);
                    piece.noiseSeed = NoiseSeed(random);
                    skeleton.crown.push_back(piece);
                }
            }
        };

        // TreeGen's pine: cone tiers up the trunk, each narrower and shorter than the last.
        class ConeCrown final : public ICrownStage {
        public:
            void Grow(CrownParams const& crown, GenRandom& random, TreeSkeleton& skeleton) const override {
                glm::vec3 const top = skeleton.Trunk().points.back();
                int const tiers = crown.count.Pick(random);
                float const base = skeleton.height * crown.start.Pick(random);
                float const span = skeleton.height - base;
                for (int i = 0; i < tiers; ++i) {
                    float const fi = static_cast<float>(i);
                    float const y = base + span * fi / static_cast<float>(tiers) * kTierSpacing;
                    float const h = span * std::max(kMinTierHeight, kTierHeight - kTierHeightDrop * fi);
                    float const r = crown.radius.Pick(random) * std::max(0.05f, 1.0f - crown.shrink * fi);
                    float const leanX = random.Range(-kTipLean, kTipLean), leanZ = random.Range(-kTipLean, kTipLean);

                    CrownPiece piece;
                    piece.kind = CrownPieceKind::Cone;
                    piece.centre = glm::vec3(top.x, y, top.z);
                    piece.size = glm::vec3(r, h, r);
                    piece.tipOffset = glm::vec2(leanX, leanZ);
                    piece.noiseSeed = NoiseSeed(random);
                    skeleton.crown.push_back(piece);
                }
            }
        };

    }   // anonymous namespace

    // ---------------------------------------------------------------------------------------- //

    void GrowTrunk(TrunkParams const& trunk, GenRandom& random, TreeSkeleton& skeleton) {
        skeleton = TreeSkeleton{};
        skeleton.height = trunk.height.Pick(random);
        skeleton.trunkLength = skeleton.height * trunk.visible;

        TreeStem stem;
        stem.points = BentLine(random, glm::vec3(0.0f), glm::vec3(0.0f, 1.0f, 0.0f), skeleton.trunkLength,
                               trunk.segments, trunk.bend, trunk.sink);
        float const radius = trunk.radius.Pick(random);
        std::size_t const n = stem.points.size();
        for (std::size_t i = 0; i < n; ++i)
            stem.radii.push_back(radius * (1.0f - trunk.taper * static_cast<float>(i) / static_cast<float>(n - 1)));
        stem.length = PolylineLength(stem.points);
        stem.noiseSeed = NoiseSeed(random);
        skeleton.stems.push_back(std::move(stem));
    }

    void GrowBranches(BranchParams const& branches, GenRandom& random, TreeSkeleton& skeleton) {
        TreeStem const trunk = skeleton.Trunk();          // a copy: stems grows below
        std::size_t const first = trunk.points.front().y < 0.0f ? 1u : 0u;   // skip the root (below ground)
        std::size_t const last = trunk.points.size() - 1u;
        float const spanCount = static_cast<float>(last - first);   // trunk segments above ground

        int const count = branches.count.Pick(random);
        for (int b = 0; b < count; ++b) {
            float const along = branches.from.Pick(random);                       // 0 ground .. 1 top
            float const at = along * spanCount;
            std::size_t const i0 = std::min(first + static_cast<std::size_t>(at), last - 1u);
            float const t = std::clamp(at - static_cast<float>(i0 - first), 0.0f, 1.0f);
            glm::vec3 const start = glm::mix(trunk.points[i0], trunk.points[i0 + 1u], t);
            float const trunkRadius = glm::mix(trunk.radii[i0], trunk.radii[i0 + 1u], t);

            float const heading = random.Range(0.0f, 2.0f * kPi);
            float const elevation = glm::radians(branches.angle.Pick(random));
            glm::vec3 const direction(std::cos(elevation) * std::cos(heading), std::sin(elevation),
                                      std::cos(elevation) * std::sin(heading));
            float const length = branches.length.Pick(random) * std::max(kMinBranchLength, 1.0f - branches.shorterUp * at);

            TreeStem stem;
            stem.parent = 0;
            stem.points = BentLine(random, start, direction, length, kBranchSegments, branches.bend, 0.0f);
            float const radius = trunkRadius * branches.radius;
            std::size_t const n = stem.points.size();
            for (std::size_t i = 0; i < n; ++i)
                stem.radii.push_back(radius * (1.0f - (1.0f - kBranchTipRadius) * static_cast<float>(i) / static_cast<float>(n - 1)));
            stem.length = PolylineLength(stem.points);
            stem.noiseSeed = NoiseSeed(random);
            skeleton.stems.push_back(std::move(stem));
        }
    }

    ICrownStage const& CrownStageFor(CrownShape shape) {
        static NoCrown const none;
        static BlobCrown const blobs;
        static ConeCrown const cones;
        switch (shape) {
        case CrownShape::Cones: return cones;
        case CrownShape::Blobs: return blobs;
        default:                return none;
        }
    }

}   // namespace Crucible::ProcGen
