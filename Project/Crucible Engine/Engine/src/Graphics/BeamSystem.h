/*************************************************************************
  \file       BeamSystem.h
  \brief
    Draws every Beam component: a strip of light from one point to another
    that always shows its full width to whoever is looking - a laser, a
    tether, a lightning arc (Components.h, Beams/BeamStrip.h).
  \details
    Every frame, for each entity with a Beam that is on: works out where
    its two ends are in the world (Beam::start through the entity's
    WorldTransform; the far end from Beam::end the same way, or a point of
    the world or another entity when a script has pinned it there), builds
    the strip as a dynamic mesh (only when its shape has changed), and
    submits it with Renderer::SubmitFacingCamera. The vertex shaders turn
    it to each view's camera, so the Scene view, the Game view and every
    player's own camera all see it full on, and nothing is rebuilt per view.

    WHEN IT RUNS. In Play and in Edit, so a beam can be placed and looked
    at in the Scene view. In Pause no time passes for it.

    MULTIPLAYER. Nothing here is saved or sent. Each machine draws its own
    beams from the transforms and the script calls it already has.

    SHOTS. A shot's streak needs no entity and no component: a script
    calls C# Beam.Shoot(from, to, colour, ...), which reaches
    BeamSystem::Shoot. The streak is drawn between those two points of the
    world from the next PreRender on, with soft edges and the built-in
    material, widest and brightest at once and gone after its time
    (BeamShotLook in BeamStrip.h). Like every effect it is drawn on the
    machine that asked for it only.

    A graph on the beam's material is given, besides the strip's UVs and
    vertex colour (BeamStrip.h): Effect Age = seconds since the beam was
    last switched on (or since C# Beam.Restart()), Effect Seed = a number
    between 0 and 1 that differs from one beam to the next.
*************************************************************************/
#pragma once

#include "ECS/Systems/IECSSystems.h"
#include "ECS/Core/ECSCore.h"
#include "ECS/Components/Components.h"
#include "ECS/Systems/Query.h"
#include "Graphics/RenderTypes.h"
#include "Graphics/Beams/BeamStrip.h"
#include "EngineExport.h"

#include <cstdint>
#include <memory>
#include <optional>
#include <vector>

namespace Crucible {

    class Renderer;
    class ResourceManager;
    class PlayMode;

    /// One shot's streak, as asked for (C# Beam.Shoot): see BeamSystem::Shoot.
    struct BeamShot {
        glm::vec3 from{ 0.0f };         // world
        glm::vec3 to{ 0.0f };           // world
        glm::vec3 colour{ 1.0f };       // sRGB, as a script gives it
        float     width      = 0.4f;    // metres, at the moment of the shot
        float     endWidth   = 1.0f;    // the far end's width as a share of `width`
        float     seconds    = 0.25f;   // how long it lasts
        float     brightness = 4.0f;    // times the colour, at the moment of the shot (above 1 it blooms)
    };

#ifdef _MSC_VER
#pragma warning(push)
#pragma warning(disable : 4251)   // STL members in an exported class; Engine.dll and its clients share one toolchain
#endif
    class ENGINE_API BeamSystem final : public IECSSystem
    {
    public:
        /*********************************************************************
         \brief
            Asks for one shot's streak: drawn from the next PreRender on,
            fading by itself, then forgotten. Callable from anywhere on the
            main thread or off it (the script bindings do); nothing is drawn
            if no BeamSystem is running. At most kMaxShots at a time: when
            that many are alive, the oldest makes way.
         *********************************************************************/
        static void Shoot(const BeamShot& shot);

        static constexpr size_t kMaxShots = 128;

        /*********************************************************************
         \param[in] renderer  The Core-owned Renderer (dynamic meshes, draws,
                              the built-in beam material).
         \param[in] resources The Core-owned ResourceManager: resolves a
                              Beam's material asset. May be null.
         \param[in] playMode  The Core-owned PlayMode, to hold the beams'
                              Effect Age still in Pause. Null = never held.
         *********************************************************************/
        BeamSystem(Renderer& renderer, ResourceManager* resources, const PlayMode* playMode = nullptr)
            : m_renderer(renderer), m_resources(resources), m_playMode(playMode) {}

        // Not copyable (it owns per-entity state through unique_ptrs). Spelled out because an
        // exported (dllexport) class gets every implicit member compiled, the copy constructor
        // included, which MSVC then fails to build.
        BeamSystem(const BeamSystem&) = delete;
        BeamSystem& operator=(const BeamSystem&) = delete;

        SystemStage Stage() const override { return SystemStage::PreRender; }
        int Priority() const override { return 0; }

        /*********************************************************************
         \brief  Reads WorldTransform + Beam (query), SceneHidden, and the
                 WorldTransform of a beam's target entity; after the
                 animation's pose and HierarchyTransformSystem, so a beam
                 from a weapon's muzzle starts where this frame draws the
                 muzzle; main thread (Renderer calls).
         *********************************************************************/
        void Describe(SystemDesc& desc) const override;

        /*********************************************************************
         \brief  Places, builds and submits every beam that is on.
         *********************************************************************/
        void Update(World& world, SystemContext& ctx) override;

    private:
        struct Record {
            std::uint32_t     generation = 0xFFFFFFFFu;   // of the entity this belongs to
            std::uint64_t     seenFrame = 0;
            MeshHandle        mesh;                       // made when there is first something to draw
            bool              drawn = false;              // the mesh holds a strip (not emptied)
            // What the mesh was last built from: it is only rebuilt when one of these changes.
            float             builtLength = -1.0f;
            BeamStripSettings builtSettings;
            bool              wasOn = false;
            float             age = 0.0f;                 // seconds since it was switched on: Effect Age
            float             seed = 0.0f;                // Effect Seed
            std::uint32_t     restartSeen = 0;            // the Beam's restartCount when last looked at (C# Beam.Restart)
            glm::vec3         targetAt{ 0.0f };           // where the target entity last was (kept if it goes)
            bool              targetSeen = false;
            Entity            target;                     // whose place targetAt is
        };
        using BeamQuery = Query<const WorldTransform, const Beam>;

        // A shot's streak while it lasts.
        struct ActiveShot {
            BeamShot   shot;
            glm::vec3  colour{ 1.0f };   // linear
            float      age = 0.0f;       // seconds since it was fired
            bool       fresh = true;     // not drawn yet: its first frame is drawn at age 0
            float      seed = 0.0f;
            MeshHandle mesh;
        };
        // Takes the shots asked for since last frame, ages, builds and submits them all.
        void UpdateShots(float dt);

        void EnsureMaterial();
        // The record's mesh is emptied and kept for the next beam.
        void Release(Record& record);
        // Nothing is drawn for the record this frame (its mesh is emptied, and kept by it).
        void Hide(Record& record);

        Renderer&                            m_renderer;
        ResourceManager*                     m_resources = nullptr;
        const PlayMode*                      m_playMode = nullptr;
        std::optional<BeamQuery>             m_query;
        std::vector<std::unique_ptr<Record>> m_records;      // indexed by Entity::index
        std::vector<std::uint32_t>           m_active;       // indices into m_records that are in use
        std::vector<MeshHandle>              m_freeMeshes;   // dynamic meshes of beams that went away
        std::vector<ActiveShot>              m_shots;        // shots' streaks still showing, oldest first
        MaterialHandle                       m_material;     // the built-in one: additive, double-sided, white
        std::uint64_t                        m_frame = 0;

        // Rebuilt for a beam whose shape changed (kept to reuse their memory).
        std::vector<BeamVertex>              m_stripVertices;
        std::vector<Vertex>                  m_vertices;
        std::vector<std::uint32_t>           m_indices;
    };
#ifdef _MSC_VER
#pragma warning(pop)
#endif

}   // NAMESPACE CRUCIBLE
