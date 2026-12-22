#pragma once
#include "ImGui/ImGuiManager.h"
#include "Animation/AnimatorDocument.h"
#include <functional>
#include <map>
#include <memory>
#include <string>
#include <vector>

namespace Crucible {
    class AssetManager;
    class AnimatorPreview;
    class AnimatorPanel final : public EditorPanel {
    public:
        // Both in the .cpp, where AnimatorPreview is a complete type (a unique_ptr member needs it to be).
        explicit AnimatorPanel(Core& core);
        ~AnimatorPanel() override;
        void Init() override;
        void Update(float) override;
        void Show() { m_visible = true; m_makeFocus = true; }
        void RequestOpen(uint64_t asset);
        void RequestNew();
        bool Save();
        bool SaveAs(const std::string& virtualPath);
        // Menu's existing quit guard calls this after the scene's own guard.
        bool GuardExit(std::function<void()> continuation);
        bool HasKeyboardFocus() const { return m_focused && m_visible; }
        bool IsUnsaved() const { return m_hasDocument && (!m_asset || m_document.Dirty()); }
        // Why the last Save / SaveAs failed, so the Menu's quit prompt can show it.
        const std::string& LastError() const { return m_error; }
        const AnimatorDocument& Document() const { return m_document; }
        uint64_t Asset() const { return m_asset; }
    private:
        enum class Pending { None, Open, New, Reload, Close, Exit };
        void Request(Pending, uint64_t asset = 0);
        void ApplyPending();
        void DiscardDraft();
        bool Load(uint64_t asset);
        void DrawToolbar(bool playing);
        void DrawParameters(bool readOnly);
        void DrawCanvas(bool readOnly);
        void DrawDetails(bool readOnly);
        void DrawLive();
        // ---- Layers (animation plan step 6) ----
        // Above the graph: Base Layer and each layer as tabs (the graph shows the chosen one), "+ Layer", and a
        // right-click menu to move or delete one.
        void DrawLayers(bool readOnly);
        // At the top of the properties when a layer is chosen: its name, blend, weight and mask.
        void DrawLayerSettings(bool readOnly);
        void SelectLayer(int layer);   // the graph shows that layer (again): the selection and the Timeline's event go
        // The selected entity's running state machine for the layer the graph shows, if it runs this saved
        // controller; otherwise null.
        const AnimatorInstance* LiveMachine() const;
        void DrawDialogs(bool playing);
        // ---- The Timeline (animation plan step 4; ImGuiPanel_AnimatorTimeline.cpp) ----
        // Under the graph: the selected state's clip, its events as tracks, a playhead that also poses the
        // selected entity in the Scene view (Edit mode). The events are the model's (<MODEL>.animevents),
        // edited in the document (undo) and written by Save with the controller.
        void DrawTimeline(bool readOnly);
        void DrawEventDetails(bool readOnly);      // the selected event's fields, in the properties column
        bool TimelineClip(uint64_t& model, uint32_t& clip);   // what the Timeline shows now (the selected state's clip)
        AnimationEventLibrary* TimelineEvents(uint64_t model, bool& readable);   // adopted on first use
        bool StateHasEvents(uint32_t state);       // a mark on the node in the graph
        // Writes every model's changed events after the controller was saved. Returns the models that could
        // not be written, with what was saved before, so they stay unsaved.
        std::vector<std::pair<uint64_t, AnimationEventLibrary>> SaveEvents();
        // ---- The preview (animation plan step 4b; ImGuiPanel_AnimatorPreview.cpp) ----
        // Beside the graph: the clip source model by itself, posed at the Timeline's playhead (the rest
        // pose with no clip), in a viewport of its own (Animation/AnimatorPreview.h). Off in Play mode.
        void DrawPreview(bool readOnly);
        void ResetSelection();
        void UndoRedo(bool redo);
        void DeleteSelection();
        uint64_t SelectedClipSourceModel() const;
        uint64_t ClipSourceModel();
        bool ValidateForSave(std::string& json, uint64_t& sourceModel);
        uint32_t LiveCurrent() const;
        uint32_t LiveNext() const;
        Core& m_core;
        AnimatorDocument m_document;
        uint64_t m_asset = 0;
        uint64_t m_clipSourceContext = 0; // last matching entity's model; selection is not an authored edit
        std::string m_savedText, m_error;
        bool m_hasDocument = false, m_visible = false, m_focused = false;
        Pending m_pending = Pending::None;
        uint64_t m_pendingAsset = 0;
        std::function<void()> m_exitContinuation;
        bool m_openGuard = false, m_openSaveAs = false, m_continueAfterSave = false;
        char m_savePath[512] = "Animation/New Controller.animcontroller";
        int m_state = -1, m_transition = -1, m_parameter = -1;
        bool m_anySelected = false, m_connecting = false;
        uint32_t m_connectFrom = InvalidModelIndex;
        ImVec2 m_pan{45, 175};
        float m_zoom = 1.0f;
        bool m_fitRequested = false;
        int m_dragNode = -2; // -2: none; -1: Any State
        AnimatorGraphPoint m_contextPosition;
        // Timeline state (not saved).
        enum class TimelineDrag { None, Scrub, Move, Start, End };
        bool m_timelineOpen = true, m_timelinePlaying = false, m_timelineLoop = true, m_timelineSnap = true, m_timelinePose = true;
        float m_timelineHeight = 230.0f, m_timelineTime = 0.0f, m_timelineFps = 30.0f, m_dragGrab = 0.0f, m_contextTime = 0.0f;
        int m_contextRow = -1; bool m_contextOnEvent = false;   // where the Timeline's right-click menu was opened
        int m_timelineMotion = 0, m_event = -1;
        TimelineDrag m_timelineDrag = TimelineDrag::None;
        std::string m_timelineClipName;           // the clip shown last frame (a new one resets the playhead)
        // 22 Dec 2026: the bar can be zoomed (the wheel) and moved (Shift + wheel, middle drag); sounds dropped on
        // events are heard while the Timeline plays; a clip's events can be copied to another clip or to its mirror.
        float m_timelineZoom = 1.0f, m_timelineScroll = 0.0f;   // x the whole clip; seconds at the bar's left edge
        bool m_timelineSound = true;
        std::vector<AnimationClipEvent> m_eventClipboard;        // "Copy this clip's events"
        std::string m_timelineNote; double m_timelineNoteUntil = 0.0;   // "Copied 4 events to ...", shown for a while
        std::map<uint64_t, std::string> m_eventsDisk;   // each adopted model's events file as read ("" = none)
        std::map<uint64_t, std::string> m_eventsUnreadable;   // models whose file could not be read: why
        std::string m_usedByKey; std::vector<std::string> m_usedBy;   // other controllers playing the clip (cached)
        // The mask editor without a model: one bone per line (step 6).
        std::string m_maskText; int m_maskTextLayer = -2; bool m_maskTextActive = false;
        // Preview state (not saved). Made the first time it is shown; hidden every frame it is not drawn.
        std::unique_ptr<AnimatorPreview> m_preview;
        bool m_previewOpen = true, m_previewDrawn = false;
        float m_previewWidth = 340.0f;
    };
}
