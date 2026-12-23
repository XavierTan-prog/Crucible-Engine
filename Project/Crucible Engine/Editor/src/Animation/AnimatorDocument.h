#pragma once
#include "Animation/AnimatorController.h"
#include "Animation/AnimationEvents.h"
#include <optional>

namespace Crucible {
    struct AnimatorGraphPoint { float x = 0, y = 0; bool operator==(const AnimatorGraphPoint&) const = default; };
    // A layer's graph layout (animation plan step 6), as Snapshot::positions / anyState are the base layer's.
    struct AnimatorLayerLayout {
        std::vector<AnimatorGraphPoint> positions;
        AnimatorGraphPoint anyState{0, -140};
        bool operator==(const AnimatorLayerLayout&) const = default;
    };
    // Editor-only asset document. Scene/entity undo and runtime state never live here.
    class AnimatorDocument {
    public:
        struct Snapshot {
            AnimatorController controller;
            std::vector<AnimatorGraphPoint> positions;
            AnimatorGraphPoint anyState{0, -140};
            uint64_t previewModel = 0;
            // The clips' events being edited in the Timeline (animation plan step 4), by model: each is the
            // file beside that model (the events belong to its clips, not to this controller), saved with it.
            // Only models the Timeline has shown are here.
            std::vector<std::pair<uint64_t, AnimationEventLibrary>> events;
            // The layers' graph layouts (step 6), one per controller.layers entry.
            std::vector<AnimatorLayerLayout> layers;
        };
        AnimatorDocument() { New(); }
        void New();
        bool Load(const std::string& json, std::string& error);
        bool Serialize(std::string& json, std::string& error, std::optional<uint64_t> sourceModel = std::nullopt) const;
        void MarkSaved(std::optional<uint64_t> sourceModel = std::nullopt);
        void DiscardChanges();
        bool Dirty() const;
        // The controller's own part (states, parameters, transitions, the graph's layout, the preview model)
        // differs from what was saved. The clips' events are not part of it: when only they changed, Save
        // leaves the controller's file as it is.
        bool ControllerDirty() const;
        bool RuntimeMatchesSaved() const;
        Snapshot& Data() { return m_data; }
        const Snapshot& Data() const { return m_data; }
        void BeginEdit();
        void EndEdit(bool keepOpen = false);
        void Undo();
        void Redo();
        bool CanUndo() const;
        bool CanRedo() const { return !m_redo.empty(); }
        uint32_t AddState(AnimatorGraphPoint position);
        uint32_t AddClipState(const ModelResource& model, uint32_t clip, AnimatorGraphPoint position);
        size_t AddMissingClips(const ModelResource& model, AnimatorGraphPoint origin);
        // Before saving with a known model: every state that plays a clip also gets the clip's name
        // (if that name is unique in the model), and a state whose name now has another number gets
        // that number. Not an undo step. Returns how many states changed.
        size_t BindClipNames(const ModelResource& model);
        // Before saving: a blend-tree state's own clip becomes its first motion's, which is what an
        // Editor or game built before blend trees plays for it. Not an undo step. Returns how many changed.
        size_t SyncBlendFallbacks();
        uint32_t DuplicateState(uint32_t state);
        void RemoveState(uint32_t state);
        void RemoveParameter(uint32_t parameter);
        void ChangeParameterType(uint32_t parameter, AnimatorParameterType type);
        uint32_t AddTransition(uint32_t from, uint32_t to);
        // ---- Layers (animation plan step 6) ----
        // The state machine the graph shows: -1 the base layer, else that layer. AddState, AddClipState,
        // AddMissingClips, DuplicateState, RemoveState and AddTransition change it; the parameters are always
        // the base controller's (copied into every layer by SyncLayers).
        int Layer() const { return m_layer; }
        void SelectLayer(int layer);                          // kept within -1 .. layers - 1
        AnimatorController& Machine();                        // the selected layer's (the base: the controller)
        const AnimatorController& Machine() const;
        std::vector<AnimatorGraphPoint>& Positions();         // its graph layout
        const std::vector<AnimatorGraphPoint>& Positions() const;
        AnimatorGraphPoint& AnyState();
        // A new layer on top (at most 16): one state with no clip, so it shows nothing until it plays something.
        // Selects it. Returns its number, or -1.
        int AddLayer(AnimatorLayerBlend blend);
        void RemoveLayer(int layer);
        void MoveLayer(int layer, int to);                    // to another place in the order (bottom first)
        // Every layer gets the controller's parameters again and a layout for each of its states. Changes nothing
        // when they are already so. EndEdit and Serialize do it; call it before validating a draft.
        void SyncLayers();
        // ---- The clips' events (step 4) ----
        // A model's events being edited, or null until AdoptEvents.
        AnimationEventLibrary* Events(uint64_t model);
        const AnimationEventLibrary* Events(uint64_t model) const;
        // Starts editing a model's events as read from its file. Not an edit: no undo step, not unsaved.
        void AdoptEvents(uint64_t model, const AnimationEventLibrary& events);
        // The models whose events differ from what was saved (or adopted).
        std::vector<uint64_t> ChangedEvents() const;
        // What a model's events were when last saved (or adopted); null if not adopted.
        const AnimationEventLibrary* SavedEvents(uint64_t model) const;
        // After MarkSaved, for a model whose events could not be written: they stay unsaved.
        void KeepEventsUnsaved(uint64_t model, const AnimationEventLibrary& saved);
        static bool SameRuntime(const AnimatorController&, const AnimatorController&);
        // The tool that wrote the file this document was loaded from ("Tools/make_controllers.py": the file's
        // "generatedBy"), or empty: made or already saved in the panel. Serialize never writes it, so once the
        // controller is saved here it is the user's, and the tool leaves a file with the panel's layout alone
        // (22 Dec 2026). Not part of the document: no undo step, not unsaved.
        const std::string& GeneratedBy() const { return m_generatedBy; }
    private:
        static bool Same(const Snapshot&, const Snapshot&);
        Snapshot m_data, m_saved;
        std::optional<Snapshot> m_before;
        std::vector<Snapshot> m_undo, m_redo;
        int m_layer = -1;   // the selected layer (not part of the document: Undo keeps it, within range)
        std::string m_generatedBy;   // see GeneratedBy
    };
}
