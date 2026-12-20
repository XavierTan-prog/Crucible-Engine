/*************************************************************************
* \file:         ImGuiPanel_AnimatorPreview.cpp
* \author:       Chewn Thing Kwan
* \par:          Email: kwan.c@digipen.edu
* \date          20 December 2026
* \brief         The Animator panel's preview (animation plan step 4b):
*                beside the graph, the clip source model by itself, posed at
*                the Timeline's playhead, with the clip's events named as the
*                playhead reaches them.
*
* \details
*    The drawing is AnimatorPreview's (Animation/AnimatorPreview.h): a
*    viewport of its own, the model parked far from the scene, a floor and a
*    grid. This file is the panel's side of it: which model and clip, the
*    buttons, and the names over the image. With no state selected, or a
*    state with no clip, the model stands in its rest pose. Off in Play mode.
*
*    Mouse over the image: drag to turn round the model, right or middle drag
*    to move, the wheel to zoom, F or a double-click to frame it again. Space
*    plays and pauses, as in the Timeline (they share the playhead).
**************************************************************************/
#include "ImGui/Panels/ImGuiPanel_Animator.h"
#include "ImGui/Panels/ImGuiPanel_Inspector.h"
#include "Animation/AnimatorPreview.h"
#include "ECS/Components/Components.h"
#include "Core.h"
#include <algorithm>
#include <cmath>
#include <cstdio>
#include <string>

namespace Crucible {
    void AnimatorPanel::DrawPreview(bool readOnly) {
        if (ImGui::ArrowButton("##PreviewFold", m_previewOpen ? ImGuiDir_Right : ImGuiDir_Left)) m_previewOpen = !m_previewOpen;
        ImGui::SetItemTooltip(m_previewOpen ? "Fold the preview away." : "Show the preview: the selected state's clip on its model, at the playhead.");
        if (!m_previewOpen) return;

        uint64_t model = 0; uint32_t clip = InvalidModelIndex;
        const bool have = TimelineClip(model, clip);
        auto& resources = m_core.GetResources();
        const auto loaded = model ? resources.GetModel(model) : nullptr;
        const float length = have && loaded ? std::max(loaded->animations[clip].duration, 1e-4f) : 0.0f;

        // ---- The header: Play / Pause (the Timeline's playhead) and Frame ----
        ImGui::SameLine(); ImGui::TextUnformatted("Preview");
        ImGui::SameLine();
        const bool space = ImGui::IsWindowFocused(ImGuiFocusedFlags_ChildWindows) && !ImGui::GetIO().WantTextInput &&
                           ImGui::IsKeyPressed(ImGuiKey_Space, false);
        ImGui::BeginDisabled(!have || readOnly);
        if (ImGui::SmallButton(m_timelinePlaying ? "Pause" : "Play") || (have && !readOnly && space)) {
            m_timelinePlaying = !m_timelinePlaying;
            if (m_timelinePlaying && m_timelineTime >= length) m_timelineTime = 0;
        }
        ImGui::EndDisabled();
        ImGui::SameLine();
        if (ImGui::SmallButton("Frame") && m_preview) m_preview->Reframe();
        ImGui::SetItemTooltip("Back to the whole model (F, or a double-click on it).\nDrag to turn round it, right-drag to move, the wheel to zoom.");
        if (readOnly) { ImGui::TextDisabled("Off in Play mode."); return; }
        const auto rendered = model ? resources.GetRenderedModel(model) : nullptr;
        if (!rendered) {
            ImGui::PushTextWrapPos(0.0f);
            ImGui::TextDisabled("%s", model ? "The model could not be loaded." :
                                              "Needs the model: select an entity that has it, or choose the clip source under Advanced.");
            ImGui::PopTextWrapPos();
            return;
        }

        // The node the selected entity shows the model from, when it shows this model (its modelRoot).
        uint32_t root = InvalidModelIndex;
        {
            const auto inspector = EditorManager::GetInstance().GetPanel<Inspector>(ImguiPanels::INSPECTOR);
            const auto entity = inspector ? inspector->GetSelectedEntity() : kNullEntity;
            const auto& world = m_core.GetWorld();
            const auto* renderer = world.IsAlive(entity) ? world.Read<MeshRenderer>(entity) : nullptr;
            if (renderer && renderer->modelAsset == model) root = renderer->modelRoot;
        }
        if (!m_preview) m_preview = std::make_unique<AnimatorPreview>(m_core.GetRenderer());
        const auto shown = m_preview->Draw(rendered, root, have ? clip : InvalidModelIndex, have ? m_timelineTime : 0.0f,
                                           ImGui::GetContentRegionAvail());
        m_previewDrawn = true;
        if (!shown.posed) return;

        // ---- Over the image: the events at the playhead (top left), the clip and frame (bottom left) ----
        auto* draw = ImGui::GetWindowDrawList();
        const float line = ImGui::GetTextLineHeight();
        const auto text = [&](ImVec2 at, ImU32 colour, const char* label, int alpha) {
            draw->AddText({ at.x + 1.0f, at.y + 1.0f }, IM_COL32(0, 0, 0, alpha * 3 / 4), label);
            draw->AddText(at, colour, label);
        };
        const float bottom = shown.max.y - line - 6.0f;
        if (!have) {
            text({ shown.min.x + 8.0f, bottom }, IM_COL32(170, 176, 186, 255),
                 m_state < 0 ? "Rest pose (select a state to see its clip)" : "Rest pose (this state plays no clip)", 255);
            return;
        }
        const std::string& clipName = loaded->animations[clip].name;
        bool readable = true;
        const AnimationEventLibrary* library = TimelineEvents(model, readable);
        const auto* events = library ? library->Find(clipName) : nullptr;
        float y = shown.min.y + 6.0f;
        if (events)
            for (const auto& named : AnimatorPreviewSetup::EventsAtPlayhead(*events, m_timelineTime)) {
                if (y + line > bottom - 4.0f) break;
                const AnimationClipEvent& e = (*events)[named.index];
                const int alpha = static_cast<int>(std::lround(255.0f * std::clamp(named.alpha, 0.0f, 1.0f)));
                const std::string label = e.name + (e.text.empty() ? "" : " " + e.text) + (e.IsWindow() ? "  (window)" : "");
                text({ shown.min.x + 8.0f, y }, e.IsWindow() ? IM_COL32(130, 180, 240, alpha) : IM_COL32(240, 208, 125, alpha), label.c_str(), alpha);
                y += line + 2.0f;
            }
        const float fps = std::isfinite(m_timelineFps) ? std::clamp(m_timelineFps, 1.0f, 240.0f) : 30.0f;
        char caption[192];
        std::snprintf(caption, sizeof(caption), "%s   frame %ld", clipName.c_str(), std::lround(m_timelineTime * fps));
        text({ shown.min.x + 8.0f, bottom }, IM_COL32(200, 206, 216, 255), caption, 255);
    }
}
