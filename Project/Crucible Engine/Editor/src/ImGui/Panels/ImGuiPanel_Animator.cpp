#include "ImGui/Panels/ImGuiPanel_Animator.h"
#include "ImGui/Panels/ImGuiPanel_Inspector.h"
#include "ImGui/Panels/ImGuiPanel_AssetBrowser.h"
#include "ImGui/EditorWidgets.h"
#include "Animation/AnimatorPreview.h"
#include "Resources/AnimatorControllerIO.h"
#include "AssetPipe/Assetmanager.h"
#include "Core.h"
#include <algorithm>
#include <cmath>
#include <cstdio>
#include <unordered_map>

namespace Crucible {
    namespace {
        ImVec2 Add(ImVec2 a, ImVec2 b) { return {a.x + b.x, a.y + b.y}; }
        ImVec2 Sub(ImVec2 a, ImVec2 b) { return {a.x - b.x, a.y - b.y}; }
        ImVec2 Mul(ImVec2 a, float b) { return {a.x * b, a.y * b}; }
        float LengthSq(ImVec2 a) { return a.x * a.x + a.y * a.y; }
        bool Inside(ImVec2 p, ImVec2 a, ImVec2 b) { return p.x >= a.x && p.y >= a.y && p.x <= b.x && p.y <= b.y; }
        bool EditText(const char* label, std::string& text) {
            std::vector<char> buffer(std::max(size_t(256), text.size() + 128), 0);
            std::copy(text.begin(), text.end(), buffer.begin());
            if (!ImGui::InputText(label, buffer.data(), buffer.size())) return false;
            text = buffer.data(); return true;
        }
        bool StateCombo(const char* label, uint32_t& state, const AnimatorController& controller, bool allowAny) {
            const char* name = state < controller.states.size() ? controller.states[state].name.c_str() : "Any State";
            bool changed = false;
            if (ImGui::BeginCombo(label, name)) {
                if (allowAny && ImGui::Selectable("Any State", state == InvalidModelIndex)) { state = InvalidModelIndex; changed = true; }
                for (uint32_t i = 0; i < controller.states.size(); ++i) {
                    ImGui::PushID(static_cast<int>(i));
                    if (ImGui::Selectable(controller.states[i].name.c_str(), state == i)) { state = i; changed = true; }
                    ImGui::PopID();
                }
                ImGui::EndCombo();
            }
            return changed;
        }
        // A blend tree's axis: Float and Integer parameters only (step 7b).
        bool NumericParameterCombo(const char* label, uint32_t& parameter, const AnimatorController& controller) {
            const bool known = parameter < controller.parameters.size();
            const char* name = known ? controller.parameters[parameter].name.c_str() : "(choose a parameter)";
            bool changed = false;
            if (ImGui::BeginCombo(label, name)) {
                for (uint32_t i = 0; i < controller.parameters.size(); ++i) {
                    const auto type = controller.parameters[i].type;
                    if (type != AnimatorParameterType::Float && type != AnimatorParameterType::Integer) continue;
                    ImGui::PushID(static_cast<int>(i));
                    if (ImGui::Selectable(controller.parameters[i].name.c_str(), parameter == i)) { parameter = i; changed = true; }
                    ImGui::PopID();
                }
                ImGui::EndCombo();
            }
            return changed;
        }
        uint32_t FirstNumericParameter(const AnimatorController& controller, uint32_t skip = InvalidModelIndex) {
            for (uint32_t i = 0; i < controller.parameters.size(); ++i) {
                const auto type = controller.parameters[i].type;
                if (i != skip && (type == AnimatorParameterType::Float || type == AnimatorParameterType::Integer)) return i;
            }
            return InvalidModelIndex;
        }
        void NextToolbarItem(const char* label) {
            ImGui::SameLine();
            if (ImGui::GetContentRegionAvail().x < ImGui::CalcTextSize(label).x + 2 * ImGui::GetStyle().FramePadding.x)
                ImGui::NewLine();
        }
        const char* parameterTypes[] = {"Float", "Integer", "Bool", "Trigger"};
        const char* conditionModes[] = {"If", "IfNot", "Greater", "Less", "Equals", "NotEqual"};
    }
    AnimatorPanel::AnimatorPanel(Core& core) : m_core(core) {}
    AnimatorPanel::~AnimatorPanel() = default;   // the preview's proxies and viewport go with it (before the Renderer)
    void AnimatorPanel::Init() {
        m_panelName = "Animator"; m_windowPadding = {8, 8};
        m_docked = true; m_dockArea = DockArea::Center;
        m_flags = ImGuiWindowFlags_NoScrollbar | ImGuiWindowFlags_NoScrollWithMouse;
    }
    void AnimatorPanel::ResetSelection() {
        m_state = m_transition = m_parameter = -1; m_anySelected = m_connecting = false; m_dragNode = -2;
        m_event = -1; m_timelineDrag = TimelineDrag::None;
    }
    // Undo / Redo let go of the selection (its numbers may mean something else now), except the selected
    // state when the same state is still there: the Timeline keeps showing its clip, so an undone event
    // edit is seen undone.
    void AnimatorPanel::UndoRedo(bool redo) {
        const auto& before = m_document.Machine().states;
        const int state = m_state, layer = m_document.Layer();
        const std::string name = state >= 0 && state < static_cast<int>(before.size()) ? before[static_cast<size_t>(state)].name : std::string();
        if (redo) m_document.Redo(); else m_document.Undo();
        ResetSelection();
        if (m_document.Layer() != layer) return;   // that layer is gone (the base layer shows)
        const auto& after = m_document.Machine().states;
        if (!name.empty() && state < static_cast<int>(after.size()) && after[static_cast<size_t>(state)].name == name) m_state = state;
    }
    void AnimatorPanel::RequestOpen(uint64_t asset) {
        Show(); if (m_hasDocument && asset == m_asset) return;
        Request(Pending::Open, asset);
    }
    void AnimatorPanel::RequestNew() { Show(); Request(Pending::New); }
    void AnimatorPanel::Request(Pending action, uint64_t asset) {
        // A docked tab can request Close on multiple frames while its modal is up.
        // Keep the original action until Save/Discard/Cancel resolves it.
        if (m_pending != Pending::None) return;
        m_dragNode = -2; m_connecting = false;
        m_document.EndEdit(); m_pending = action; m_pendingAsset = asset;
        if (IsUnsaved()) { m_openGuard = true; Show(); } else ApplyPending();
    }
    bool AnimatorPanel::GuardExit(std::function<void()> continuation) {
        if (!IsUnsaved()) return true;
        m_exitContinuation = std::move(continuation); Request(Pending::Exit); return false;
    }
    void AnimatorPanel::ApplyPending() {
        const auto action = m_pending; const auto asset = m_pendingAsset;
        auto callback = std::move(m_exitContinuation);
        m_exitContinuation = {};
        m_pending = Pending::None; m_pendingAsset = 0;
        m_continueAfterSave = m_openGuard = m_openSaveAs = false;
        if (action == Pending::Open || action == Pending::Reload) Load(asset);
        else if (action == Pending::New) { m_document.New(); m_hasDocument = true; m_asset = 0; m_clipSourceContext = 0; m_savedText.clear(); m_error.clear(); ResetSelection(); m_pan = {45, 175}; m_zoom = 1; m_fitRequested = true;
            m_eventsDisk.clear(); m_eventsUnreadable.clear(); m_timelineTime = 0; m_timelinePlaying = false; }
        else if (action == Pending::Close) m_visible = false;
        else if (action == Pending::Exit && callback) callback();
    }
    void AnimatorPanel::DiscardDraft() {
        // Hiding the window is not a discard: switching assets later still consults
        // this document. Restore the save point even if the pending load fails.
        m_document.DiscardChanges();
        m_clipSourceContext = 0;
        if (!m_asset) m_hasDocument = false; // an abandoned untitled draft has no asset
        m_error.clear(); ResetSelection();
    }
    bool AnimatorPanel::Load(uint64_t asset) {
        const auto* entry = m_core.GetAssets().FindByGuid(xresource::instance_guid{asset});
        std::string text;
        if (!entry || entry->type != AssetType::AnimatorController || entry->sizeBytes > MaxAnimatorControllerBytes ||
            !m_core.GetAssets().ReadText(entry->virtualPath, text)) { m_error = "Could not read controller asset"; return false; }
        if (!m_document.Load(text, m_error)) return false;
        m_eventsDisk.clear(); m_eventsUnreadable.clear(); m_timelineTime = 0; m_timelinePlaying = false;   // the events are read afresh too
        m_savedText = std::move(text); m_asset = asset; m_hasDocument = true; m_clipSourceContext = 0;
        ResetSelection(); m_pan = {45, 175}; m_zoom = 1.0f; m_fitRequested = true; return true;
    }
    uint64_t AnimatorPanel::SelectedClipSourceModel() const {
        const auto inspector = EditorManager::GetInstance().GetPanel<Inspector>(ImguiPanels::INSPECTOR);
        const auto entity = inspector ? inspector->GetSelectedEntity() : kNullEntity;
        const auto& world = m_core.GetWorld();
        if (!world.IsAlive(entity)) return 0;
        const auto* renderer = world.Read<MeshRenderer>(entity);
        const auto* animation = world.Read<AnimatedModel>(entity);
        // A new draft may use the selected model before it has a controller assigned.
        if (!renderer || (m_asset && (!animation || animation->controllerAsset != m_asset))) return 0;
        return renderer->modelAsset;
    }
    uint64_t AnimatorPanel::ClipSourceModel() {
        if (const auto selected = SelectedClipSourceModel()) m_clipSourceContext = selected;
        return m_clipSourceContext ? m_clipSourceContext : m_document.Data().previewModel;
    }
    bool AnimatorPanel::ValidateForSave(std::string& text, uint64_t& sourceModel) {
        if (m_core.GetScenes().IsPlaySessionActive()) { m_error = "Stop Play Mode to save a controller"; return false; }
        m_document.EndEdit();
        m_document.SyncLayers();   // every layer has the parameters (step 6)
        sourceModel = ClipSourceModel();
        const auto model = sourceModel ? m_core.GetResources().GetModel(sourceModel) : nullptr;
        if (sourceModel && !model) {
            m_error = SelectedClipSourceModel() ? "The selected entity's Model could not be loaded. Check MeshRenderer."
                : "Clip source model is missing. Select a model entity or change the source under Advanced.";
            return false;
        }
        if (model) m_document.BindClipNames(*model);   // states keep their clip by name across re-exports
        m_document.SyncBlendFallbacks();                // a blend tree's own clip = its first motion's (older readers play it)
        if (!ValidateAnimatorController(m_document.Data().controller, m_error, model.get())) return false;
        return m_document.Serialize(text, m_error, sourceModel);
    }
    bool AnimatorPanel::Save() {
        if (!m_hasDocument) return false;
        if (!m_asset) { m_openSaveAs = true; return false; }
        std::string text; uint64_t sourceModel = 0;
        if (!ValidateForSave(text, sourceModel)) return false;
        const auto* entry = m_core.GetAssets().FindByGuid(xresource::instance_guid{m_asset});
        std::string onDisk;
        if (!entry || entry->sizeBytes > MaxAnimatorControllerBytes || !m_core.GetAssets().ReadText(entry->virtualPath, onDisk)) {
            m_error = "Controller was removed; use Save As"; return false;
        }
        if (onDisk != m_savedText) { m_error = "Controller changed on disk. Reload it or use Save As to preserve both versions."; return false; }
        // When only the clips' events changed (the Timeline), the controller's file is left as it is: saving an
        // event must not rewrite a controller that Tools/make_controllers.py wrote, in the Editor's own layout.
        const bool controller = m_document.ControllerDirty();
        if (controller && !m_core.GetResources().SaveAnimatorController(m_asset, text, &m_error)) return false;
        const auto unsaved = SaveEvents();   // the clips' events edited in the Timeline (step 4)
        if (controller) m_savedText = text;
        m_document.MarkSaved(controller ? std::optional<uint64_t>(sourceModel) : std::nullopt);
        for (const auto& [model, saved] : unsaved) m_document.KeepEventsUnsaved(model, saved);
        return unsaved.empty();
    }
    bool AnimatorPanel::SaveAs(const std::string& path) {
        std::string text; uint64_t sourceModel = 0;
        if (!m_hasDocument || !ValidateForSave(text, sourceModel)) return false;
        const auto id = m_core.GetResources().CreateAnimatorControllerAsset(path, text, &m_error);
        if (!id) return false;
        const auto unsaved = SaveEvents();
        m_asset = id; m_savedText = std::move(text); m_document.MarkSaved(sourceModel);
        for (const auto& [model, saved] : unsaved) m_document.KeepEventsUnsaved(model, saved);
        if (auto browser = EditorManager::GetInstance().GetPanel<AssetBrowser>(ImguiPanels::ASSETBROWSER)) browser->Refresh();
        return true;
    }
    void AnimatorPanel::Update(float) {
        m_previewDrawn = false;
        if (!m_visible) { m_focused = false; if (m_preview) m_preview->Hide(); return; }
        bool open = true;
        const bool playing = m_core.GetScenes().IsPlaySessionActive();
        ImGui::PushStyleVar(ImGuiStyleVar_WindowPadding, m_windowPadding);
        const bool expanded = ImGui::Begin(m_panelName.c_str(), &open, m_flags | (IsUnsaved() ? ImGuiWindowFlags_UnsavedDocument : 0));
        m_focused = ImGui::IsWindowFocused(ImGuiFocusedFlags_RootAndChildWindows);
        if (expanded) {
            m_document.BeginEdit();
            m_document.SyncLayers();   // the layers' copies of the parameters (step 6)
            if (m_focused && !ImGui::IsPopupOpen("", ImGuiPopupFlags_AnyPopupId | ImGuiPopupFlags_AnyPopupLevel)) {
                if (!playing && ImGui::Shortcut(ImGuiMod_Ctrl | ImGuiKey_S)) Save();
                if (!playing && !ImGui::GetIO().WantTextInput) {
                    if (ImGui::Shortcut(ImGuiMod_Ctrl | ImGuiKey_Z)) UndoRedo(false);
                    if (ImGui::Shortcut(ImGuiMod_Ctrl | ImGuiKey_Y) || ImGui::Shortcut(ImGuiMod_Ctrl | ImGuiMod_Shift | ImGuiKey_Z)) UndoRedo(true);
                    if (ImGui::Shortcut(ImGuiMod_Ctrl | ImGuiKey_N)) RequestNew();
                }
                if (ImGui::Shortcut(ImGuiMod_Ctrl | ImGuiKey_O)) ImGui::OpenPopup("Choose controller");
            }
            DrawToolbar(playing);
            if (!m_error.empty()) { ImGui::PushStyleColor(ImGuiCol_Text, IM_COL32(255, 140, 110, 255)); ImGui::TextWrapped("%s", m_error.c_str()); ImGui::PopStyleColor(); }
            if (m_hasDocument) {
                const float fullWidth = ImGui::GetContentRegionAvail().x;
                const float left = fullWidth > 780 ? 185.0f : 150.0f;
                const float right = fullWidth > 780 ? 285.0f : 230.0f;
                ImGui::BeginChild("Parameters", {left, 0}, ImGuiChildFlags_Borders); DrawParameters(playing); ImGui::EndChild();
                ImGui::SameLine();
                // The middle column: the graph, and the Timeline under it (step 4), with a bar between them to drag.
                ImGui::BeginChild("GraphColumn", {std::max(90.0f, fullWidth - left - right - ImGui::GetStyle().ItemSpacing.x * 2), 0}, ImGuiChildFlags_None,
                                  ImGuiWindowFlags_NoScrollbar | ImGuiWindowFlags_NoScrollWithMouse);
                {
                    const float height = ImGui::GetContentRegionAvail().y, header = ImGui::GetFrameHeightWithSpacing() + 8;
                    const float timeline = m_timelineOpen ? std::clamp(m_timelineHeight, 120.0f, std::max(120.0f, height - 140)) : header;
                    const float top = std::max(60.0f, height - timeline - 6);
                    // The graph and, beside it, the preview (step 4b), with a bar between them to drag; folded, the
                    // preview is a strip with an arrow to open it again.
                    const float width = ImGui::GetContentRegionAvail().x;
                    const float strip = ImGui::GetFrameHeight() + 10;
                    const float most = std::max(160.0f, width - 200);
                    const float preview = m_previewOpen ? std::clamp(m_previewWidth, 160.0f, most) : strip;
                    ImGui::BeginChild("Graph", {std::max(60.0f, width - preview - 6), top}, ImGuiChildFlags_Borders,
                                      ImGuiWindowFlags_NoScrollbar | ImGuiWindowFlags_NoScrollWithMouse); DrawCanvas(playing); ImGui::EndChild();
                    ImGui::SameLine(0, 0);
                    ImGui::InvisibleButton("##PreviewSplitter", {6, top});
                    if (m_previewOpen && (ImGui::IsItemHovered() || ImGui::IsItemActive())) ImGui::SetMouseCursor(ImGuiMouseCursor_ResizeEW);
                    if (ImGui::IsItemActive() && m_previewOpen) m_previewWidth = std::clamp(preview - ImGui::GetIO().MouseDelta.x, 160.0f, most);
                    ImGui::SameLine(0, 0);
                    ImGui::BeginChild("Preview", {0, top}, ImGuiChildFlags_Borders, ImGuiWindowFlags_NoScrollbar | ImGuiWindowFlags_NoScrollWithMouse);
                    DrawPreview(playing);
                    ImGui::EndChild();
                    ImGui::InvisibleButton("##TimelineSplitter", {-1, 4});
                    if (ImGui::IsItemHovered() || ImGui::IsItemActive()) ImGui::SetMouseCursor(ImGuiMouseCursor_ResizeNS);
                    if (ImGui::IsItemActive() && m_timelineOpen) m_timelineHeight = std::clamp(timeline - ImGui::GetIO().MouseDelta.y, 120.0f, std::max(120.0f, height - 140));
                    ImGui::BeginChild("Timeline", {0, 0}, ImGuiChildFlags_Borders, ImGuiWindowFlags_NoScrollbar | ImGuiWindowFlags_NoScrollWithMouse);
                    DrawTimeline(playing);
                    ImGui::EndChild();
                }
                ImGui::EndChild();
                ImGui::SameLine();
                ImGui::BeginChild("Properties", {0, 0}, ImGuiChildFlags_Borders); DrawDetails(playing); DrawLive(); ImGui::EndChild();
            } else ImGui::TextWrapped("Create a controller, open one from the picker, double-click an .animcontroller in Assets, or choose Use Selected Entity.");
            m_document.EndEdit(ImGui::IsAnyItemActive() || m_dragNode != -2);
        }
        // Queue a tab/window close before resolving its modal, so Cancel or a
        // successful Save/Discard cannot be replaced by the same close afterward.
        if (!open) Request(Pending::Close);
        DrawDialogs(playing);
        ImGui::End(); ImGui::PopStyleVar();
        if (!m_previewDrawn && m_preview) m_preview->Hide();   // folded, collapsed, nothing to show, or Play
    }
    void AnimatorPanel::DrawToolbar(bool playing) {
        ImGui::BeginDisabled(playing);
        if (ImGui::Button("New")) RequestNew();
        ImGui::EndDisabled(); ImGui::SameLine();
        if (ImGui::Button("Open")) ImGui::OpenPopup("Choose controller");
        if (ImGui::BeginPopup("Choose controller")) {
            for (const auto& asset : m_core.GetResources().List(ResourceKind::AnimatorController)) {
                ImGui::PushID(static_cast<int>(asset.id));
                if (ImGui::Selectable(asset.name.c_str(), m_asset == asset.id)) RequestOpen(asset.id);
                ImGui::PopID();
            }
            ImGui::EndPopup();
        }
        ImGui::SameLine();
        if (ImGui::Button("Use Selected Entity")) {
            auto inspector = EditorManager::GetInstance().GetPanel<Inspector>(ImguiPanels::INSPECTOR);
            const auto entity = inspector ? inspector->GetSelectedEntity() : kNullEntity;
            const auto* animation = m_core.GetWorld().IsAlive(entity) ? m_core.GetWorld().Read<AnimatedModel>(entity) : nullptr;
            if (animation && animation->controllerAsset) RequestOpen(animation->controllerAsset);
            else m_error = "Select an entity with an assigned Animator Controller";
        }
        ImGui::BeginDisabled(playing || !m_hasDocument);
        if (ImGui::Button("Save")) Save(); ImGui::SameLine();
        if (ImGui::Button("Save As")) { m_openSaveAs = true; m_continueAfterSave = false; }
        ImGui::SameLine();
        ImGui::BeginDisabled(!m_asset);
        if (ImGui::Button("Reload")) Request(Pending::Reload, m_asset);
        ImGui::EndDisabled(); ImGui::SameLine();
        ImGui::BeginDisabled(!m_document.CanUndo()); if (ImGui::Button("Undo")) UndoRedo(false); ImGui::EndDisabled(); ImGui::SameLine();
        ImGui::BeginDisabled(!m_document.CanRedo()); if (ImGui::Button("Redo")) UndoRedo(true); ImGui::EndDisabled();
        ImGui::EndDisabled();
        if (m_hasDocument) ImGui::TextWrapped("%s%s", m_asset ? m_core.GetResources().GetName(m_asset).c_str() : "New controller", IsUnsaved() ? " *" : "");
        // A controller a tool wrote (22 Dec 2026): say so before it is changed. Saving it here makes it the user's
        // (the tool then leaves the file alone); events on the Timeline are the clips' and are not part of this.
        if (m_hasDocument && !m_document.GeneratedBy().empty()) {
            ImGui::PushStyleColor(ImGuiCol_Text, IM_COL32(240, 200, 120, 255));
            ImGui::TextWrapped("Written by %s. If you change and save it here it becomes yours: the script will no longer update it "
                               "(run it with --force to get the script's version back). Events on the Timeline are saved to the clips and do not count.",
                               m_document.GeneratedBy().c_str());
            ImGui::PopStyleColor();
        }
        if (playing) ImGui::TextDisabled("Play Mode: graph authoring is read-only; live parameters remain available.");
    }
    void AnimatorPanel::DrawParameters(bool readOnly) {
        auto& c = m_document.Data().controller;
        ImGui::SeparatorText("Parameters");
        ImGui::BeginDisabled(readOnly);
        if (ImGui::Button("+ Parameter") && c.parameters.size() < 4096) {
            size_t index = c.parameters.size() + 1; std::string name;
            do { name = "Parameter " + std::to_string(index++); } while (std::any_of(c.parameters.begin(), c.parameters.end(), [&](const auto& p) { return p.name == name; }));
            c.parameters.push_back({name}); m_parameter = static_cast<int>(c.parameters.size() - 1);
        }
        for (int i = 0; i < static_cast<int>(c.parameters.size()); ++i) {
            ImGui::PushID(i);
            if (ImGui::Selectable(c.parameters[i].name.c_str(), m_parameter == i)) m_parameter = i;
            ImGui::PopID();
        }
        if (m_parameter >= 0 && m_parameter < static_cast<int>(c.parameters.size())) {
            auto& p = c.parameters[m_parameter];
            ImGui::Separator(); ImGui::SetNextItemWidth(-1); EditText("##ParameterName", p.name);
            int type = static_cast<int>(p.type);
            ImGui::SetNextItemWidth(-1);
            if (ImGui::Combo("##Type", &type, parameterTypes, 4)) m_document.ChangeParameterType(static_cast<uint32_t>(m_parameter), static_cast<AnimatorParameterType>(type));
            ImGui::SetNextItemWidth(-1);
            if (p.type == AnimatorParameterType::Float) ImGui::DragFloat("##DefaultFloat", &p.initial.number, .01f);
            else if (p.type == AnimatorParameterType::Integer) ImGui::InputInt("##DefaultInteger", &p.initial.integer);
            else if (p.type == AnimatorParameterType::Bool) ImGui::Checkbox("Default", &p.initial.boolean);
            else {
                ImGui::TextDisabled("Trigger starts unset");
                ImGui::Checkbox("Reset when the state changes", &p.resetOnStateChange);
                ImGui::SetItemTooltip("Cleared when any state change starts, if no transition used it by then, so a trigger fired at the wrong moment does not go off later in another state.\nWith layers: a trigger only layers test is cleared when their states change, not the base layer's.");
            }
            ImGui::TextDisabled("Authored default");
            ImGui::TextWrapped("Deleting a parameter also removes conditions that reference it. Undo restores both.");
            if (ImGui::Button("Delete parameter")) { m_document.RemoveParameter(static_cast<uint32_t>(m_parameter)); m_parameter = -1; }
        }
        ImGui::EndDisabled();
    }
    // ---- Layers (animation plan step 6) ----
    void AnimatorPanel::SelectLayer(int layer) {
        m_document.EndEdit();
        m_document.SelectLayer(layer);
        ResetSelection();
        m_fitRequested = true;
    }
    void AnimatorPanel::DrawLayers(bool readOnly) {
        auto& c = m_document.Data().controller;
        const int count = static_cast<int>(c.layers.size()), selected = m_document.Layer();
        int moveFrom = -1, moveTo = -1, remove = -1;
        // One tab per state machine, bottom first: Base Layer, then each layer in the order they go on.
        for (int layer = -1; layer < count; ++layer) {
            const char* name = layer < 0 ? "Base Layer" : c.layers[static_cast<size_t>(layer)].name.c_str();
            if (layer >= 0) NextToolbarItem(name);
            ImGui::PushID(layer + 1);
            const bool chosen = layer == selected;
            if (chosen) ImGui::PushStyleColor(ImGuiCol_Button, ImGui::GetStyleColorVec4(ImGuiCol_ButtonActive));
            if (ImGui::Button(name) && !chosen) SelectLayer(layer);
            if (chosen) ImGui::PopStyleColor();
            if (layer < 0) ImGui::SetItemTooltip("The base layer: the whole body. Layers to its right go on top of it, in order.");
            else {
                const auto& l = c.layers[static_cast<size_t>(layer)];
                ImGui::SetItemTooltip("%s layer, weight %.2f, %s. Right-click to move or delete it.",
                                      l.blend == AnimatorLayerBlend::Additive ? "Additive" : "Override", l.weight,
                                      l.mask.empty() ? "every bone" : (std::to_string(l.mask.size()) + " bones").c_str());
                if (!readOnly && ImGui::BeginPopupContextItem("Layer actions")) {
                    if (ImGui::MenuItem("Move left (goes on earlier)", nullptr, false, layer > 0)) { moveFrom = layer; moveTo = layer - 1; }
                    if (ImGui::MenuItem("Move right (goes on later)", nullptr, false, layer + 1 < count)) { moveFrom = layer; moveTo = layer + 1; }
                    ImGui::Separator();
                    if (ImGui::MenuItem("Delete layer")) remove = layer;
                    ImGui::EndPopup();
                }
            }
            ImGui::PopID();
        }
        NextToolbarItem("+ Layer");
        ImGui::BeginDisabled(readOnly || count >= 16);
        if (ImGui::Button("+ Layer")) ImGui::OpenPopup("Add layer");
        ImGui::EndDisabled();
        ImGui::SetItemTooltip("A layer runs its own states on the same parameters, on top of the layers below it.");
        if (ImGui::BeginPopup("Add layer")) {
            int added = -1;
            if (ImGui::MenuItem("Additive layer")) added = m_document.AddLayer(AnimatorLayerBlend::Additive);
            ImGui::SetItemTooltip("Adds what its clips do since their first frame to the pose below: a recoil, a flinch, breathing.");
            if (ImGui::MenuItem("Override layer")) added = m_document.AddLayer(AnimatorLayerBlend::Override);
            ImGui::SetItemTooltip("Its pose replaces the pose below on the bones of its mask: an aim, a weapon held a certain way.");
            if (added >= 0) SelectLayer(added);
            ImGui::EndPopup();
        }
        if (moveFrom >= 0) { m_document.MoveLayer(moveFrom, moveTo); SelectLayer(m_document.Layer()); }
        if (remove >= 0) { m_document.RemoveLayer(remove); SelectLayer(m_document.Layer()); }
    }
    void AnimatorPanel::DrawLayerSettings(bool readOnly) {
        auto& c = m_document.Data().controller;
        const int index = m_document.Layer();
        if (index < 0 || index >= static_cast<int>(c.layers.size())) return;
        auto& layer = c.layers[static_cast<size_t>(index)];
        ImGui::SeparatorText("Layer");
        ImGui::BeginDisabled(readOnly);
        EditText("Name##Layer", layer.name);
        const char* blends[] = {"Override", "Additive"};
        int blend = static_cast<int>(layer.blend);
        if (ImGui::Combo("Blend##Layer", &blend, blends, 2)) layer.blend = static_cast<AnimatorLayerBlend>(blend);
        ImGui::SetItemTooltip("Override: its pose replaces the pose below (by its weight).\nAdditive: what its clips do since their first frame is added to the pose below, so a recoil goes on top of a swing.");
        ImGui::SliderFloat("Weight##Layer", &layer.weight, 0.0f, 1.0f, "%.2f", ImGuiSliderFlags_AlwaysClamp);
        ImGui::SetItemTooltip("How much of it shows (0..1). Scripts can change it while playing: Animator.SetLayerWeight.");
        // The mask: which bones it moves, each by itself (children still follow their parents).
        auto& mask = layer.mask;
        const auto has = [&](const std::string& bone) { return std::find(mask.begin(), mask.end(), bone) != mask.end(); };
        const auto set = [&](const std::string& bone, bool on) {
            if (bone.empty()) return;
            const auto at = std::find(mask.begin(), mask.end(), bone);
            if (on && at == mask.end() && mask.size() < 4096) mask.push_back(bone);
            if (!on && at != mask.end()) mask.erase(at);
        };
        ImGui::Text("Mask: %s", mask.empty() ? "every bone" : (std::to_string(mask.size()) + (mask.size() == 1 ? " bone" : " bones")).c_str());
        ImGui::SameLine();
        ImGui::BeginDisabled(mask.empty());
        if (ImGui::SmallButton("Every bone")) mask.clear();
        ImGui::EndDisabled();
        ImGui::SetItemTooltip("An empty mask moves every bone.");
        const auto source = ClipSourceModel();
        const auto model = source ? m_core.GetResources().GetModel(source) : nullptr;
        if (model && !model->nodes.empty()) {
            ImGui::TextDisabled("Ticked bones move; right-click a bone for its children too.");
            ImGui::BeginChild("Mask", {0, 190}, ImGuiChildFlags_Borders | ImGuiChildFlags_ResizeY);
            const auto subtree = [&](auto&& self, uint32_t node, bool on) -> void {
                set(model->nodes[node].name, on);
                for (uint32_t child : model->nodes[node].children) if (child < model->nodes.size()) self(self, child, on);
            };
            const auto row = [&](auto&& self, uint32_t node, int depth) -> void {
                if (depth > 64) return;
                const auto& n = model->nodes[node];
                ImGui::PushID(static_cast<int>(node));
                bool on = has(n.name);
                ImGui::BeginDisabled(n.name.empty());
                if (ImGui::Checkbox("##on", &on)) set(n.name, on);
                ImGui::EndDisabled();
                ImGui::SameLine();
                const bool leaf = n.children.empty();
                ImGuiTreeNodeFlags flags = ImGuiTreeNodeFlags_SpanAvailWidth | ImGuiTreeNodeFlags_OpenOnArrow;
                if (leaf) flags |= ImGuiTreeNodeFlags_Leaf | ImGuiTreeNodeFlags_NoTreePushOnOpen;
                if (depth < 3) flags |= ImGuiTreeNodeFlags_DefaultOpen;
                const bool open = ImGui::TreeNodeEx("##bone", flags, "%s", n.name.empty() ? "(unnamed)" : n.name.c_str());
                if (ImGui::BeginPopupContextItem("Bone")) {
                    if (ImGui::MenuItem("Tick it and its children")) subtree(subtree, node, true);
                    if (ImGui::MenuItem("Untick it and its children")) subtree(subtree, node, false);
                    ImGui::EndPopup();
                }
                if (open && !leaf) {
                    for (uint32_t child : n.children) if (child < model->nodes.size()) self(self, child, depth + 1);
                    ImGui::TreePop();
                }
                ImGui::PopID();
            };
            for (uint32_t node = 0; node < model->nodes.size(); ++node)
                if (model->nodes[node].parent == InvalidModelIndex) row(row, node, 0);
            ImGui::EndChild();
            // Names the model does not have (another model's bones, or renamed ones): said, and removable.
            int drop = -1;
            for (int i = 0; i < static_cast<int>(mask.size()); ++i) {
                const auto& bone = mask[static_cast<size_t>(i)];
                if (std::any_of(model->nodes.begin(), model->nodes.end(), [&](const auto& n) { return n.name == bone; })) continue;
                ImGui::PushID(i);
                ImGui::PushStyleColor(ImGuiCol_Text, IM_COL32(255, 140, 110, 255));
                ImGui::TextWrapped("'%s' is not in this model", bone.c_str());
                ImGui::PopStyleColor();
                ImGui::SameLine(); if (ImGui::SmallButton("x")) drop = i;
                ImGui::PopID();
            }
            if (drop >= 0) mask.erase(mask.begin() + drop);
        } else {
            // No model to show: one bone name per line (from the mask, but as typed while it is being typed in).
            if (m_maskTextLayer != index || !m_maskTextActive) {
                m_maskText.clear();
                for (const auto& bone : mask) m_maskText += bone + "\n";
            }
            ImGui::TextDisabled("One bone name per line (choose a clip source model to tick them instead).");
            std::vector<char> buffer(m_maskText.size() + 4096, 0);
            std::copy(m_maskText.begin(), m_maskText.end(), buffer.begin());
            if (ImGui::InputTextMultiline("##MaskText", buffer.data(), buffer.size(), {-1, 120})) {
                m_maskText = buffer.data();
                std::vector<std::string> bones;
                size_t at = 0;
                while (at <= m_maskText.size()) {
                    size_t end = m_maskText.find('\n', at);
                    if (end == std::string::npos) end = m_maskText.size();
                    std::string bone = m_maskText.substr(at, end - at);
                    while (!bone.empty() && (bone.back() == '\r' || bone.back() == ' ' || bone.back() == '\t')) bone.pop_back();
                    while (!bone.empty() && (bone.front() == ' ' || bone.front() == '\t')) bone.erase(bone.begin());
                    if (!bone.empty() && bone.size() <= 1024 && std::find(bones.begin(), bones.end(), bone) == bones.end() && bones.size() < 4096)
                        bones.push_back(std::move(bone));
                    at = end + 1;
                }
                mask = std::move(bones);
            }
            m_maskTextActive = ImGui::IsItemActive();
            m_maskTextLayer = index;
        }
        ImGui::EndDisabled();
    }
    void AnimatorPanel::DeleteSelection() {
        auto& c = m_document.Machine();
        if (m_transition >= 0 && m_transition < static_cast<int>(c.transitions.size())) c.transitions.erase(c.transitions.begin() + m_transition);
        else if (m_state >= 0) m_document.RemoveState(static_cast<uint32_t>(m_state));
        m_state = m_transition = -1; m_anySelected = m_connecting = false;
    }
    void AnimatorPanel::DrawCanvas(bool readOnly) {
        DrawLayers(readOnly);   // step 6: which layer's graph this is
        auto& c = m_document.Machine();
        auto& positions = m_document.Positions();
        auto& anyState = m_document.AnyState();
        const bool onLayer = m_document.Layer() >= 0;
        ImGui::BeginDisabled(readOnly);
        if (ImGui::Button("+ State")) { m_state = static_cast<int>(m_document.AddState({-m_pan.x / m_zoom + 40, -m_pan.y / m_zoom + 50})); m_transition = -1; m_anySelected = false; }
        NextToolbarItem("Add Animation");
        const auto source = ClipSourceModel();
        const auto model = source ? m_core.GetResources().GetModel(source) : nullptr;
        ImGui::BeginDisabled(!model || model->animations.empty());
        if (ImGui::Button("Add Animation")) ImGui::OpenPopup("Add animation clip");
        if (ImGui::BeginPopup("Add animation clip")) {
            if (model) for (uint32_t clip = 0; clip < model->animations.size(); ++clip) {
                ImGui::PushID(static_cast<int>(clip));
                const auto name = std::to_string(clip) + ": " + model->animations[clip].name;
                if (ImGui::Selectable(name.c_str())) {
                    m_state = static_cast<int>(m_document.AddClipState(*model, clip, {-m_pan.x / m_zoom + 40, -m_pan.y / m_zoom + 50}));
                    m_transition = -1; m_anySelected = false; m_fitRequested = true;
                }
                ImGui::PopID();
            }
            ImGui::EndPopup();
        }
        NextToolbarItem("Add Missing Clips");
        if (ImGui::Button("Add Missing Clips")) {
            float bottom = 0;
            for (auto p : positions) bottom = std::max(bottom, p.y + 150);
            if (m_document.AddMissingClips(*model, {0, bottom})) m_fitRequested = true;
        }
        ImGui::SetItemTooltip("Create a node for every clip not already used in this controller. One Undo restores the graph.");
        ImGui::EndDisabled();
        ImGui::EndDisabled(); NextToolbarItem("Fit");
        bool fit = ImGui::Button("Fit");
        if (m_fitRequested) {
            m_fitRequested = false; const auto space = ImGui::GetContentRegionAvail();
            const auto outside = [&](AnimatorGraphPoint p) { return m_pan.x + p.x * m_zoom < 0 || m_pan.y + p.y * m_zoom < 0 || m_pan.x + (p.x + 200) * m_zoom > space.x || m_pan.y + (p.y + 85) * m_zoom > space.y - 50; };
            fit = fit || outside(anyState) || std::any_of(positions.begin(), positions.end(), outside);
        }
        if (fit) {
            float minX = anyState.x, minY = anyState.y, maxX = minX + 200, maxY = minY + 85;
            for (auto p : positions) { minX = std::min(minX, p.x); minY = std::min(minY, p.y); maxX = std::max(maxX, p.x + 200); maxY = std::max(maxY, p.y + 85); }
            const auto size = ImGui::GetContentRegionAvail();
            m_zoom = std::clamp(std::min((size.x - 30) / (maxX - minX), (size.y - 50) / (maxY - minY)), .25f, 1.5f);
            m_pan = {15 - minX * m_zoom, 15 - minY * m_zoom};
        }
        ImGui::TextWrapped(m_connecting ? "Choose a destination. Esc cancels." : "Drag nodes. Connect from the right dot. Middle drag pans; wheel zooms.");
        const ImVec2 origin = ImGui::GetCursorScreenPos();
        const auto avail = ImGui::GetContentRegionAvail(); const ImVec2 size{std::max(avail.x, 1.0f), std::max(avail.y, 1.0f)};
        ImGui::InvisibleButton("Canvas", size, ImGuiButtonFlags_MouseButtonLeft | ImGuiButtonFlags_MouseButtonMiddle | ImGuiButtonFlags_MouseButtonRight);
        const bool hover = ImGui::IsItemHovered();
        auto& io = ImGui::GetIO(); const ImVec2 mouse = io.MousePos;
        if (hover && io.MouseWheel != 0) {
            const float zoom = std::clamp(m_zoom * std::pow(1.15f, io.MouseWheel), .25f, 2.0f);
            m_pan = Sub(Sub(mouse, origin), Mul(Sub(Sub(mouse, origin), m_pan), zoom / m_zoom)); m_zoom = zoom;
        }
        if (ImGui::IsItemActive() && ImGui::IsMouseDragging(ImGuiMouseButton_Middle)) m_pan = Add(m_pan, io.MouseDelta);
        const auto screen = [&](AnimatorGraphPoint p) { return Add(origin, Add(m_pan, {p.x * m_zoom, p.y * m_zoom})); };
        const auto point = [&](int node) { return node < 0 ? anyState : positions[node]; };
        const ImVec2 nodeSize{200 * m_zoom, 85 * m_zoom};
        int hovered = -2; bool port = false;
        for (int i = -1; i < static_cast<int>(positions.size()); ++i) {
            const auto p = screen(point(i));
            if (Inside(mouse, p, Add(p, nodeSize))) { hovered = i; port = false; }
            const auto dot = Add(p, {nodeSize.x, nodeSize.y * .5f});
            if (LengthSq(Sub(mouse, dot)) < std::pow(std::max(8.0f, 9 * m_zoom), 2)) { hovered = i; port = true; }
        }
        auto* draw = ImGui::GetWindowDrawList(); const auto end = Add(origin, size);
        draw->PushClipRect(origin, end, true); draw->AddRectFilled(origin, end, IM_COL32(26, 29, 35, 255));
        const float grid = 40 * m_zoom;
        for (float x = std::fmod(m_pan.x, grid); x < size.x; x += grid) draw->AddLine({origin.x + x, origin.y}, {origin.x + x, end.y}, IM_COL32(42, 45, 53, 255));
        for (float y = std::fmod(m_pan.y, grid); y < size.y; y += grid) draw->AddLine({origin.x, origin.y + y}, {end.x, origin.y + y}, IM_COL32(42, 45, 53, 255));
        struct EdgeLabel { ImVec2 position; int index; ImU32 colour; };
        std::vector<EdgeLabel> edgeLabels;
        std::unordered_map<uint64_t, std::pair<int, int>> edgeLanes;
        edgeLanes.reserve(c.transitions.size());
        const auto edgeKey = [](const auto& t) { return (uint64_t(t.from) << 32) | t.to; };
        for (const auto& t : c.transitions) ++edgeLanes[edgeKey(t)].first;
        int edgeHover = -1; float closest = 8.0f * 8;
        for (int i = 0; i < static_cast<int>(c.transitions.size()); ++i) {
            const auto& t = c.transitions[i]; if (t.to >= positions.size() || (t.from != InvalidModelIndex && t.from >= positions.size())) continue;
            const auto start = screen(t.from == InvalidModelIndex ? anyState : positions[t.from]); const auto finish = screen(positions[t.to]);
            ImVec2 a = Add(start, {nodeSize.x, nodeSize.y * .5f}), b = Add(finish, {0, nodeSize.y * .5f});
            auto& lanes = edgeLanes[edgeKey(t)]; const int siblings = lanes.first, ordinal = lanes.second++;
            const float lane = (float(ordinal) - float(siblings - 1) * .5f) * 48 * m_zoom;
            const float bend = std::max(10 * m_zoom, std::abs(b.x - a.x) * .45f);
            ImVec2 p = Add(a, {bend, 0}), q = Add(b, {-bend, 0});
            p.y += lane; q.y += lane;
            if (b.x < a.x) {
                a = Add(start, {nodeSize.x * .5f, nodeSize.y}); b = Add(finish, {nodeSize.x * .5f, nodeSize.y});
                const float routeY = std::max(a.y, b.y) + (80 + ordinal * 35) * m_zoom;
                p = {a.x, routeY}; q = {b.x, routeY};
            }
            if (t.from == t.to) { a = Add(start, {nodeSize.x, nodeSize.y * .25f}); b = Add(start, {nodeSize.x, nodeSize.y * .75f}); p = Add(a, {(90 + ordinal * 35) * m_zoom, -50 * m_zoom}); q = Add(b, {(90 + ordinal * 35) * m_zoom, 50 * m_zoom}); }
            if (std::min({a.x, b.x, p.x, q.x}) > end.x || std::max({a.x, b.x, p.x, q.x}) < origin.x ||
                std::min({a.y, b.y, p.y, q.y}) > end.y || std::max({a.y, b.y, p.y, q.y}) < origin.y) continue;
            const auto curve = [&](float u) { float v = 1 - u; return Add(Add(Mul(a, v*v*v), Mul(p, 3*v*v*u)), Add(Mul(q, 3*v*u*u), Mul(b, u*u*u))); };
            const auto colour = i == m_transition ? IM_COL32(255, 200, 90, 255) : IM_COL32(140, 159, 182, 255);
            draw->AddBezierCubic(a, p, q, b, colour, i == m_transition ? 3.0f : 1.7f);
            const auto mid = curve(.5f); auto direction = Sub(curve(.53f), curve(.47f)); const float length = std::sqrt(LengthSq(direction));
            if (length > 0) { direction = Mul(direction, 1 / length); const ImVec2 normal{-direction.y, direction.x}; draw->AddTriangleFilled(Add(mid, Mul(direction, 7)), Add(Sub(mid, Mul(direction, 6)), Mul(normal, 5)), Sub(Sub(mid, Mul(direction, 6)), Mul(normal, 5)), colour); }
            if (m_zoom >= .65f) edgeLabels.push_back({Add(mid, {0, 10}), i, colour});
            if (hover && hovered == -2) {
                auto previous = a;
                for (int sample = 1; sample <= 40; ++sample) {
                    const auto at = curve(float(sample) / 40); const auto segment = Sub(at, previous); const auto relative = Sub(mouse, previous);
                    const float lengthSq = LengthSq(segment);
                    const float along = lengthSq > 0 ? std::clamp((relative.x * segment.x + relative.y * segment.y) / lengthSq, 0.0f, 1.0f) : 0.0f;
                    const float distance = LengthSq(Sub(mouse, Add(previous, Mul(segment, along))));
                    if (distance < closest) { edgeHover = i; closest = distance; }
                    previous = at;
                }
            }
        }
        const uint32_t current = LiveCurrent(), next = LiveNext();
        for (int i = -1; i < static_cast<int>(positions.size()); ++i) {
            const auto p = screen(point(i)); const auto bottom = Add(p, nodeSize);
            if (p.x > end.x || bottom.x < origin.x || p.y > end.y || bottom.y < origin.y) continue;
            const bool selected = i == -1 ? m_anySelected : m_state == i;
            const bool active = i >= 0 && current == static_cast<uint32_t>(i), destination = i >= 0 && next == static_cast<uint32_t>(i);
            ImU32 fill = i < 0 ? IM_COL32(68, 54, 100, 255) : static_cast<uint32_t>(i) == c.entryState ? IM_COL32(112, 79, 34, 255) : IM_COL32(53, 62, 78, 255);
            if (active) fill = IM_COL32(35, 100, 66, 255); else if (destination) fill = IM_COL32(32, 86, 115, 255);
            draw->AddRectFilled(p, bottom, fill, 6); draw->AddRect(p, bottom, selected ? IM_COL32(255, 215, 120, 255) : IM_COL32(126, 141, 162, 255), 6, 0, selected ? 3.0f : 1.2f);
            draw->PushClipRect(Add(p, {7, 3}), Sub(bottom, {6, 3}), true);
            const char* name = i < 0 ? "Any State" : c.states[i].name.c_str();
            draw->AddText(ImGui::GetFont(), ImGui::GetFontSize() * m_zoom, Add(p, {10 * m_zoom, 9 * m_zoom}), IM_COL32(245, 246, 249, 255), name);
            std::string info = i < 0 ? "Source only" : c.states[i].clip == InvalidModelIndex && c.states[i].clipName.empty() ? (onLayer ? "Empty: shows the pose below" : "Rest pose") :
                !c.states[i].clipName.empty() ? c.states[i].clipName : "Clip " + std::to_string(c.states[i].clip);
            if (i >= 0 && c.states[i].IsBlendTree()) {   // a blend tree: its axes and how many motions
                const auto& b = c.states[i].blend;
                const auto axis = [&](uint32_t p) { return p < c.parameters.size() ? c.parameters[p].name : std::string("?"); };
                info = std::string(b.type == AnimatorBlendType::Freeform2D ? "Blend 2D: " + axis(b.parameterX) + ", " + axis(b.parameterY)
                                                                            : "Blend: " + axis(b.parameterX)) +
                       " (" + std::to_string(b.motions.size()) + ")";
            }
            if (i >= 0 && static_cast<uint32_t>(i) == c.entryState) info += " | Entry";
            if (active) info += " | Current"; if (destination) info += " | Next";
            if (i >= 0 && StateHasEvents(static_cast<uint32_t>(i))) {   // its clip has events (step 4): a small diamond, top right
                const ImVec2 at = Add(p, {nodeSize.x - 14 * m_zoom, 12 * m_zoom}); const float r = std::max(3.0f, 5 * m_zoom);
                draw->AddQuadFilled({at.x, at.y - r}, {at.x + r, at.y}, {at.x, at.y + r}, {at.x - r, at.y}, IM_COL32(240, 208, 125, 255));
            }
            draw->AddText(ImGui::GetFont(), ImGui::GetFontSize() * .85f * m_zoom, Add(p, {10 * m_zoom, 43 * m_zoom}), IM_COL32(210, 215, 224, 255), info.c_str());
            draw->PopClipRect(); draw->AddCircleFilled(Add(p, {nodeSize.x, nodeSize.y * .5f}), std::max(4.0f, 6 * m_zoom), IM_COL32(240, 208, 125, 255));
        }
        for (const auto& label : edgeLabels) {
            const auto text = "#" + std::to_string(label.index); const auto textSize = ImGui::CalcTextSize(text.c_str());
            const auto p = Sub(label.position, Mul(textSize, .5f));
            draw->AddRectFilled(Sub(p, {2, 1}), Add(Add(p, textSize), {2, 1}), IM_COL32(26, 29, 35, 245), 2);
            draw->AddText(p, label.colour, text.c_str());
            if (hover && hovered == -2 && Inside(mouse, Sub(p, {3, 3}), Add(Add(p, textSize), {3, 3}))) { edgeHover = label.index; closest = 0; }
        }
        if (m_connecting && (m_connectFrom == InvalidModelIndex || m_connectFrom < positions.size())) {
            auto start = Add(screen(m_connectFrom == InvalidModelIndex ? anyState : positions[m_connectFrom]), {nodeSize.x, nodeSize.y * .5f});
            draw->AddLine(start, mouse, IM_COL32(255, 215, 110, 255), 2);
        }
        draw->PopClipRect();
        if (hover && ImGui::IsMouseClicked(ImGuiMouseButton_Left)) {
            if (!readOnly && port) { m_connecting = true; m_connectFrom = hovered < 0 ? InvalidModelIndex : static_cast<uint32_t>(hovered); }
            else if (!m_connecting) {
                m_state = hovered >= 0 ? hovered : -1; m_anySelected = hovered == -1; m_transition = hovered == -2 ? edgeHover : -1;
                if (!readOnly && hovered >= -1) m_dragNode = hovered;
            }
        }
        // Selecting a node must not author a new position because of click jitter.
        // Use the same drag threshold as the rest of ImGui before moving it.
        if (m_dragNode != -2 && ImGui::IsMouseDragging(ImGuiMouseButton_Left) && !readOnly) {
            auto& p = m_dragNode < 0 ? anyState : positions[m_dragNode];
            p.x = std::clamp(p.x + io.MouseDelta.x / m_zoom, -1e6f, 1e6f); p.y = std::clamp(p.y + io.MouseDelta.y / m_zoom, -1e6f, 1e6f);
        }
        if (ImGui::IsMouseReleased(ImGuiMouseButton_Left)) {
            m_dragNode = -2;
            if (m_connecting && hover && hovered >= 0 && !readOnly) { m_transition = static_cast<int>(m_document.AddTransition(m_connectFrom, static_cast<uint32_t>(hovered))); m_state = -1; m_anySelected = false; m_connecting = false; }
            else if (m_connecting && hover && !port) m_connecting = false;
        }
        if (ImGui::IsKeyPressed(ImGuiKey_Escape)) { m_connecting = false; m_dragNode = -2; }
        if (!readOnly && ImGui::IsWindowFocused() && !ImGui::GetIO().WantTextInput && ImGui::IsKeyPressed(ImGuiKey_Delete)) DeleteSelection();
        if (hover && ImGui::IsMouseClicked(ImGuiMouseButton_Right)) {
            if (hovered != -2) { m_state = hovered >= 0 ? hovered : -1; m_anySelected = hovered == -1; m_transition = -1; }
            else { m_state = -1; m_anySelected = false; m_transition = edgeHover; }
            m_contextPosition = {(mouse.x - origin.x - m_pan.x) / m_zoom, (mouse.y - origin.y - m_pan.y) / m_zoom};
            ImGui::OpenPopup("Graph actions");
        }
        if (ImGui::BeginPopup("Graph actions")) {
            ImGui::BeginDisabled(readOnly);
            if (ImGui::MenuItem("Add state")) { m_state = static_cast<int>(m_document.AddState(m_contextPosition)); m_transition = -1; m_anySelected = false; }
            if (m_state >= 0 || m_anySelected) {
                if (ImGui::MenuItem("Create transition")) { m_connectFrom = m_anySelected ? InvalidModelIndex : static_cast<uint32_t>(m_state); m_connecting = true; }
            }
            if (m_state >= 0) {
                if (ImGui::MenuItem("Set as entry")) c.entryState = static_cast<uint32_t>(m_state);
                if (ImGui::MenuItem("Duplicate state")) m_state = static_cast<int>(m_document.DuplicateState(static_cast<uint32_t>(m_state)));
            }
            if (ImGui::MenuItem("Delete selected", "Delete", false, m_transition >= 0 || (m_state >= 0 && c.states.size() > 1))) DeleteSelection();
            ImGui::EndDisabled(); ImGui::EndPopup();
        }
    }
    void AnimatorPanel::DrawDetails(bool readOnly) {
        DrawEventDetails(readOnly);   // the Timeline's selected event, if any (step 4)
        DrawLayerSettings(readOnly);  // the layer the graph shows (step 6)
        auto& data = m_document.Data(); auto& c = m_document.Machine();
        const char* restPose = m_document.Layer() >= 0 ? "None (shows the pose below)" : "Rest pose";
        ImGui::BeginDisabled(readOnly);
        auto& resources = m_core.GetResources();
        const auto activeSource = ClipSourceModel();
        if (!SelectedClipSourceModel() && ImGui::CollapsingHeader("Advanced")) {
            ImGui::TextWrapped("Choose a clip source only when editing without a matching model entity selected.");
            if (ImGui::BeginCombo("Clip source model", activeSource ? resources.GetName(activeSource).c_str() : "None (clip indices)")) {
                if (ImGui::Selectable("None", !activeSource)) { data.previewModel = 0; m_clipSourceContext = 0; }
                for (const auto& model : resources.List(ResourceKind::Model)) {
                    ImGui::PushID(static_cast<int>(model.id));
                    if (ImGui::Selectable(model.name.c_str(), activeSource == model.id)) { data.previewModel = model.id; m_clipSourceContext = 0; }
                    ImGui::PopID();
                }
                ImGui::EndCombo();
            }
        }
        if (m_state >= 0 && m_state < static_cast<int>(c.states.size())) {
            auto& s = c.states[m_state]; ImGui::SeparatorText("State");
            EditText("Name", s.name);
            const auto source = ClipSourceModel();
            const auto model = source ? resources.GetModel(source) : nullptr;
            const auto clipName = [&](uint32_t index) { return index == InvalidModelIndex ? std::string(restPose) : model && index < model->animations.size() ? std::to_string(index) + ": " + model->animations[index].name : model ? std::string("Invalid clip index") : "Clip " + std::to_string(index); };
            // A clip picker (or a number without a model) for the state's clip or a motion's.
            const auto clipField = [&](const char* label, uint32_t& clip, std::string& name) {
                if (model) {
                    if (ImGui::BeginCombo(label, clipName(clip).c_str())) {
                        if (ImGui::Selectable(restPose, clip == InvalidModelIndex)) { clip = InvalidModelIndex; name.clear(); }
                        for (uint32_t i = 0; i < model->animations.size(); ++i) { ImGui::PushID(static_cast<int>(i)); if (ImGui::Selectable(clipName(i).c_str(), clip == i)) { clip = i; name = model->animations[i].name; } ImGui::PopID(); }
                        ImGui::EndCombo();
                    }
                } else { int number = clip == InvalidModelIndex ? -1 : static_cast<int>(clip); if (ImGui::InputInt(label, &number)) { clip = number < 0 ? InvalidModelIndex : static_cast<uint32_t>(number); name.clear(); } }
            };
            if (s.IsBlendTree()) {
                ImGui::TextDisabled("Plays its blend tree (below).");
                ImGui::SetItemTooltip("The state's own clip is only what an Editor or game built before blend trees plays; Save sets it to the first motion's.");
            } else if (model) {
                if (ImGui::BeginCombo("Clip", clipName(s.clip).c_str())) {
                    if (ImGui::Selectable(restPose, s.clip == InvalidModelIndex)) { s.clip = InvalidModelIndex; s.clipName.clear(); }
                    for (uint32_t i = 0; i < model->animations.size(); ++i) { ImGui::PushID(static_cast<int>(i)); if (ImGui::Selectable(clipName(i).c_str(), s.clip == i)) { s.clip = i; s.clipName = model->animations[i].name; } ImGui::PopID(); }
                    ImGui::EndCombo();
                }
            } else { int clip = s.clip == InvalidModelIndex ? -1 : static_cast<int>(s.clip); if (ImGui::InputInt("Clip (-1 rest)", &clip)) { s.clip = clip < 0 ? InvalidModelIndex : static_cast<uint32_t>(clip); s.clipName.clear(); } }
            if (!s.IsBlendTree() && !s.clipName.empty()) { ImGui::TextDisabled("Bound by name: %s", s.clipName.c_str()); ImGui::SetItemTooltip("The state finds its clip by this name, so a re-export that adds or reorders clips keeps it. The number is the fallback."); }
            ImGui::DragFloat("Speed", &s.speed, .01f);
            {   // A Float parameter that multiplies the speed while the state plays (22 Dec 2026).
                const bool by = s.speedParameter < c.parameters.size();
                if (ImGui::BeginCombo("Speed x", by ? c.parameters[s.speedParameter].name.c_str() : "(no parameter)")) {
                    if (ImGui::Selectable("(no parameter)", !by)) s.speedParameter = InvalidModelIndex;
                    for (uint32_t i = 0; i < c.parameters.size(); ++i) {
                        if (c.parameters[i].type != AnimatorParameterType::Float) continue;
                        ImGui::PushID(static_cast<int>(i));
                        if (ImGui::Selectable(c.parameters[i].name.c_str(), s.speedParameter == i)) s.speedParameter = i;
                        ImGui::PopID();
                    }
                    ImGui::EndCombo();
                }
                ImGui::SetItemTooltip("A Float parameter that multiplies this state's Speed while it plays: an attack-speed buff, a chain whose "
                                      "later hits play faster. Give the parameter a default of 1 (or the rate wanted); a script changes it with SetFloat.");
            }
            {   // A Float parameter that gives the state's place in its cycle instead of the clock (22 Dec 2026).
                const bool by = s.timeParameter < c.parameters.size();
                if (ImGui::BeginCombo("Time from", by ? c.parameters[s.timeParameter].name.c_str() : "(the clock)")) {
                    if (ImGui::Selectable("(the clock)", !by)) s.timeParameter = InvalidModelIndex;
                    for (uint32_t i = 0; i < c.parameters.size(); ++i) {
                        if (c.parameters[i].type != AnimatorParameterType::Float) continue;
                        ImGui::PushID(static_cast<int>(i) + 100000);
                        if (ImGui::Selectable(c.parameters[i].name.c_str(), s.timeParameter == i)) s.timeParameter = i;
                        ImGui::PopID();
                    }
                    ImGui::EndCombo();
                }
                ImGui::SetItemTooltip("A Float parameter that says where in its clip this state is (0 = the start, 0.5 = half way; a looping state "
                                      "takes the fraction), instead of the state running by itself. For a clip that must stay in step with "
                                      "something else: a script sets the parameter every frame. Speed then does nothing here.");
            }
            ImGui::Checkbox("Loop", &s.loop);
            // ---- Blend tree (animation plan step 7b) ----
            ImGui::SeparatorText("Blend tree");
            const char* blendTypes[] = {"None (plays its clip)", "1D (by one parameter)", "2D (by two parameters)"};
            int blendType = static_cast<int>(s.blend.type);
            if (ImGui::Combo("Blend", &blendType, blendTypes, 3)) {
                s.blend.type = static_cast<AnimatorBlendType>(blendType);
                if (s.IsBlendTree()) {
                    if (s.blend.motions.empty()) { AnimatorMotion first; first.clip = s.clip; first.clipName = s.clipName; s.blend.motions.push_back(first); }
                    if (s.blend.parameterX >= c.parameters.size()) s.blend.parameterX = FirstNumericParameter(c);
                    if (s.blend.type == AnimatorBlendType::Freeform2D && s.blend.parameterY >= c.parameters.size())
                        s.blend.parameterY = FirstNumericParameter(c, s.blend.parameterX);
                }
            }
            ImGui::SetItemTooltip("Blend several clips by a parameter (Speed, a direction ...) instead of playing one. The motions share one cycle, so their feet stay in step and a change of weight never jumps.");
            if (s.IsBlendTree()) {
                auto& b = s.blend;
                const bool twoD = b.type == AnimatorBlendType::Freeform2D;
                if (FirstNumericParameter(c) == InvalidModelIndex) ImGui::TextWrapped("Add a Float or Integer parameter to blend by.");
                NumericParameterCombo(twoD ? "X parameter" : "Parameter", b.parameterX, c);
                if (twoD) NumericParameterCombo("Y parameter", b.parameterY, c);
                // Live weights, when the selected entity runs this saved controller.
                std::vector<float> live;
                if (const auto* machine = LiveMachine()) machine->MotionWeights(static_cast<uint32_t>(m_state), live);
                // Stride matching (step 7c): the cycle follows the real ground speed, within the cadence range.
                {
                    const bool on = b.strideParameter != InvalidModelIndex;
                    const char* name = on && b.strideParameter < c.parameters.size() ? c.parameters[b.strideParameter].name.c_str() : "Off";
                    if (ImGui::BeginCombo("Match stride to", name)) {
                        if (ImGui::Selectable("Off", !on)) b.strideParameter = InvalidModelIndex;
                        for (uint32_t i = 0; i < c.parameters.size(); ++i) {
                            const auto type = c.parameters[i].type;
                            if (type != AnimatorParameterType::Float && type != AnimatorParameterType::Integer) continue;
                            ImGui::PushID(static_cast<int>(i));
                            if (ImGui::Selectable(c.parameters[i].name.c_str(), b.strideParameter == i)) b.strideParameter = i;
                            ImGui::PopID();
                        }
                        ImGui::EndCombo();
                    }
                    ImGui::SetItemTooltip("The parameter with the real ground speed (m/s). The cycle then plays faster or slower so the feet cover that ground, within the cadence range; foot planting lengthens the stride for the rest. Needs each motion's Feet speed.");
                    if (b.strideParameter != InvalidModelIndex) {
                        ImGui::DragFloatRange2("Cadence", &b.cadenceMin, &b.cadenceMax, 0.01f, 0.05f, 10.0f, "%.2f x", "%.2f x", ImGuiSliderFlags_AlwaysClamp);
                        ImGui::SetItemTooltip("How much slower and faster than its natural rate the cycle may play to match the ground speed (must include 1).");
                    }
                    if (const auto* machine = LiveMachine())
                        ImGui::TextDisabled("Live: cadence %.2f x, feet %.2f units/s", machine->Cadence(static_cast<uint32_t>(m_state)),
                                            machine->GroundSpeed());
                }
                int remove = -1, moveUp = -1;
                const int columns = live.empty() ? 5 : 6;
                if (ImGui::BeginTable("Motions", columns, ImGuiTableFlags_BordersInnerH | ImGuiTableFlags_SizingStretchProp)) {
                    ImGui::TableSetupColumn("Clip", ImGuiTableColumnFlags_WidthStretch, 3.0f);
                    ImGui::TableSetupColumn(twoD ? "X, Y" : "Threshold", ImGuiTableColumnFlags_WidthStretch, twoD ? 2.0f : 1.2f);
                    ImGui::TableSetupColumn("Speed", ImGuiTableColumnFlags_WidthStretch, 1.0f);
                    ImGui::TableSetupColumn("Feet speed", ImGuiTableColumnFlags_WidthStretch, 1.0f);
                    if (!live.empty()) ImGui::TableSetupColumn("Live", ImGuiTableColumnFlags_WidthStretch, 1.0f);
                    ImGui::TableSetupColumn("", ImGuiTableColumnFlags_WidthFixed, 46.0f);
                    ImGui::TableHeadersRow();
                    for (int m = 0; m < static_cast<int>(b.motions.size()); ++m) {
                        auto& motion = b.motions[m]; ImGui::PushID(m); ImGui::TableNextRow();
                        ImGui::TableNextColumn(); ImGui::SetNextItemWidth(-1); clipField("##clip", motion.clip, motion.clipName);
                        if (!motion.clipName.empty()) ImGui::SetItemTooltip("Bound by name: %s", motion.clipName.c_str());
                        ImGui::TableNextColumn(); ImGui::SetNextItemWidth(-1);
                        if (twoD) ImGui::DragFloat2("##at", &motion.position.x, .01f);
                        else ImGui::DragFloat("##at", &motion.threshold, .01f);
                        ImGui::SetItemTooltip(twoD ? "Where in (X, Y) this motion plays alone" : "The parameter value where this motion plays alone");
                        ImGui::TableNextColumn(); ImGui::SetNextItemWidth(-1); ImGui::DragFloat("##speed", &motion.speed, .01f);
                        ImGui::SetItemTooltip("x this motion's own rate (a negative speed plays it backwards)");
                        ImGui::TableNextColumn(); ImGui::SetNextItemWidth(-1); ImGui::DragFloat("##ground", &motion.groundSpeed, .01f, 0.0f, 1000.0f, "%.2f", ImGuiSliderFlags_AlwaysClamp);
                        ImGui::SetItemTooltip("How fast this clip's planted feet move over the ground at rate 1, in model units a second (0 = unknown). Tools/make_controllers.py measures it from the feet.");
                        if (!live.empty()) { ImGui::TableNextColumn(); ImGui::ProgressBar(m < static_cast<int>(live.size()) ? live[m] : 0.0f, {-1, 0}); }
                        ImGui::TableNextColumn();
                        ImGui::BeginDisabled(m == 0); if (ImGui::SmallButton("^")) moveUp = m; ImGui::EndDisabled(); ImGui::SameLine();
                        ImGui::BeginDisabled(b.motions.size() <= 1); if (ImGui::SmallButton("x")) remove = m; ImGui::EndDisabled();
                        ImGui::PopID();
                    }
                    ImGui::EndTable();
                }
                if (moveUp > 0) std::swap(b.motions[moveUp], b.motions[moveUp - 1]);
                if (remove >= 0) b.motions.erase(b.motions.begin() + remove);
                ImGui::BeginDisabled(b.motions.size() >= 64);
                if (ImGui::Button("Add motion")) {
                    AnimatorMotion next = b.motions.empty() ? AnimatorMotion{} : b.motions.back();
                    if (twoD) next.position.x += 1.0f; else next.threshold += 1.0f;
                    b.motions.push_back(next);
                }
                ImGui::EndDisabled();
                if (!twoD) {
                    ImGui::SameLine();
                    if (ImGui::Button("Sort by threshold"))
                        std::stable_sort(b.motions.begin(), b.motions.end(), [](const auto& x, const auto& y) { return x.threshold < y.threshold; });
                }
            }
            if (ImGui::Button("Set entry")) c.entryState = static_cast<uint32_t>(m_state);
            if (ImGui::Button("Create transition")) { m_connectFrom = static_cast<uint32_t>(m_state); m_connecting = true; }
            if (ImGui::Button("Duplicate state")) m_state = static_cast<int>(m_document.DuplicateState(static_cast<uint32_t>(m_state)));
            ImGui::BeginDisabled(c.states.size() <= 1); if (ImGui::Button("Delete state and links")) DeleteSelection(); ImGui::EndDisabled();
        } else if (m_transition >= 0 && m_transition < static_cast<int>(c.transitions.size())) {
            auto& t = c.transitions[m_transition]; ImGui::SeparatorText("Transition"); ImGui::Text("Priority #%d (lower first)", m_transition);
            StateCombo("From", t.from, c, true); StateCombo("To", t.to, c, false);
            ImGui::DragFloat("Duration (s)", &t.duration, .01f, 0, 120, "%.3f", ImGuiSliderFlags_AlwaysClamp);
            ImGui::SliderFloat("Offset", &t.offset, 0, 1); ImGui::Checkbox("Has exit time", &t.hasExitTime);
            if (t.hasExitTime) ImGui::DragFloat("Exit cycles", &t.exitTime, .01f, 0, 10000, "%.3f", ImGuiSliderFlags_AlwaysClamp);
            ImGui::Checkbox("Allow self transition", &t.canTransitionToSelf);
            ImGui::Checkbox("Can interrupt a blend", &t.interruptible);
            ImGui::SetItemTooltip("May start while a crossfade is still running, if it leaves Any State or the state being faded to. Off: it waits for the blend to finish.");
            ImGui::Checkbox("Keep the cycle's place", &t.keepPhase);
            ImGui::SetItemTooltip("The destination starts where the state being left is in its cycle (instead of at Offset), so switching between walk, run and strafe does not restart the stride.");
            ImGui::SeparatorText("Conditions (AND)");
            int remove = -1;
            for (int i = 0; i < static_cast<int>(t.conditions.size()); ++i) {
                auto& condition = t.conditions[i]; ImGui::PushID(i);
                const char* name = condition.parameter < c.parameters.size() ? c.parameters[condition.parameter].name.c_str() : "Missing parameter";
                if (ImGui::BeginCombo("Parameter", name)) {
                    for (uint32_t p = 0; p < c.parameters.size(); ++p) { ImGui::PushID(static_cast<int>(p)); if (ImGui::Selectable(c.parameters[p].name.c_str(), p == condition.parameter)) {
                        condition.parameter = p; condition.threshold = {};
                        condition.mode = c.parameters[p].type == AnimatorParameterType::Bool || c.parameters[p].type == AnimatorParameterType::Trigger ? AnimatorConditionMode::If : AnimatorConditionMode::Greater;
                    } ImGui::PopID(); }
                    ImGui::EndCombo();
                }
                if (condition.parameter < c.parameters.size()) {
                    const auto type = c.parameters[condition.parameter].type; const bool boolean = type == AnimatorParameterType::Bool || type == AnimatorParameterType::Trigger;
                    int mode = static_cast<int>(condition.mode) - (boolean ? 0 : 2);
                    if (ImGui::Combo("Mode", &mode, conditionModes + (boolean ? 0 : 2), boolean ? (type == AnimatorParameterType::Trigger ? 1 : 2) : 4)) condition.mode = static_cast<AnimatorConditionMode>(mode + (boolean ? 0 : 2));
                    if (type == AnimatorParameterType::Float) ImGui::DragFloat("Value", &condition.threshold.number, .01f);
                    if (type == AnimatorParameterType::Integer) ImGui::InputInt("Value", &condition.threshold.integer);
                }
                if (ImGui::SmallButton("Remove condition")) remove = i;
                ImGui::Separator(); ImGui::PopID();
            }
            if (remove >= 0) t.conditions.erase(t.conditions.begin() + remove);
            ImGui::BeginDisabled(c.parameters.empty() || t.conditions.size() >= 64);
            if (ImGui::Button("+ Condition")) {
                AnimatorCondition condition; condition.parameter = 0;
                condition.mode = c.parameters[0].type == AnimatorParameterType::Bool || c.parameters[0].type == AnimatorParameterType::Trigger ? AnimatorConditionMode::If : AnimatorConditionMode::Greater;
                t.conditions.push_back(condition);
            }
            ImGui::EndDisabled();
            bool up = false, down = false;
            ImGui::BeginDisabled(m_transition == 0); up = ImGui::Button("Earlier"); ImGui::EndDisabled(); ImGui::SameLine();
            ImGui::BeginDisabled(m_transition + 1 >= static_cast<int>(c.transitions.size())); down = ImGui::Button("Later"); ImGui::EndDisabled();
            if (up) { std::swap(c.transitions[m_transition], c.transitions[m_transition - 1]); --m_transition; }
            if (down) { std::swap(c.transitions[m_transition], c.transitions[m_transition + 1]); ++m_transition; }
            if (ImGui::Button("Delete transition")) DeleteSelection();
        } else if (m_anySelected) ImGui::TextWrapped("Any State is a source for transitions from the current state. It cannot be an entry or destination.");
        else ImGui::TextWrapped("Select a state or arrow to edit its properties. Arrow numbers are transition priority.");
        ImGui::EndDisabled();
        std::string validation;
        m_document.SyncLayers();   // a parameter edited this frame: the layers' copies too
        if (!ValidateAnimatorController(data.controller, validation)) { ImGui::Separator(); ImGui::TextWrapped("Cannot save: %s", validation.c_str()); }
    }
    const AnimatorInstance* AnimatorPanel::LiveMachine() const {
        if (!m_asset || !m_document.RuntimeMatchesSaved()) return nullptr;
        auto inspector = EditorManager::GetInstance().GetPanel<Inspector>(ImguiPanels::INSPECTOR);
        const auto e = inspector ? inspector->GetSelectedEntity() : kNullEntity;
        const auto* a = m_core.GetWorld().IsAlive(e) ? m_core.GetWorld().Read<AnimatedModel>(e) : nullptr;
        if (!a || a->controllerAsset != m_asset || !a->controller.Initialized() || !a->controllerDefinition ||
            !AnimatorDocument::SameRuntime(m_document.Data().controller, *a->controllerDefinition)) return nullptr;
        const int layer = m_document.Layer();
        return layer < 0 ? &a->controller : a->controller.Layer(static_cast<size_t>(layer));
    }
    uint32_t AnimatorPanel::LiveCurrent() const {
        const auto* machine = LiveMachine();
        return machine ? machine->CurrentState() : InvalidModelIndex;
    }
    uint32_t AnimatorPanel::LiveNext() const {
        const auto* machine = LiveMachine();
        return machine ? machine->NextState() : InvalidModelIndex;
    }
    void AnimatorPanel::DrawLive() {
        ImGui::SeparatorText("Live instance");
        auto inspector = EditorManager::GetInstance().GetPanel<Inspector>(ImguiPanels::INSPECTOR);
        const auto e = inspector ? inspector->GetSelectedEntity() : kNullEntity;
        auto* a = m_core.GetWorld().IsAlive(e) ? m_core.GetWorld().Write<AnimatedModel>(e) : nullptr;
        if (!a || a->controllerAsset != m_asset || !a->controller.Initialized() || !a->controllerDefinition) { ImGui::TextWrapped("Select an entity that uses this saved controller to inspect its live state."); return; }
        const auto& definition = *a->controllerDefinition;
        if (!m_document.RuntimeMatchesSaved()) ImGui::TextWrapped("Draft differs from runtime. Save in Edit Mode to apply it. Live values below use the saved definition.");
        // The layer the graph shows (step 6): its own states, clock and weight; the parameters are shared.
        const int layer = m_document.Layer();
        const AnimatorInstance* machine = layer < 0 ? &a->controller : a->controller.Layer(static_cast<size_t>(layer));
        if (!machine || !machine->Definition()) ImGui::TextWrapped("The saved controller does not have this layer. Save in Edit Mode to apply it.");
        else {
            const auto& states = machine->Definition()->states;
            if (layer >= 0) ImGui::Text("Layer: %s", definition.layers[static_cast<size_t>(layer)].name.c_str());
            const auto current = machine->CurrentState(), next = machine->NextState();
            const bool transitioning = next < states.size();
            ImGui::Text("Current: %s", current < states.size() ? states[current].name.c_str() : "-");
            if (transitioning) ImGui::Text("Next: %s", states[next].name.c_str());
            else ImGui::TextDisabled("Next: -");
            ImGui::ProgressBar(transitioning ? machine->TransitionWeight() : 0.0f, {-1, 0}, transitioning ? nullptr : "No transition");
            ImGui::Text("Time %.3fs | progress %.3f", machine->Time(), machine->NormalizedProgress());
            if (layer >= 0) {
                float weight = a->controller.LayerWeight(static_cast<size_t>(layer));
                if (ImGui::SliderFloat("Layer weight", &weight, 0.0f, 1.0f, "%.2f", ImGuiSliderFlags_AlwaysClamp))
                    a->controller.SetLayerWeight(static_cast<size_t>(layer), weight);
                ImGui::SetItemTooltip("This instance only, until it restarts (a script's Animator.SetLayerWeight wins next frame).");
            }
        }
        if (ImGui::Button(a->playing ? "Pause instance" : "Play instance")) a->playing = !a->playing;
        const bool currentRevision = a->controllerDefinition == m_core.GetResources().GetAnimatorController(m_asset);
        ImGui::BeginDisabled(!currentRevision);
        for (uint32_t i = 0; i < definition.parameters.size(); ++i) {
            const auto& p = definition.parameters[i]; const auto* v = a->controller.Parameter(i); if (!v) continue;
            ImGui::PushID(static_cast<int>(i));
            if (p.type == AnimatorParameterType::Float) { float value = v->number; if (ImGui::DragFloat(p.name.c_str(), &value, .01f)) a->controller.SetFloat(p.name, value); }
            else if (p.type == AnimatorParameterType::Integer) { int value = v->integer; if (ImGui::InputInt(p.name.c_str(), &value)) a->controller.SetInteger(p.name, value); }
            else if (p.type == AnimatorParameterType::Bool) { bool value = v->boolean; if (ImGui::Checkbox(p.name.c_str(), &value)) a->controller.SetBool(p.name, value); }
            else { if (ImGui::Button(p.name.c_str())) a->controller.SetTrigger(p.name); if (v->boolean) { ImGui::SameLine(); ImGui::TextDisabled("pending"); } }
            ImGui::PopID();
        }
        ImGui::EndDisabled(); ImGui::TextWrapped("Live values are temporary and are not saved as parameter defaults.");
    }
    void AnimatorPanel::DrawDialogs(bool playing) {
        if (m_openGuard) { ImGui::OpenPopup("Unsaved Animator"); m_openGuard = false; }
        if (ImGui::BeginPopupModal("Unsaved Animator", nullptr, ImGuiWindowFlags_AlwaysAutoResize)) {
            // A save may already have completed through another editor action.
            if (!IsUnsaved()) { ImGui::CloseCurrentPopup(); ApplyPending(); ImGui::EndPopup(); return; }
            ImGui::TextUnformatted("Save this controller before continuing?");
            if (!m_error.empty()) ImGui::TextWrapped("%s", m_error.c_str());
            ImGui::BeginDisabled(playing);
            if (ImGui::Button("Save", {100, 0})) {
                if (!m_asset) { m_continueAfterSave = true; m_openSaveAs = true; ImGui::CloseCurrentPopup(); }
                else if (Save()) { ImGui::CloseCurrentPopup(); ApplyPending(); }
            }
            ImGui::EndDisabled(); ImGui::SameLine();
            if (ImGui::Button("Discard", {100, 0})) { DiscardDraft(); ImGui::CloseCurrentPopup(); ApplyPending(); }
            ImGui::SameLine();
            if (ImGui::Button("Cancel", {100, 0})) { m_pending = Pending::None; m_pendingAsset = 0; m_continueAfterSave = m_openGuard = false; m_exitContinuation = {}; ImGui::CloseCurrentPopup(); }
            ImGui::EndPopup();
        }
        if (m_openSaveAs) { ImGui::OpenPopup("Save Animator As"); m_openSaveAs = false; }
        if (ImGui::BeginPopupModal("Save Animator As", nullptr, ImGuiWindowFlags_AlwaysAutoResize)) {
            ImGui::TextUnformatted("New asset path relative to Assets:");
            ImGui::SetNextItemWidth(420); ImGui::InputText("##Path", m_savePath, sizeof(m_savePath));
            if (!m_error.empty()) ImGui::TextWrapped("%s", m_error.c_str());
            ImGui::BeginDisabled(playing);
            if (ImGui::Button("Save", {100, 0}) && SaveAs(m_savePath)) { const bool finish = m_continueAfterSave; ImGui::CloseCurrentPopup(); if (finish) ApplyPending(); }
            ImGui::EndDisabled(); ImGui::SameLine();
            if (ImGui::Button("Cancel", {100, 0})) { m_pending = Pending::None; m_pendingAsset = 0; m_continueAfterSave = m_openGuard = false; m_exitContinuation = {}; ImGui::CloseCurrentPopup(); }
            ImGui::EndPopup();
        }
    }
}
