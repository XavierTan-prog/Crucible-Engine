/*************************************************************************
* \file:         Profiler.h
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          4 December 2026
* \version       1.1
* \brief
*                The engine's CPU profiler: how many milliseconds each part
*                of a frame takes, averaged over a few seconds.
*
* \details
*                Three kinds of row, shown as three sections of one table:
*                  - Phase:  the big steps of Core::Run (input, scene loads,
*                            systems, layers, render, and the frame-cap wait)
*                  - System: one row per ECS system, added by the system
*                            manager, so a new system needs no code here
*                  - Scope:  any block marked with CRU_PROFILE_SCOPE("Name")
*
*                Collection is always on: two clock reads per timed block,
*                microseconds per frame in all. Set the environment variable
*                CRU_PROFILE to a number of seconds (CRU_PROFILE=5) and the
*                table is written to the log that often.
*
*                Unity's Profiler window and Unreal's "stat game" do the same
*                job. Unlike them this has no timeline: it says which part is
*                slow, not which single frame spiked (Tracy can be added
*                behind the same macros for that).
*
*                Main thread only. Systems run one after another on the main
*                thread today; a call from any other thread is ignored, with
*                one warning.
*
* \history
*    -v1.0       first version
*    -v1.1       WindowCount and kFrameCapPhase for the Editor's Profiler
*                window; Row gives the short display name
*
**************************************************************************/
#pragma once

// STL
#include <cstddef>
#include <cstdint>

// Crucible engine
#include "EngineExport.h"

namespace Crucible::Debug {

    // Which section of the table a row is listed in.
    enum class ProfileGroup : std::uint8_t {
        Phase,      // a step of Core::Run, listed in frame order
        System,     // one ECS system, listed slowest first
        Scope       // a CRU_PROFILE_SCOPE block, listed slowest first
    };

    // The name of Core::Run's last phase, the frame-cap wait. Shared so the
    // Editor's Profiler window can take it out and show how busy a frame is.
    inline constexpr const char* kFrameCapPhase = "Wait (frame cap)";

    // A row's number. Registered once, then reused every frame, so the
    // per-frame cost is an array index rather than a name lookup.
    using ProfileSlot = std::uint16_t;

    // One row's results over the last finished window (for an Editor panel).
    struct ProfileRow {
        const char*  name      = "";            // for display (no "Crucible::"); valid until the program ends
        ProfileGroup group     = ProfileGroup::Scope;
        float        averageMs = 0.0f;          // per frame, over the window
        float        worstMs   = 0.0f;          // the slowest single frame in the window
    };

    class ENGINE_API Profiler {

    public:

        // Every function is static and all state lives in Profiler.cpp, so this
        // exported class has no standard-library members (no C4251).

        // A row for this name in this group; the same name and group give the same row.
        static ProfileSlot Register(const char* name, ProfileGroup group);

        // The row for the system at this schedule index (ECSSystemManager::RunSystem).
        static ProfileSlot SystemSlot(std::size_t index, const char* name);

        // Adds a measured time to a row's total for this frame.
        static void Add(ProfileSlot slot, std::int64_t ticks);

        // The clock, in steady_clock ticks.
        static std::int64_t Now();

        // Closes the frame. Core::Run calls it once per frame, at the very end.
        static void EndFrame();

        // The last finished window, for an Editor panel.
        static std::size_t   RowCount();
        static ProfileRow    Row(std::size_t index);
        static float         FrameAverageMs();
        static float         FrameWorstMs();
        static std::uint32_t WindowFrames();
        static std::uint32_t WindowCount();     // windows finished so far: changes when new results are in

    };  // PROFILER CLASS

    // Times the block it lives in and adds that to its row when the block ends,
    // on every way out (return, exception), like ScopedTimer.
    class ENGINE_API ProfileScope {

    public:

        explicit ProfileScope(ProfileSlot slot) : m_slot(slot), m_start(Profiler::Now()) {}
        ~ProfileScope() { Profiler::Add(m_slot, Profiler::Now() - m_start); }

        ProfileScope(const ProfileScope&)            = delete;
        ProfileScope& operator=(const ProfileScope&) = delete;

    private:

        ProfileSlot  m_slot;
        std::int64_t m_start;

    };  // PROFILESCOPE CLASS

    // A lap timer for long code that can't be wrapped in braces (Core::Run):
    // each Lap gives the time since the previous lap to that row.
    class ENGINE_API ProfileLaps {

    public:

        ProfileLaps() : m_last(Profiler::Now()) {}

        void Lap(ProfileSlot slot) {
            const std::int64_t now = Profiler::Now();
            Profiler::Add(slot, now - m_last);
            m_last = now;
        }

    private:

        std::int64_t m_last;

    };  // PROFILELAPS CLASS

}   // NAMESPACE CRUCIBLE::DEBUG

// Same two-step paste as ScopedTimer.h (identical, so including both is fine):
// it makes __LINE__ expand first, so two scopes in one function get different names.
#ifndef CRU_CONCAT
#define CRU_CONCAT_INNER(a, b) a##b
#define CRU_CONCAT(a, b)       CRU_CONCAT_INNER(a, b)
#endif

// Times the rest of the enclosing block as a Scope row:
//
//     void FlowField::Rebuild() {
//         CRU_PROFILE_SCOPE("FlowField::Rebuild");
//         ...
//     }
//
// The static registers the name once, the first time this line runs.
#define CRU_PROFILE_SCOPE(name)                                                                              \
    static const ::Crucible::Debug::ProfileSlot CRU_CONCAT(cruProfileSlot_, __LINE__) =                      \
        ::Crucible::Debug::Profiler::Register((name), ::Crucible::Debug::ProfileGroup::Scope);               \
    const ::Crucible::Debug::ProfileScope CRU_CONCAT(cruProfileScope_, __LINE__){ CRU_CONCAT(cruProfileSlot_, __LINE__) }

// Ends a lap of `laps` as a Phase row named `name` (Core::Run).
#define CRU_PROFILE_LAP(laps, name)                                                                          \
    do {                                                                                                     \
        static const ::Crucible::Debug::ProfileSlot cruLapSlot =                                             \
            ::Crucible::Debug::Profiler::Register((name), ::Crucible::Debug::ProfileGroup::Phase);           \
        (laps).Lap(cruLapSlot);                                                                              \
    } while (false)
