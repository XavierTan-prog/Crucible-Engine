/*!
 * \file    TreeMesher.h
 * \author  Jean David Vidal Cruzado (jeandavidvidal.c@digipen.edu)
 * \date    6 December 2026
 * \version 1.1
 *
 * \brief   Turns a tree skeleton into a flat-shaded, vertex-coloured mesh,
 *          at near or far detail.
 *
 * \details
 *   Stems become tapered tubes (rings of `sides` points along their
 *   points, capped at the tip), blob pieces become lumpy icospheres with
 *   a flattened underside, cone pieces become ragged cones with a
 *   darker underside. Every face takes a colour from the recipe's
 *   palette, nudged a little, so the facets read without a texture;
 *   faces turned down are darkened (a cheap self-shadow), and burnt
 *   trees get a share of glowing bark faces.
 *
 *   Far detail meshes the same skeleton with less: fewer trunk rings and
 *   sides, only the longest branches, only the largest crown pieces,
 *   coarser blobs and cones (the recipe's "far" section). So the far
 *   version is always the same tree, just simpler.
 *
 *   Shape noise (ring wobble, lumps, ragged rims) comes from each piece's
 *   own seed; colours come from the stream passed in.
 *
 * \par AI assistance
 *   Drafted with Claude (Anthropic) to the author's design; reviewed and
 *   tested by the author.
 *
 * \par History
 *   - v1.0  first version (TreeGen's frustum_chain, blob, ragged_cone)
 *   - v1.1  exported from Engine.dll (ENGINE_API)
 */
#pragma once

#include "EngineExport.h"
#include "ProcGen/GenMesh.h"
#include "ProcGen/GenRandom.h"
#include "ProcGen/TreeRecipe.h"
#include "ProcGen/TreeSkeleton.h"

namespace Crucible::ProcGen {

    /// How much of the skeleton the mesher builds.
    enum class MeshDetail {
        Near,   //!< everything, at the recipe's own sides and counts
        Far,    //!< the recipe's "far" section: fewer pieces of the same tree
    };

    /*!
     * \brief  The mesh for a skeleton.
     * \param  skeleton  what the stages grew
     * \param  recipe    sides, counts and colours
     * \param  detail    near or far
     * \param  colours   the random stream face colours are picked from
     */
    ENGINE_API GenMesh MeshTree(TreeSkeleton const& skeleton, TreeRecipe const& recipe, MeshDetail detail, GenRandom& colours);

}   // namespace Crucible::ProcGen
