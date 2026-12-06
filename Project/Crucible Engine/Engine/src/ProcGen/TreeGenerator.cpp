/*!
 * \file    TreeGenerator.cpp
 * \author  Jean David Vidal Cruzado (jeandavidvidal.c@digipen.edu)
 * \date    6 December 2026
 * \version 1.0
 *
 * \brief   Runs the tree stages and the mesher (see TreeGenerator.h).
 *
 * \par AI assistance
 *   Drafted with Claude (Anthropic) to the author's design; reviewed and
 *   tested by the author.
 *
 * \par History
 *   - v1.0  first version
 */
#include "ProcGen/TreeGenerator.h"

#include <algorithm>
#include <limits>

#include "ProcGen/GenRandom.h"
#include "ProcGen/TreeMesher.h"
#include "ProcGen/TreeStages.h"

namespace Crucible::ProcGen {

    namespace {

        // The stream each step draws from (GenRandom::Fork salts).
        constexpr std::uint32_t kTrunkStream   = 1;
        constexpr std::uint32_t kBranchStream  = 2;
        constexpr std::uint32_t kCrownStream   = 3;
        constexpr std::uint32_t kNearColours   = 4;
        constexpr std::uint32_t kFarColours    = 5;

    }   // anonymous namespace

    TreeSkeleton TreeGenerator::BuildSkeleton(std::uint32_t seed) const {
        GenRandom const variant(MakeSeed(m_recipe.name, seed));
        TreeSkeleton skeleton;
        GenRandom trunk = variant.Fork(kTrunkStream);
        GrowTrunk(m_recipe.trunk, trunk, skeleton);
        GenRandom branches = variant.Fork(kBranchStream);
        GrowBranches(m_recipe.branches, branches, skeleton);
        GenRandom crown = variant.Fork(kCrownStream);
        CrownStageFor(m_recipe.crown.shape).Grow(m_recipe.crown, crown, skeleton);
        return skeleton;
    }

    GenResult TreeGenerator::Generate(std::uint32_t seed) const {
        GenResult result;
        if (m_recipe.crown.attach == CrownAttach::BranchTips)
            result.warnings.push_back("crown.attach \"branchTips\" isn't built yet: the crown grows on the trunk's top");

        TreeSkeleton const skeleton = BuildSkeleton(seed);
        GenRandom const variant(MakeSeed(m_recipe.name, seed));
        GenRandom nearColours = variant.Fork(kNearColours);
        GenRandom farColours = variant.Fork(kFarColours);
        result.mesh = MeshTree(skeleton, m_recipe, MeshDetail::Near, nearColours);
        result.farMesh = MeshTree(skeleton, m_recipe, MeshDetail::Far, farColours);

        // Bounds (the near mesh holds everything the far one does).
        glm::vec3 lo(std::numeric_limits<float>::max()), hi(std::numeric_limits<float>::lowest());
        for (glm::vec3 const& p : result.mesh.positions) { lo = glm::min(lo, p); hi = glm::max(hi, p); }
        if (!result.mesh.Empty()) { result.boundsMin = lo; result.boundsMax = hi; }

        // Collider: a capsule round the visible trunk, at least as tall as it is wide.
        if (m_recipe.collider == ColliderMode::Auto) {
            TreeStem const& trunk = skeleton.Trunk();
            std::size_t const ground = trunk.points.front().y < 0.0f ? 1u : 0u;
            GenCapsule capsule;
            capsule.radius = trunk.radii[ground];
            capsule.height = std::max(skeleton.trunkLength, capsule.radius * 2.0f);
            capsule.centre = glm::vec3(trunk.points[ground].x, capsule.height * 0.5f, trunk.points[ground].z);
            result.colliders.push_back(capsule);
        }

        std::size_t const triangles = result.mesh.TriangleCount();
        if (m_recipe.maxTriangles > 0 && triangles > static_cast<std::size_t>(m_recipe.maxTriangles))
            result.warnings.push_back(m_recipe.name + " seed " + std::to_string(seed) + ": " + std::to_string(triangles) +
                                      " triangles, over the recipe's budget of " + std::to_string(m_recipe.maxTriangles));
        return result;
    }

}   // namespace Crucible::ProcGen
