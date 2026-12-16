/*************************************************************************
* \file:         ImGuiPanel_Profiler.h
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          4 December 2026
* \version       1.0
* \brief
*                The Profiler window: how many milliseconds each part of a
*                frame takes, live in the Editor (Diagnostics/Profiler.h).
*
* \details
*                At the top, a graph of how busy each frame was over the
*                last two minutes: the frame time without the frame-cap
*                wait, one point per second. Below it, the profiler's table:
*                Phases in frame order, then Systems and Scopes slowest
*                first, each row with its average, its worst frame, and a
*                bar for its share of the frame. Freeze holds the numbers
*                and the graph still so they can be read.
*
*                Unity's Profiler window (its CPU Usage chart and Hierarchy
*                view) does the same job. The numbers include the Editor's
*                own work, so they read higher than the Game's; for real
*                numbers, run the Release Game with CRU_PROFILE set.
*
*                A floating window (View > Profiler). Closing only hides it.
*
* \history
*    -v1.0       first version
*
**************************************************************************/
#pragma once

// STL
#include <array>
#include <cstddef>
#include <cstdint>
#include <vector>

// Crucible engine
#include "Diagnostics/Profiler.h"

// Crucible editor
#include "ImGui/ImGuiManager.h"

namespace Crucible {

    class ProfilerPanel final : public EditorPanel {

    public:

        void Init() override;
        void Update(float) override;

        void Show()             { m_visible = true; m_makeFocus = true; }
        bool IsOpen() const     { return m_visible; }
        void SetOpen(bool open) { m_visible = open; }

    private:

        void TakeWindow();
        void DrawSummary();
        void DrawGraph();
        void DrawSection(const char* title, Debug::ProfileGroup group, bool slowestFirst);

        // Two minutes of graph at one point per second (the profiler's window
        // is 1 s unless CRU_PROFILE sets another length).
        static constexpr std::size_t kHistory = 120;

        bool          m_visible    = false;
        bool          m_frozen     = false;
        std::uint32_t m_lastWindow = 0;     // Profiler::WindowCount() when last copied

        // The copy on screen, so Freeze can hold it still while the profiler moves on.
        std::vector<Debug::ProfileRow> m_rows;
        float         m_frameMs = 0.0f;     // average frame
        float         m_worstMs = 0.0f;     // slowest frame
        float         m_waitMs  = 0.0f;     // the frame-cap wait, part of m_frameMs
        std::uint32_t m_frames  = 0;        // frames in the window; 0 until the first one is in

        // Busy milliseconds per window, as a ring: once full, m_historyNext is the oldest point.
        std::array<float, kHistory> m_history{};
        std::size_t                 m_historyCount = 0;
        std::size_t                 m_historyNext  = 0;

        std::vector<const Debug::ProfileRow*> m_sorted;     // DrawSection's list, kept to reuse its memory

    };  // PROFILERPANEL CLASS

}   // NAMESPACE CRUCIBLE
