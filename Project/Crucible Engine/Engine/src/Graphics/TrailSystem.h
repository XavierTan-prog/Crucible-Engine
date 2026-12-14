/*************************************************************************
  \file       TrailSystem.h
  \brief
    Lays, fades and draws the ribbons of every Trail component: a weapon's
    slash line, a projectile's streak (Components.h, Trails/TrailRibbon.h).
  \details
    Every frame, for each entity with a Trail: works out where the ribbon's
    two edges are in the world (Trail::base and ::tip through the entity's
    WorldTransform), gives them to the entity's TrailRibbon, and draws what
    it builds as one dynamic mesh (Renderer::UpdateDynamicMesh + Submit),
    already in world space.

    WHEN IT RUNS. In Play and in Edit, so a trail can be seen by dragging
    its entity in the Scene view or previewing its animation. In Pause no
    time passes for it: the ribbon stays as it is.

    WHEN THE ENTITY GOES. A trail whose entity is destroyed or switched off
    (a projectile on impact, a weapon put away) is not cut off: its ribbon
    is kept here and goes on fading until nothing is left.

    MULTIPLAYER. Nothing here is saved or sent. Each machine builds its own
    ribbon from the transforms it already has.

    A graph on the trail's material is given, besides the ribbon's UVs and
    vertex colour and alpha (TrailRibbon.h): Effect Age = seconds since the
    entity's Trail was first seen, Effect Seed = a number between 0 and 1
    that differs from one trail to the next.
*************************************************************************/
#pragma once

#include "ECS/Systems/IECSSystems.h"
#include "ECS/Core/ECSCore.h"
#include "ECS/Components/Components.h"
#include "ECS/Systems/Query.h"
#include "Graphics/RenderTypes.h"
#include "Graphics/Trails/TrailRibbon.h"
#include "EngineExport.h"

#include <cstdint>
#include <memory>
#include <optional>
#include <vector>

namespace Crucible {

    class Renderer;
    class ResourceManager;
    class PlayMode;

#ifdef _MSC_VER
#pragma warning(push)
#pragma warning(disable : 4251)   // STL members in an exported class; Engine.dll and its clients share one toolchain
#endif
    class ENGINE_API TrailSystem final : public IECSSystem
    {
    public:
        /*********************************************************************
         \param[in] renderer  The Core-owned Renderer (dynamic meshes, draws,
                              the built-in trail material).
         \param[in] resources The Core-owned ResourceManager: resolves a
                              Trail's material asset. May be null.
         \param[in] playMode  The Core-owned PlayMode, to hold the ribbons
                              still in Pause. Null = never held.
         *********************************************************************/
        TrailSystem(Renderer& renderer, ResourceManager* resources, const PlayMode* playMode = nullptr)
            : m_renderer(renderer), m_resources(resources), m_playMode(playMode) {}

        // Not copyable (it owns per-entity state through unique_ptrs). Spelled out because an
        // exported (dllexport) class gets every implicit member compiled, the copy constructor
        // included, which MSVC then fails to build.
        TrailSystem(const TrailSystem&) = delete;
        TrailSystem& operator=(const TrailSystem&) = delete;

        SystemStage Stage() const override { return SystemStage::PreRender; }
        int Priority() const override { return 0; }

        /*********************************************************************
         \brief  Reads WorldTransform + Trail (query) and SceneHidden; after
                 the animation's pose and HierarchyTransformSystem, so the
                 ribbon is laid where this frame draws the blade; main
                 thread (Renderer calls).
         *********************************************************************/
        void Describe(SystemDesc& desc) const override;

        /*********************************************************************
         \brief  Advances every trail by the World's delta time (none in
                 Pause) and submits its ribbon.
         *********************************************************************/
        void Update(World& world, SystemContext& ctx) override;

    private:
        struct Record {
            std::uint32_t       generation = 0xFFFFFFFFu;   // of the entity this belongs to
            std::uint64_t       seenFrame = 0;
            TrailRibbon         ribbon;
            MeshHandle          mesh;                       // made when there is first something to draw
            bool                drawn = false;              // the mesh holds a ribbon (not emptied)
            // As of the entity's last frame, so that the ribbon can finish fading without it.
            TrailRibbonSettings settings;
            std::uint64_t       materialAsset = 0;
            bool                sceneHidden = false;
            glm::vec3           base{ 0.0f };
            glm::vec3           tip{ 0.0f };
            float               age = 0.0f;                 // seconds since the trail was first seen: Effect Age
            float               seed = 0.0f;                // Effect Seed
            std::uint32_t       clearSeen = 0;              // the Trail's clearCount when last looked at (C# Trail.Clear)
        };
        using TrailQuery = Query<const WorldTransform, const Trail>;

        void EnsureMaterial();
        // Builds the record's ribbon into its mesh and submits it (or empties the mesh).
        void Draw(Record& record);
        // The record's mesh is emptied and kept for the next trail.
        void Release(Record& record);

        Renderer&                            m_renderer;
        ResourceManager*                     m_resources = nullptr;
        const PlayMode*                      m_playMode = nullptr;
        std::optional<TrailQuery>            m_query;
        std::vector<std::unique_ptr<Record>> m_records;      // indexed by Entity::index
        std::vector<std::uint32_t>           m_active;       // indices into m_records that are in use
        std::vector<std::unique_ptr<Record>> m_fading;       // ribbons whose entity has gone, still fading out
        std::vector<MeshHandle>              m_freeMeshes;   // dynamic meshes of trails that went away
        MaterialHandle                       m_material;     // the built-in one: additive, double-sided, white
        std::uint64_t                        m_frame = 0;

        // Rebuilt for every trail, every frame (kept to reuse their memory).
        std::vector<TrailVertex>             m_ribbonVertices;
        std::vector<Vertex>                  m_vertices;
        std::vector<std::uint32_t>           m_indices;
    };
#ifdef _MSC_VER
#pragma warning(pop)
#endif

}   // NAMESPACE CRUCIBLE
