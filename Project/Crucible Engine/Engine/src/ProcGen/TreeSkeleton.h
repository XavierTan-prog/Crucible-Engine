/*!
 * \file    TreeSkeleton.h
 * \author  Jean David Vidal Cruzado (jeandavidvidal.c@digipen.edu)
 * \date    6 December 2026
 * \version 1.0
 *
 * \brief   A tree's shape before it has triangles: the stems (trunk and
 *          branches) and where the crown's pieces go.
 *
 * \details
 *   The stages (TreeStages.h) write the skeleton; the mesher
 *   (TreeMesher.h) turns it into triangles. Keeping the two apart means:
 *     - the far version is the same skeleton meshed with fewer pieces, so
 *       it is always the same tree;
 *     - the collider comes from the trunk's real size;
 *     - a different branching algorithm is a different stage, with no
 *       change to the mesher.
 *
 *   Each stem and crown piece carries its own seed for the small surface
 *   noise the mesher adds (ring wobble, blob lumps, ragged rims), so that
 *   noise doesn't depend on the order pieces are meshed in.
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
#include <vector>

#include <glm/glm.hpp>

namespace Crucible::ProcGen {

    /// A trunk or branch: a bending line of points, with the tube's radius at each.
    struct TreeStem {
        std::vector<glm::vec3> points;    //!< from the root end to the tip
        std::vector<float>     radii;     //!< one per point
        int                    parent = -1;   //!< index of the stem it grows from (-1: the trunk)
        float                  length = 0.0f; //!< along the points
        std::uint64_t          noiseSeed = 0; //!< the mesher's surface noise for this stem
    };

    /// What a crown piece is.
    enum class CrownPieceKind {
        Blob,   //!< a lumpy icosphere (broadleaf)
        Cone,   //!< a ragged cone tier (pine)
    };

    /// One piece of foliage.
    struct CrownPiece {
        CrownPieceKind kind = CrownPieceKind::Blob;
        glm::vec3      centre{ 0.0f };   //!< blob: its middle; cone: the middle of its base
        glm::vec3      size{ 1.0f };     //!< blob: half-extents (x, y, z); cone: (radius, height, radius)
        glm::vec2      tipOffset{ 0.0f };//!< cone: how far its apex leans (x, z)
        std::uint64_t  noiseSeed = 0;    //!< the mesher's surface noise for this piece

        /// Roughly how much it fills: the far version keeps the largest pieces.
        float Volume() const { return size.x * size.y * size.z; }
    };

    /// A whole tree's shape.
    struct TreeSkeleton {
        std::vector<TreeStem>   stems;     //!< stems[0] is the trunk
        std::vector<CrownPiece> crown;
        float height = 0.0f;               //!< the whole tree's height (the recipe's trunk.height pick)
        float trunkLength = 0.0f;          //!< the visible trunk's length (height x visible)

        /// The trunk (stems[0]); only valid once the trunk stage has run.
        TreeStem const& Trunk() const { return stems.front(); }
    };

}   // namespace Crucible::ProcGen
