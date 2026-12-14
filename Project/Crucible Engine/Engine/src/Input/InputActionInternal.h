/*************************************************************************
* \file:         InputActionInternal.h
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          9 December 2026
* \version       1.1
* \brief
*                struct InputActions::Impl: everything InputActions holds -
*                the asset, which maps are on, and each action's state from
*                frame to frame.
*
* \details
*                Engine-internal: only the Input folder's .cpp files include
*                it, never a public header, so its STL members never reach
*                Game (the pimpl's whole point, as in PhysicsInternal.h).
*
*                The asset stays in its nested form (maps -> actions ->
*                bindings) because that is what the editor edits. Update
*                walks a FLAT list of actions built from it once per asset
*                change, so a frame never searches by name.
*
* \history
*    -v1.0       first version
*    -v1.1       12 December 2026: slots found by action id; map states by
*                map id; parked rebinds
*
**************************************************************************/
#pragma once

// STL
#include <cstdint>
#include <filesystem>
#include <string>
#include <unordered_map>
#include <unordered_set>
#include <vector>

// Crucible engine
#include "Configuration/UserSettings.h"     // InputSettings::bindingOverrides
#include "Input/InputActionSystem.h"
#include "Input/InputActionTypes.h"
#include "Math/Math.h"

namespace Crucible {

    // One action's state, kept from one frame to the next.
    struct InputActionState {
        // Down / value after this frame's Update, and the same from the frame before: the
        // "this frame" queries compare the two, as Input::IsPressed compares its snapshots.
        bool       down         = false;
        bool       previousDown = false;
        Math::vec2 value{ 0.0f, 0.0f };

        // Set when the map comes (back) on, or the asset changes, while a Button is held: the
        // action stays up until every binding has been released, so the key or click that
        // closed a menu does not also act in the game. Value actions (Move) read at once.
        bool needsRelease = false;

        // Interactions.
        bool  performed  = false;   // this frame
        bool  inProgress = false;
        bool  fired      = false;   // Hold: already performed during this press
        bool  tooLong    = false;   // Tap / MultiTap: this press already lasted too long
        float heldTime   = 0.0f;    // seconds since the press
        float gapTime    = 0.0f;    // MultiTap: seconds since the last tap's release
        int   taps       = 0;       // MultiTap: taps so far
    };  // INPUTACTIONSTATE STRUCT

    // Where an action sits in the nested asset.
    struct InputActionRef {
        std::size_t map    = 0;
        std::size_t action = 0;
    };  // INPUTACTIONREF STRUCT

    // A chord binding's key and modifiers, gathered from every map so that "the binding with
    // more modifiers wins" can be checked without walking the whole asset per key.
    struct InputChordUse {
        std::size_t   map  = 0;
        KeyCode       key  = KeyCode::Unknown;
        std::uint8_t  mods = 0;     // bit 0 Ctrl, bit 1 Shift, bit 2 Alt
    };  // INPUTCHORDUSE STRUCT

    struct InputActions::Impl {

        // --- the asset --------------------------------------------------------------------- //

        std::filesystem::path assetFile;   // where it was loaded from, for messages
        bool                  inEditor = false;
        InputActionAsset      asset;       // the team's, as loaded or as the editor set it
        InputSettings*        settings = nullptr;  // the player's overrides (Core's UserSettings::input), or null

        // --- built from the asset (Rebuild) ------------------------------------------------- //

        // `asset` with the player's overrides applied: what every frame and query reads. Two
        // copies, so the editor (GetAsset) never sees, and never saves, one player's rebinds.
        InputActionAsset effective;

        std::vector<InputActionRef>   actions;      // every action, map by map
        std::vector<InputActionState> states;       // one per entry of `actions`
        std::vector<std::size_t>      firstBinding; // per action: its first entry in bindingActive
        std::vector<bool>             bindingActive;// per binding, last frame: was it in use? (control scheme)
        std::vector<InputChordUse>    chords;       // every binding or part that needs modifiers

        // --- handles ------------------------------------------------------------------------ //

        // A slot is found either by name (Find("Player/Jump"): slotIds[n] == 0, slotPaths[n] is
        // the name) or by action id (FindById, from a script's InputActionReference: slotIds[n]
        // is the id, slotPaths[n] the name it had when found, for messages). slotAction[n] is its
        // index in `actions`, or -1 while the asset has no such action. Rebuild re-points a name
        // slot by name and an id slot by id, so a rename keeps every id slot working. Slots are
        // never removed, so handles never dangle.
        std::vector<std::string>                       slotPaths;
        std::vector<std::uint64_t>                     slotIds;
        std::vector<int>                               slotAction;
        std::unordered_map<std::string, std::uint32_t> slotByPath;
        std::unordered_map<std::uint64_t, std::uint32_t> slotById;
        std::unordered_set<std::string>                reportedMissing;     // one error per wrong name
        std::unordered_set<std::uint64_t>              reportedMissingIds;  // one error per missing id

        // Rebinds in UserSettings that fit no binding right now (its binding was deleted, or its
        // action made not rebindable). Kept in the file, unused, rather than erased: an undo, a
        // branch switch or a restored asset brings them back. Refilled by every Rebuild.
        std::size_t parkedOverrides = 0;

        // --- maps and schemes ------------------------------------------------------------------ //

        // By map id, not by index or name, so a map keeps its on/off state when the editor
        // reorders, renames or edits the asset during Play. A map not in here yet starts as its
        // enabledOnStart says.
        std::unordered_map<std::uint64_t, bool> mapEnabled;
        bool                                  warnedEditorOnly = false;
        std::string                           currentScheme;

        // An InputRebind is listening (or finished this frame): every action reads zero, so the
        // key pressed only rebinds. Map states are left alone, so no script's choice is undone.
        bool suspended = false;

        // --- work ----------------------------------------------------------------------------- //

        // Rebuilds everything above from `asset` and the overrides, keeping slots and map
        // states. `unused`, if given, gets the overrides that fit no binding.
        void Rebuild(std::vector<std::string>* unused = nullptr);
        // The index in `actions` of the action with this id, or -1.
        int IndexOfId(std::uint64_t actionId) const;
        // "Map/Action" of entry `index` in `actions`, as the asset names it now.
        std::string PathOf(std::size_t index) const;
        // `effective` = `asset` + the overrides (the first half of Rebuild).
        void ApplyOverrides(std::vector<std::string>* unused);
        // Is map `index` on right now (editorOnly maps are off outside the editor)?
        bool MapOn(std::size_t index) const;
        // This frame's down state of one key binding, with the modifier rules applied.
        bool ChordDown(const KeyChord& chord, std::uint8_t heldMods) const;
        // One action's whole frame: bindings -> value -> down -> interaction.
        void UpdateAction(std::size_t index, float dt, std::uint8_t heldMods);
        // The state of the action behind a handle, or null.
        const InputActionState* StateOf(const InputActionHandle& handle) const;
        const InputAction*      ActionOf(const InputActionHandle& handle) const;

    };  // INPUTACTIONS::IMPL STRUCT

    // InputRebind's once-per-frame listening (InputRebind.cpp). Called by InputActions::Update
    // before the actions, so the rebind sees each key first.
    void UpdateInputRebind();

}   // NAMESPACE CRUCIBLE
