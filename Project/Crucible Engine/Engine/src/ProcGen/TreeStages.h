/*!
 * \file    TreeStages.h
 * \author  Jean David Vidal Cruzado (jeandavidvidal.c@digipen.edu)
 * \date    6 December 2026
 * \version 1.1
 *
 * \brief   The parts of a tree, each a stage that adds to the skeleton:
 *          trunk (part 1), branches (part 2), then the crown.
 *
 * \details
 *   The generator runs them in order, each with its own random stream
 *   (GenRandom::Fork), so changing how much one stage draws leaves the
 *   others' numbers alone.
 *
 *   Trunk and branches are plain functions: there is one way to grow
 *   each for now. The crown is a strategy (ICrownStage) picked by the
 *   recipe's crown.shape: cones, blobs or none. A new crown (fronds,
 *   needles) is one new class plus one line in CrownStageFor.
 *
 *   Ported from TreeGen (Tools/TreeGen/treegen.py): bent_line +
 *   frustum radii (trunk), the dead tree's branches, make_tree's pine
 *   tiers (cones) and broadleaf blobs. Same rules and ranges; not the
 *   same random numbers (numpy's generator vs GenRandom), so seed 4 is a
 *   different tree here than in TreeGen.
 *
 * \par AI assistance
 *   Drafted with Claude (Anthropic) to the author's design; reviewed and
 *   tested by the author.
 *
 * \par History
 *   - v1.0  first version (TreeGen's rules)
 *   - v1.1  exported from Engine.dll (ENGINE_API)
 */
#pragma once

#include "EngineExport.h"
#include "ProcGen/GenRandom.h"
#include "ProcGen/TreeRecipe.h"
#include "ProcGen/TreeSkeleton.h"

namespace Crucible::ProcGen {

    /// Part 1: picks the tree's height and grows the trunk as stems[0] (clears the skeleton first).
    ENGINE_API void GrowTrunk(TrunkParams const& trunk, GenRandom& random, TreeSkeleton& skeleton);

    /// Part 2: grows branches off the trunk (stems[1..]). Needs the trunk.
    ENGINE_API void GrowBranches(BranchParams const& branches, GenRandom& random, TreeSkeleton& skeleton);

    /// The crown: one strategy per CrownShape (see the file comment).
    class ENGINE_API ICrownStage {
    public:
        virtual ~ICrownStage() = default;
        /// Adds this crown's pieces to `skeleton.crown`. Needs the trunk (and branches, for branch tips).
        virtual void Grow(CrownParams const& crown, GenRandom& random, TreeSkeleton& skeleton) const = 0;
    };

    /// The crown stage for a shape (shared, stateless instances: nothing to free).
    ENGINE_API ICrownStage const& CrownStageFor(CrownShape shape);

}   // namespace Crucible::ProcGen
