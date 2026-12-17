/*************************************************************************
* \file:         ImGuiPanel_InputActions.h
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          9 December 2026
* \version       1.3
* \brief
*                The Input Actions window: edit the game's controls
*                (Assets/Config/Game.inputactions) - action maps on the
*                left, their actions and bindings in the middle, the
*                selected item's settings on the right.
*
* \details
*                Unity's Input Actions window, same three columns. A
*                binding's key is set with Listen (press the key or chord:
*                InputRebind, the same listener the options menu uses), or
*                picked from the full key list for keys that can't be
*                pressed there (Escape cancels Listen; a mouse click would
*                just click the window).
*
*                Edits stay in the window until Save Asset (a * shows
*                unsaved changes); saving writes the file and hands the
*                asset to InputActions at once, so a change shows up during
*                Play without a restart. Undo / Redo keep a copy of the
*                whole asset per edit: it is a few KB, and one rule covers
*                every kind of edit.
*
*                What is shown is the TEAM's asset. A banner says when this
*                PC's player has rebinds in UserSettings.json on top of it,
*                since the game then is not using exactly these keys.
*
*                A floating window (Input > Input Actions Window). Closing it
*                with unsaved edits asks Save / Discard / Cancel first (Unity
*                asks too); so does quitting the editor (Menu).
*
*                Deleting a map, action or binding that something uses (a
*                script line, a scene's InputActionReference field, this
*                PC's rebinds) lists those uses and asks first.
*
* \history
*    -v1.0       first version
*    -v1.1       11 December 2026: unsaved edits are asked about on close
*                and on editor exit, instead of kept silently
*    -v1.2       12 December 2026: maps and actions get ids (shown, with
*                Copy for C++); the delete prompt; the Live block follows
*                the action by id; the Button / Axis mismatch says what
*                is lost and offers the one-click fix; Input menu
*    -v1.3       14 December 2026: RequestClose (the Input menu asks about
*                unsaved edits like the X); a key that clashes with a
*                Ctrl / Shift / Alt chord elsewhere says so
*
**************************************************************************/
#pragma once

// STL
#include <cstdint>
#include <filesystem>
#include <string>
#include <vector>

// Crucible engine
#include "Input/InputActionTypes.h"

// Crucible editor
#include "ImGui/ImGuiManager.h"
#include "Input/ActionUsage.h"

namespace Crucible {

    class Core;

    // Drag-drop payload of an action row dragged out of this window: the action's id (std::uint64_t).
    // The Inspector's InputActionReference fields accept it, like dragging an action out of a Unity
    // .inputactions asset onto a field.
    inline constexpr char const* kInputActionPayload = "CRUCIBLE_INPUT_ACTION";

    class InputActionsPanel final : public EditorPanel {

    public:

        explicit InputActionsPanel(Core& core) : m_core(core) {}

        void Init() override;
        void Update(float) override;

        void Show()             { m_visible = true; m_makeFocus = true; }
        bool IsOpen() const     { return m_visible; }
        void SetOpen(bool open) { m_visible = open; }

        // Close the way the window's X does: with unsaved edits, Save / Discard / Cancel first
        // (the window stays until that is answered); with none, just hide. The Input menu's
        // toggle uses this, since SetOpen(false) would hide the edits without a word.
        void RequestClose() {
            if (IsDirty()) { m_askClose = true; m_closeError.clear(); }
            else           m_visible = false;
        }

        // Unsaved edits (the * in the title). The editor's Exit asks about them (Menu), like it
        // does for the scene and the Animator.
        bool IsDirty() const    { return m_loaded && m_asset != m_saved; }

        // For that prompt: writes the file. False if it couldn't, with the reason in LastMessage.
        bool SaveAsset()                        { return Save(); }
        const std::string& LastMessage() const  { return m_message; }

    private:

        // --- the file ------------------------------------------------------------------- //

        void Load();
        bool Save();
        void Undo();
        void Redo();

        // The first reason the asset can't be saved (a name empty, used twice or with a '/'),
        // or "". The loader refuses such a file, so saving one would leave the game with no
        // actions at its next start.
        std::string Problem() const;

        // --- drawing -------------------------------------------------------------------- //

        void DrawToolbar();
        void DrawMaps();
        void DrawActions();
        void DrawProperties();
        void DrawMapProperties(InputActionMap& map);
        void DrawActionProperties(InputActionMap& map, InputAction& action);
        void DrawBindingProperties(InputBinding& binding);
        void DrawKeyEditor(const char* label, KeyChord& chord, std::uint64_t id, const std::string& part);
        void DrawProcessors(std::vector<InputProcessor>& processors);
        void DrawLive(const InputActionMap& map, const InputAction& action);
        void DrawAddBindingItems(int action);     // the items of an action's "+" menu

        // --- edits ---------------------------------------------------------------------- //

        void AddMap();
        void AddAction();
        void DuplicateSelection();

        // Delete (the key, or a right-click menu): looks for what uses the selection first
        // (ActionUsage.h). Nothing uses it: deleted at once. Otherwise DrawDeletePrompt lists the
        // uses and asks Delete anyway / Cancel.
        void RequestDelete();
        void DrawDeletePrompt();
        void DeleteSelection();     // the delete itself, no questions

        // The listener finished: put its key into the asset.
        void PollRebind();

        // The X was clicked with unsaved edits: Save / Discard / Cancel before hiding.
        void DrawClosePrompt();

        // --- helpers -------------------------------------------------------------------- //

        bool          ShowBinding(const InputBinding& binding) const;   // passes the scheme filter
        std::uint64_t NewUniqueId() const;                               // an id no map, action or binding has
        KeyChord*     FindKey(std::uint64_t id, const std::string& part);
        void          Select(int map, int action, int binding, std::string part);
        void          FixSelection();                                    // after undo / delete: still in range
        void          SetMessage(std::string text, bool error) { m_message = std::move(text); m_messageIsError = error; }

        Core&                 m_core;
        std::filesystem::path m_file;
        bool                  m_visible = false;
        bool                  m_loaded  = false;

        InputActionAsset              m_asset;      // what is being edited
        InputActionAsset              m_saved;      // as on disk: the * when they differ
        std::vector<InputActionAsset> m_undo;
        std::vector<InputActionAsset> m_redo;
        bool                          m_editing = false;   // a drag or a text edit is going on: one undo step for all of it
        bool                          m_jumped  = false;   // Undo / Redo / Revert changed the asset: not a new edit

        // The selection: a map, maybe one of its actions, maybe one of that action's bindings,
        // maybe one part of that binding (a composite's "Up").
        int         m_map     = 0;
        int         m_action  = -1;
        int         m_binding = -1;
        std::string m_part;

        int  m_scheme        = 0;       // the filter: 0 = every scheme, n = m_asset.schemes[n - 1]
        char m_keyFilter[32] = {};      // the key list's search box

        // Listen: the key waiting for InputRebind.
        bool          m_listening = false;
        std::uint64_t m_listenId  = 0;
        std::string   m_listenPart;

        // The Live block: how often the selected action was performed, since it was selected.
        // Performed lasts one frame, too short to see, so it is counted instead.
        std::string m_livePath;
        int         m_livePerformed = 0;

        std::string m_message;
        bool        m_messageIsError = false;

        // The close prompt: open it next frame, and why its Save failed (shown in it).
        bool        m_askClose = false;
        std::string m_closeError;

        // The delete prompt: what is being deleted ("the action Player/Jump"), what uses it, and
        // which selection it was, so "Delete anyway" deletes that even if the selection moved.
        bool        m_askDelete = false;
        std::string m_deleteWhat;
        ActionUsage m_deleteUsage;
        int         m_deleteMap     = -1;
        int         m_deleteAction  = -1;
        int         m_deleteBinding = -1;

    };  // INPUTACTIONSPANEL CLASS

}   // NAMESPACE CRUCIBLE
