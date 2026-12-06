/*!
 * \file    GenMesh.h
 * \author  Jean David Vidal Cruzado (jeandavidvidal.c@digipen.edu)
 * \date    6 December 2026
 * \version 1.0
 *
 * \brief   What a generator hands back: a flat-shaded, vertex-coloured
 *          mesh on the CPU, its far version, colliders and bounds.
 *
 * \details
 *   GenMesh is deliberately not the renderer's MeshData: that type comes
 *   with the Vulkan headers, and the generator core is meant to build and
 *   be tested without the renderer. The ECS layer converts a GenMesh into
 *   a MeshData in one step when it uploads it.
 *
 *   Flat shading: every triangle has its own three vertices, all with the
 *   triangle's face normal and colour, so the facets read without a
 *   texture (the low-poly look). Indices are therefore 0, 1, 2, 3, ...;
 *   they are kept so the converter doesn't need a special case.
 *
 *   Space: metres, +Y up, the asset's base at the origin.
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
#include <initializer_list>
#include <string>
#include <vector>

#include <glm/glm.hpp>

namespace Crucible::ProcGen {

    /// A flat-shaded, vertex-coloured triangle mesh on the CPU (see the file comment).
    struct GenMesh {
        std::vector<glm::vec3>     positions;   //!< three per triangle
        std::vector<glm::vec3>     normals;     //!< the triangle's face normal, on each of its vertices
        std::vector<glm::vec3>     colours;     //!< linear RGB, the triangle's colour on each of its vertices
        std::vector<std::uint32_t> indices;     //!< 0, 1, 2, ... (three per triangle)

        /// Adds one triangle (a, b, c counter-clockwise seen from outside) in one colour.
        void AddTriangle(glm::vec3 const& a, glm::vec3 const& b, glm::vec3 const& c, glm::vec3 const& colour) {
            glm::vec3 normal = glm::cross(b - a, c - a);
            float const length = glm::length(normal);
            normal = length > 1e-12f ? normal / length : glm::vec3(0.0f, 1.0f, 0.0f);
            for (glm::vec3 const& p : { a, b, c }) {
                indices.push_back(static_cast<std::uint32_t>(positions.size()));
                positions.push_back(p);
                normals.push_back(normal);
                colours.push_back(colour);
            }
        }

        /// Number of triangles.
        std::size_t TriangleCount() const { return indices.size() / 3; }

        /// True if it holds nothing.
        bool Empty() const { return indices.empty(); }
    };

    /// An upright capsule collider (the trunk's), in the asset's space.
    struct GenCapsule {
        glm::vec3 centre{ 0.0f };
        float     radius = 0.0f;
        float     height = 0.0f;   //!< end to end, caps included
    };

    /// Everything one Generate() call makes.
    struct GenResult {
        GenMesh                  mesh;        //!< near (full) detail
        GenMesh                  farMesh;     //!< the same asset, simplified
        std::vector<GenCapsule>  colliders;   //!< empty when the recipe asks for none
        glm::vec3                boundsMin{ 0.0f };
        glm::vec3                boundsMax{ 0.0f };
        std::vector<std::string> warnings;    //!< e.g. over the triangle budget
    };

}   // namespace Crucible::ProcGen
