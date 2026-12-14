/*!
 * \file    ProcGenComponents.h
 * \author  Jean David Vidal Cruzado (jeandavidvidal.c@digipen.edu)
 * \date    8 December 2026
 * \version 1.0
 *
 * \brief   ProceduralModel: an entity drawn as a generated environment
 *          asset (a tree, for now) made from a recipe and a seed.
 *
 * \details
 *   A tree entity is: Transform + ProceduralModel + MeshRenderer, plus a
 *   Collider if the mech should bump into it. ECSProceduralAssetSystem does
 *   the rest:
 *     - generates the tree (ProcGen::TreeGenerator) and puts its mesh on the
 *       MeshRenderer - shared: every tree with the same recipe and seed
 *       draws the same mesh;
 *     - fits the Collider to the trunk (a capsule), when fitCollider is on;
 *     - rebuilds when the recipe file changes (saving it in the Asset
 *       Generator updates the open scene).
 *
 *   Saved in the scene: the recipe (its .meta GUID, so renaming the file
 *   does not break scenes), the seed and fitCollider. The mesh is made at
 *   load, never saved.
 *
 *   seed 0 = automatic: one of the recipe's approved seeds (or, with
 *   "random variants" on, any seed), picked from where the tree stands, so
 *   it is the same on every load and on every peer.
 *
 * \par AI assistance
 *   Drafted with Claude (Anthropic) to the author's design; reviewed and
 *   tested by the author.
 *
 * \par History
 *   - v1.0  phase 3a: recipe, seed, fitCollider
 */
#pragma once

#include <cstdint>

#include "ECS/Components/ComponentKind.h"

namespace Crucible {

    struct ProceduralModel {

        // --- saved, set in the Inspector ------------------------------------ //
        std::uint64_t recipeAsset = 0;      //!< the recipe's asset id (its .meta GUID); 0 = none, nothing drawn
        int           seed        = 0;      //!< 0 = automatic (see the file comment); otherwise this exact variant
        bool          fitCollider = true;   //!< size the entity's Collider (if it has one) to the trunk capsule

    };  // PROCEDURALMODEL STRUCT

    CRUCIBLE_COMPONENT(ProceduralModel, ProceduralModel)

}   // namespace Crucible
