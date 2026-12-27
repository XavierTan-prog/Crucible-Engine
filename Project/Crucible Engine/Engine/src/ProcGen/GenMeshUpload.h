/*!
 * \file    GenMeshUpload.h
 * \author  Jean David Vidal Cruzado (jeandavidvidal.c@digipen.edu)
 * \date    6 December 2026
 * \version 1.0
 *
 * \brief   The one step between the generator core and the renderer: a
 *          GenMesh to the renderer's MeshData, and UploadedMesh, which owns
 *          the GPU mesh made from it.
 *
 * \details
 *   The core (GenMesh, the generators) never includes the renderer, so it
 *   builds and is tested on its own; this file is where the two meet.
 *
 *   UploadedMesh is RAII for a GPU mesh: it creates it in its constructor
 *   (Renderer::CreateMesh) and destroys it in its destructor
 *   (Renderer::DestroyMesh, which waits until no frame in flight uses it,
 *   so this is safe mid-frame). It can be moved but not copied - exactly
 *   one owner per GPU mesh - so regenerating a tree (assigning a new
 *   UploadedMesh over the old) can never leak the old mesh or free one
 *   twice. The Renderer must outlive it (editor panels are destroyed
 *   before the Renderer; see ImGuiManager).
 *
 * \par AI assistance
 *   Drafted with Claude (Anthropic) to the author's design; reviewed and
 *   tested by the author.
 *
 * \par History
 *   - v1.0  first version
 *   - v1.1  CreateMatteMaterial
 */
#pragma once

#include <string>

#include "EngineExport.h"
#include "Graphics/MaterialHandle.h"
#include "Graphics/MeshHandle.h"
#include "Graphics/RenderTypes.h"
#include "ProcGen/GenMesh.h"

namespace Crucible {
    class Renderer;
}

namespace Crucible::ProcGen {

    /// The renderer's MeshData for a GenMesh: same triangles, flat normals and vertex colours.
    ENGINE_API MeshData ToMeshData(GenMesh const& mesh);

    /// A plain matte material for generated meshes: their look is all in the vertex colours.
    /// (The renderer's default material is fully metallic, which draws them far too dark.)
    /// The caller keeps the handle; make one and share it.
    ENGINE_API MaterialHandle CreateMatteMaterial(Renderer& renderer);

    /// Owns one GPU mesh made from a GenMesh (see the file comment).
    class ENGINE_API UploadedMesh {
    public:
        /// Owns nothing.
        UploadedMesh() = default;

        /// Uploads `mesh` (nothing is uploaded for an empty mesh). `debugName` shows in GPU tools.
        UploadedMesh(Renderer& renderer, GenMesh const& mesh, std::string const& debugName);

        /// Destroys the GPU mesh, if any.
        ~UploadedMesh();

        UploadedMesh(UploadedMesh const&) = delete;
        UploadedMesh& operator=(UploadedMesh const&) = delete;

        /// Takes the other's mesh; it is left owning nothing.
        UploadedMesh(UploadedMesh&& other) noexcept;

        /// Destroys this one's mesh, then takes the other's.
        UploadedMesh& operator=(UploadedMesh&& other) noexcept;

        /// The mesh, for Renderer::Submit (Invalid when it owns nothing).
        MeshHandle Handle() const { return m_handle; }

        /// True if it owns a mesh.
        bool IsValid() const { return m_handle.IsValid(); }

        /// Destroys the mesh now; it then owns nothing.
        void Reset();

    private:
        Renderer*  m_renderer = nullptr;
        MeshHandle m_handle{};
    };

}   // namespace Crucible::ProcGen
