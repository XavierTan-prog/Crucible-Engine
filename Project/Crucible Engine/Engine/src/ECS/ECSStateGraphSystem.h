/*************************************************************************
* \file:         ECSStateGraphSystem.h
* \author:       Hugo Low Ren Hao (main author),
*                Jean David Vidal Cruzado (v1.1: target override)
* \par:          Email: low.h@digipen.edu,
*                Email: jeandavidvidal.c@digipen.edu
* \date          3 November 2026
* \version       1.3
* \brief
*                Runs every StateGraphAgent's state graph, once per frame,
*                while Playing.
*
* \details
*                Each enemy gets its own StateGraphInstance the first frame
*                it is seen (and a new one if its graph is changed); the
*                instances are thrown away when a new play session starts,
*                so every Play begins fresh.
*
*                Runs just BEFORE ECSNavigationSystem in the Update stage,
*                so the orders a graph gives (Move To, Arrive) are carried
*                out by the agents the same frame.
*
*                TEMPORARY until perception exists: before ticking, each
*                enemy's "Target" variable is set to the nearest player -
*                the prototype's "find the object tagged Player". So a script
*                that sets Target is overwritten the next frame, for now.
*                Except: an enemy given a target override
*                (SetTargetOverride, C# StateGraphAgent.SetTargetOverride)
*                gets that entity as its Target instead, while it exists
*                (a mission objective such as the escort payload).
*
* \history
*    -v1.0       first version
*    -v1.1       SetTargetOverride: a per-enemy Target instead of the
*                nearest player (Jean David, for the escort payload)
*    -v1.2       InstanceOf (exported) for the Editor's live view
*    -v1.3       NodeStatusesOf (exported): the live view of a tree
*
**************************************************************************/
#pragma once

// STL
#include <cstdint>
#include <memory>
#include <string>
#include <string_view>
#include <unordered_map>
#include <vector>

// Crucible engine
#include "AI/NodeHostBridge.h"
#include "EngineExport.h"
#include "AI/StateGraph.h"
#include "Math/Math.h"
#include "Systems/IECSSystems.h"

namespace Crucible {

    class PlayMode;
    class ResourceManager;
    class ScriptRuntime;

    // Not exported (like the other ECS systems); only InstanceOf and NodeStatusesOf are, for the Editor.
    class ECSStateGraphSystem final : public IECSSystem {

    public:

        // resources: where graphs are loaded from. playMode: its session number
        // says when Play started again. scripts: runs the C# trees. Core owns
        // all three; they outlive this system.
        ECSStateGraphSystem(ResourceManager& resources, const PlayMode& playMode, ScriptRuntime& scripts);
        ~ECSStateGraphSystem() override;

        // --- For C# scripts (Scripting/Bindings/StateGraphBindings.cpp) ---- //

        // The one Core made, or null before it exists or after it's gone. The
        // script bindings only get the World, not Core, so this is how they
        // reach the enemies' copies (like Unity's agent finding its graph).
        static ECSStateGraphSystem* Active() { return s_active; }

        // An enemy's variables. Its copy is made here if this frame's Update
        // hasn't made it yet, so a script's OnStart can set variables before
        // the graph first runs. Null: no StateGraphAgent, or its graph didn't load.
        Blackboard* VariablesOf(World& world, Entity entity);

        // The name of the state it's in; "" before its first frame or without a copy.
        std::string_view CurrentStateOf(Entity entity) const;

        // This enemy's "Target" becomes `target` instead of the nearest player,
        // every frame while `target` exists; kNullEntity = back to the nearest
        // player. Kept with its running copy (dropped with it, never saved).
        // False: no StateGraphAgent, or its graph didn't load.
        bool SetTargetOverride(World& world, Entity entity, Entity target);

        // --- For the Editor's State Graph window (live view) ------------- //

        // An enemy's running copy, to look at: null before its first frame, while
        // its StateGraphAgent is switched off (asleep), or if its graph didn't load.
        ENGINE_API const StateGraphInstance* InstanceOf(Entity entity) const;

        // Its current state's tree, one letter per node (see
        // StateGraphInstance::CurrentNodeStatuses); "" without a running copy.
        // Exported because the Editor can't call the instance's own
        // (non-exported) functions - only its inline getters.
        ENGINE_API std::string NodeStatusesOf(Entity entity) const;

        // --- IECSSystem ---------------------------------------------------- //

        void Update(World& world, CommandBuffer& commands) override;

        // SimulationOnly: a brain only thinks while Playing. And before
        // navigation, so its orders are followed the same frame.
        void Describe(SystemDesc& desc) const override;

        SystemStage Stage() const override { return SystemStage::Update; }

        // Frees every enemy's C# trees NOW, while the script runtime still
        // exists: Core destroys the runtime before it destroys the systems.
        void Shutdown() noexcept override { m_running.clear(); m_retired.clear(); }

    private:

        // One enemy's running graph.
        struct Running {

            std::uint64_t                       asset     = 0;   // the graph it was made from (to spot a change)
            std::unique_ptr<StateGraphInstance> instance;        // null: no graph, or it failed to load
            std::uint64_t                       seenFrame = 0;   // last frame its StateGraphAgent was found
            Entity                              targetOverride = kNullEntity;   // SetTargetOverride; null = the nearest player

        };  // RUNNING STRUCT

        // A copy that isn't an enemy's any more, waiting for Update to free it.
        struct Retired {

            std::unique_ptr<StateGraphInstance> instance;
            bool                                abort = false;   // end its running nodes first (its graph was changed mid-Play)

        };  // RETIRED STRUCT

        // An agent found this frame, collected before any graph runs (see Update).
        struct Found {

            Entity        entity;
            std::uint64_t asset = 0;
            bool          log   = false;

        };  // FOUND STRUCT

        // Entity -> one number, for the map: its generation in the top half, its slot below.
        static std::uint64_t KeyOf(const Entity& entity) {
            return (static_cast<std::uint64_t>(entity.generation) << 32) | entity.index;
        }

        Entity NearestPlayer(const Math::vec3& from) const;

        // A new play session started (Play after Stop): drop the old copies.
        void SyncSession();

        // An enemy's entry, with a fresh copy of `asset` made if it has none
        // yet or its graph was changed. Shared by Update and VariablesOf.
        // fromScript: C# is running right now, so its trees are built later (by its first Tick).
        Running& Prepare(Entity entity, std::uint64_t asset, bool fromScript);

        // Ends and frees the copies put aside since the last frame. From Update only: it calls C#.
        void FreeRetired();

        inline static ECSStateGraphSystem* s_active = nullptr;   // see Active()

        ResourceManager&                            m_resources;
        const PlayMode&                             m_playMode;
        NodeHostBridge                              m_host;              // before m_running: the instances free their C# trees through it as they go
        std::uint64_t                               m_session = ~0ull;   // play session the instances belong to (none yet)
        std::uint64_t                               m_frame   = 0;
        std::unordered_map<std::uint64_t, Running>  m_running;
        std::vector<Retired>                        m_retired;           // after m_host too, for the same reason
        std::vector<Found>                          m_found;             // reused every frame
        std::vector<Entity>                         m_players;           // this frame's players, for Target
        std::vector<Math::vec3>                     m_playerPositions;   // same order

    };  // ECSSTATEGRAPHSYSTEM CLASS

}   // NAMESPACE CRUCIBLE
