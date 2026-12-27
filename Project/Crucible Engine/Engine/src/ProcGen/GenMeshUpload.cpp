/*!
 * \file    GenMeshUpload.cpp
 * \author  Jean David Vidal Cruzado (jeandavidvidal.c@digipen.edu)
 * \date    6 December 2026
 * \version 1.0
 *
 * \brief   GenMesh to MeshData, and the GPU mesh's owner (see GenMeshUpload.h).
 *
 * \par AI assistance
 *   Drafted with Claude (Anthropic) to the author's design; reviewed and
 *   tested by the author.
 *
 * \par History
 *   - v1.0  first version
 */
#include "ProcGen/GenMeshUpload.h"

#include <utility>

#include "Graphics/RenderSystem.h"

namespace Crucible::ProcGen {

    namespace {
        // The same tangent the terrain uses: these meshes have no normal map, so any unit tangent will do.
        glm::vec4 const kTangent(1.0f, 0.0f, 0.0f, -1.0f);
    }

    MeshData ToMeshData(GenMesh const& mesh) {
        MeshData data;
        data.vertices.reserve(mesh.positions.size());
        for (std::size_t i = 0; i < mesh.positions.size(); ++i) {
            Vertex vertex{};
            vertex.pos     = mesh.positions[i];
            vertex.normal  = mesh.normals[i];
            vertex.uv      = glm::vec2(0.0f);
            vertex.color   = glm::vec4(mesh.colours[i], 1.0f);   // Vertex::color is RGBA since the slash trails (alpha 1 here)
            vertex.tangent = kTangent;
            data.vertices.push_back(vertex);
        }
        data.indices = mesh.indices;
        return data;
    }

    MaterialHandle CreateMatteMaterial(Renderer& renderer) {
        MaterialData matte;
        matte.factors.metallicFactor  = 0.0f;
        matte.factors.roughnessFactor = 1.0f;
        return renderer.CreateMaterial(matte);
    }

    UploadedMesh::UploadedMesh(Renderer& renderer, GenMesh const& mesh, std::string const& debugName) : m_renderer(&renderer) {
        if (!mesh.Empty()) m_handle = renderer.CreateMesh(ToMeshData(mesh), debugName);
    }

    UploadedMesh::~UploadedMesh() { Reset(); }

    UploadedMesh::UploadedMesh(UploadedMesh&& other) noexcept
        : m_renderer(std::exchange(other.m_renderer, nullptr)), m_handle(std::exchange(other.m_handle, MeshHandle{})) {}

    UploadedMesh& UploadedMesh::operator=(UploadedMesh&& other) noexcept {
        if (this != &other) {
            Reset();
            m_renderer = std::exchange(other.m_renderer, nullptr);
            m_handle = std::exchange(other.m_handle, MeshHandle{});
        }
        return *this;
    }

    void UploadedMesh::Reset() {
        if (m_renderer != nullptr && m_handle.IsValid()) m_renderer->DestroyMesh(m_handle);
        m_handle = MeshHandle{};
    }

}   // namespace Crucible::ProcGen
