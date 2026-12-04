/*************************************************************************
* \file:         ImGuiPanel_Profiler.cpp
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          4 December 2026
* \version       1.0
* \brief
*                The Profiler window: copies the profiler's last finished
*                window once a second and draws it. See ImGuiPanel_Profiler.h.
*
* \history
*    -v1.0       first version
*
**************************************************************************/
#include "ImGuiPanel_Profiler.h"

// STL
#include <algorithm>
#include <cstdio>
#include <cstring>

// ImGui
#include <imgui.h>

namespace Crucible {

    namespace {

        // A 60 fps frame: the graph's top unless a point goes past it.
        constexpr float kFrameBudgetMs = 1000.0f / 60.0f;

        // Rows that didn't run in the window (a system switched off, a scope
        // never reached) are left out, as in the log.
        bool Ran(const Debug::ProfileRow& row) { return row.averageMs > 0.0f || row.worstMs > 0.0f; }

        // One table row: name, average, worst, and a bar for the share of the frame.
        void DrawRow(const char* name, float averageMs, float worstMs, float frameMs) {

            ImGui::TableNextRow();
            ImGui::TableNextColumn();
            ImGui::TextUnformatted(name);

            ImGui::TableNextColumn();
            ImGui::Text("%.3f", static_cast<double>(averageMs));

            ImGui::TableNextColumn();
            if (worstMs > 0.0f) ImGui::Text("%.3f", static_cast<double>(worstMs));
            else                ImGui::TextDisabled("-");     // a summed line has no single worst frame

            ImGui::TableNextColumn();
            const float share = frameMs > 0.0f ? averageMs / frameMs : 0.0f;
            char label[16];
            std::snprintf(label, sizeof(label), "%.1f%%", static_cast<double>(share * 100.0f));
            // Text height, not the default frame height, so the bars don't make the rows taller.
            ImGui::ProgressBar(std::clamp(share, 0.0f, 1.0f), ImVec2(-1.0f, ImGui::GetTextLineHeight()), label);

        }   // DrawRow()

    }   // ANONYMOUS NAMESPACE

    void ProfilerPanel::Init() {

        m_panelName     = "Profiler";
        m_windowPadding = { 8.0f, 8.0f };
        m_docked        = false;    // floating, opened from View > Profiler

    }   // ProfilerPanel::Init()

    void ProfilerPanel::Update(float) {

        // Copied even while the window is hidden, so the graph already has
        // history when it is opened. Once a second, so it costs nothing.
        if (!m_frozen && Debug::Profiler::WindowCount() != m_lastWindow) TakeWindow();
        if (!m_visible) return;

        ImGui::SetNextWindowSize({ 480.0f, 600.0f }, ImGuiCond_FirstUseEver);
        if (m_makeFocus) { ImGui::SetNextWindowFocus(); m_makeFocus = false; }

        bool open = true;
        ImGui::PushStyleVar(ImGuiStyleVar_WindowPadding, m_windowPadding);
        if (ImGui::Begin(m_panelName.c_str(), &open, m_flags)) {

            DrawSummary();
            DrawGraph();
            DrawSection("Phases",  Debug::ProfileGroup::Phase,  false);    // frame order: the order they ran
            DrawSection("Systems", Debug::ProfileGroup::System, true);
            DrawSection("Scopes",  Debug::ProfileGroup::Scope,  true);

        }
        ImGui::End();
        ImGui::PopStyleVar();

        if (!open) m_visible = false;

    }   // ProfilerPanel::Update()

    /*!
        \brief
        Copies the profiler's last finished window (the rows and the frame
        totals) and adds its busy time to the graph.
    */
    void ProfilerPanel::TakeWindow() {

        m_lastWindow = Debug::Profiler::WindowCount();
        m_frameMs    = Debug::Profiler::FrameAverageMs();
        m_worstMs    = Debug::Profiler::FrameWorstMs();
        m_frames     = Debug::Profiler::WindowFrames();

        m_rows.clear();
        m_waitMs = 0.0f;
        const std::size_t count = Debug::Profiler::RowCount();
        for (std::size_t i = 0; i < count; ++i) {
            const Debug::ProfileRow row = Debug::Profiler::Row(i);
            if (row.group == Debug::ProfileGroup::Phase && std::strcmp(row.name, Debug::kFrameCapPhase) == 0) m_waitMs = row.averageMs;
            m_rows.push_back(row);
        }

        // Busy = the frame without the frame-cap wait. With a cap, the frame time
        // is always the cap's period (16.7 ms at 60 fps), so the frame time alone
        // would be a flat line; the busy time is what shows how full frames are.
        m_history[m_historyNext] = std::max(0.0f, m_frameMs - m_waitMs);
        m_historyNext  = (m_historyNext + 1) % kHistory;
        m_historyCount = std::min(m_historyCount + 1, kHistory);

    }   // ProfilerPanel::TakeWindow()

    void ProfilerPanel::DrawSummary() {

        ImGui::Checkbox("Freeze", &m_frozen);
        ImGui::SetItemTooltip("Hold the numbers and the graph still to read them. Untick to carry on.");
        ImGui::SameLine();

        if (m_frames == 0) {
            ImGui::TextDisabled("Waiting for the first second of frames...");
            return;
        }
        ImGui::Text("%.2f ms a frame (%.0f fps), worst %.2f ms, %u frames",
                    static_cast<double>(m_frameMs), m_frameMs > 0.0f ? 1000.0 / static_cast<double>(m_frameMs) : 0.0,
                    static_cast<double>(m_worstMs), static_cast<unsigned>(m_frames));
        ImGui::SetItemTooltip("Averages are per frame over the last second (CRU_PROFILE changes the length).\n"
                              "Editor numbers include the Editor's own work: for real numbers, run the\n"
                              "Release Game with CRU_PROFILE=5 and read the log.");

    }   // ProfilerPanel::DrawSummary()

    void ProfilerPanel::DrawGraph() {

        if (m_historyCount == 0) return;

        // The top is a 60 fps frame unless a point went past it, so a line near
        // the top means frames that are nearly full.
        float highest = 0.0f;
        for (std::size_t i = 0; i < m_historyCount; ++i) highest = std::max(highest, m_history[i]);
        const float top = std::max(kFrameBudgetMs, highest * 1.1f);

        const float latest = m_history[(m_historyNext + kHistory - 1) % kHistory];
        char overlay[64];
        std::snprintf(overlay, sizeof(overlay), "busy %.2f ms   (top %.1f ms)", static_cast<double>(latest), static_cast<double>(top));

        // Oldest point first: once the ring is full it starts at m_historyNext.
        const int offset = m_historyCount == kHistory ? static_cast<int>(m_historyNext) : 0;
        ImGui::PlotLines("##busy", m_history.data(), static_cast<int>(m_historyCount), offset, overlay, 0.0f, top, ImVec2(-1.0f, 80.0f));
        ImGui::SetItemTooltip("How long each frame worked, without the frame-cap wait.\n"
                              "One point per second, the last two minutes; the top is 16.7 ms (60 fps).");

    }   // ProfilerPanel::DrawGraph()

    /*!
        \brief
        One section of the table: the rows of one group that ran, in frame order
        or slowest first. Phases also get the time no phase covered.
    */
    void ProfilerPanel::DrawSection(const char* title, Debug::ProfileGroup group, bool slowestFirst) {

        m_sorted.clear();
        float totalMs = 0.0f;
        for (const Debug::ProfileRow& row : m_rows) {
            if (row.group != group || !Ran(row)) continue;
            m_sorted.push_back(&row);
            totalMs += row.averageMs;
        }
        if (m_sorted.empty()) return;     // e.g. no CRU_PROFILE_SCOPE anywhere yet
        if (slowestFirst) {
            std::stable_sort(m_sorted.begin(), m_sorted.end(),
                [](const Debug::ProfileRow* a, const Debug::ProfileRow* b) { return a->averageMs > b->averageMs; });
        }

        if (!ImGui::CollapsingHeader(title, ImGuiTreeNodeFlags_DefaultOpen)) return;
        if (!ImGui::BeginTable(title, 4, ImGuiTableFlags_RowBg | ImGuiTableFlags_BordersInnerV | ImGuiTableFlags_SizingStretchProp)) return;

        ImGui::TableSetupColumn("Name",     ImGuiTableColumnFlags_WidthStretch, 3.0f);
        ImGui::TableSetupColumn("avg ms",   ImGuiTableColumnFlags_WidthFixed);
        ImGui::TableSetupColumn("worst ms", ImGuiTableColumnFlags_WidthFixed);
        ImGui::TableSetupColumn("frame",    ImGuiTableColumnFlags_WidthStretch, 2.0f);
        ImGui::TableHeadersRow();

        for (const Debug::ProfileRow* row : m_sorted) DrawRow(row->name, row->averageMs, row->worstMs, m_frameMs);

        // Time between the phases: if this grows, something new runs outside them.
        if (group == Debug::ProfileGroup::Phase && m_frameMs - totalMs > 0.05f)
            DrawRow("(outside every phase)", m_frameMs - totalMs, 0.0f, m_frameMs);

        ImGui::EndTable();

    }   // ProfilerPanel::DrawSection()

}   // NAMESPACE CRUCIBLE
