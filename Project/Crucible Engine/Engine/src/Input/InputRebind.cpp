/*************************************************************************
* \file:         InputRebind.cpp
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          9 December 2026
* \version       1.2
* \brief
*                Crucible::InputRebind: listens for the key a binding should
*                get (see InputRebind.h for the rules).
*
* \details
*                The one rebind's state lives in this file. Start copies
*                what it needs from the asset (where the binding is, which
*                devices its scheme allows, the asset itself for the
*                conflict check), so an editor edit of its working copy
*                while listening can't leave a dangling pointer.
*
*                UpdateInputRebind (InputActionInternal.h) is called by
*                InputActions::Update, which also keeps every action at
*                zero while this listens.
*
* \history
*    -v1.0       first version
*    -v1.1       11 December 2026: FindConflict also checks the other parts
*                of the binding's own composite, and keeps the binding id and part
*    -v1.2       29 December 2026: IsCapturingMouse (Hugo)
*
**************************************************************************/
#include "Input/InputRebind.h"

// STL
#include <algorithm>
#include <vector>

// Crucible engine
#include "Diagnostics/Logger.h"
#include "Input/InputActionInternal.h"
#include "Input/InputActionIO.h"        // BindingKeyToString, BindingIdToString (log text)
#include "Input/InputActionSystem.h"
#include "Input/InputActionTypes.h"
#include "Input/InputSystem.h"

namespace Crucible {

    namespace {

        struct RebindState {
            InputRebind::State state      = InputRebind::State::Idle;
            std::uint64_t      bindingId  = 0;
            std::string        part;
            bool               allowMouse = false;
            bool               live       = true;      // the game's asset: compare with the player's keys

            InputActionAsset         asset;            // a copy of the asset the binding is in
            std::string              mapName;
            std::string              actionName;
            std::vector<InputDevice> devices;          // which devices count; empty = any

            KeyCode       pendingModifier = KeyCode::Unknown;   // a modifier down, nothing else yet
            KeyChord      result;
            std::string   conflict;             // "Map/Action" or "Map/Action/Part", "" if none
            std::uint64_t conflictId = 0;       // the binding that already uses the result
            std::string   conflictPart;         // its part, "" for a plain key

            bool endedThisFrame = false;    // Finish ran since the last UpdateInputRebind began
        };  // REBINDSTATE STRUCT

        RebindState s_rebind;

        bool IsModifier(KeyCode key) {
            return key == KeyCode::LeftControl || key == KeyCode::RightControl
                || key == KeyCode::LeftShift   || key == KeyCode::RightShift
                || key == KeyCode::LeftAlt     || key == KeyCode::RightAlt;
        }

        // May this key be the new binding? Mouse only when allowed; then the scheme's devices.
        bool Allowed(KeyCode key) {
            const InputDevice device = DeviceOf(key);
            if (device == InputDevice::Mouse && !s_rebind.allowMouse) return false;
            return s_rebind.devices.empty()
                || std::find(s_rebind.devices.begin(), s_rebind.devices.end(), device) != s_rebind.devices.end();
        }

        // The key the binding (or part) has now: the player's for the live asset, else the copy's.
        KeyChord KeyOf(const InputBinding& binding, std::string_view part, const KeyChord& inAsset) {
            return s_rebind.live ? InputActions::GetBindingKey(binding.id, part) : inAsset;
        }

        // Who in the binding's own map already uses `chord`: fills s_rebind.conflict, conflictId
        // and conflictPart, or leaves them empty.
        //   - Another action: any of its keys counts.
        //   - Its own action: only another PART of a composite (Up against Down, Left, Right).
        //     Those cancel out on one key, so Move would read zero and the player couldn't walk.
        //     Its other plain bindings are fine (Space and GamepadA both jump), and so is the same
        //     part of a second composite (Up on W and on the Up arrow).
        void FindConflict(const KeyChord& chord) {
            if (!chord.IsValid()) return;
            for (const InputActionMap& map : s_rebind.asset.maps) {
                if (map.name != s_rebind.mapName) continue;
                for (const InputAction& action : map.actions) {
                    const bool own = action.name == s_rebind.actionName;
                    for (const InputBinding& binding : action.bindings) {
                        if (binding.analog != AnalogSource::None) continue;
                        if (binding.composite == CompositeKind::None) {
                            if (!own && KeyOf(binding, {}, binding.chord) == chord) {
                                s_rebind.conflict   = map.name + "/" + action.name;
                                s_rebind.conflictId = binding.id;
                                return;
                            }
                            continue;
                        }
                        for (const InputBindingPart& p : binding.parts) {
                            if (own && p.name == s_rebind.part) continue;     // itself, or the same direction
                            if (KeyOf(binding, p.name, p.chord) == chord) {
                                s_rebind.conflict     = map.name + "/" + action.name + "/" + p.name;
                                s_rebind.conflictId   = binding.id;
                                s_rebind.conflictPart = p.name;
                                return;
                            }
                        }
                    }
                }
            }
        }

        void Finish(InputRebind::State state) {
            s_rebind.state = state;
            s_rebind.endedThisFrame = true;
            if (state == InputRebind::State::Done) {
                FindConflict(s_rebind.result);
                CRU_INFO("[InputRebind] {}/{}{}{} -> {}{}", s_rebind.mapName, s_rebind.actionName,
                         s_rebind.part.empty() ? "" : " ", s_rebind.part, BindingKeyToString(s_rebind.result),
                         s_rebind.conflict.empty() ? "" : " (also used by " + s_rebind.conflict + ")");
            }
            s_rebind.asset = InputActionAsset{};    // not needed any more
        }

    }   // ANONYMOUS NAMESPACE

    bool InputRebind::Start(std::uint64_t bindingId, std::string_view part, bool allowMouse, const InputActionAsset* asset) {

        const InputActionAsset* source = asset ? asset : InputActions::GetAsset();
        if (!source) return false;
        if (IsListening()) Cancel();

        // Find the binding, and check it has a key there to replace.
        for (const InputActionMap& map : source->maps) {
            for (const InputAction& action : map.actions) {
                for (const InputBinding& binding : action.bindings) {
                    if (binding.id != bindingId) continue;
                    const bool hasKey = binding.analog == AnalogSource::None
                        && (binding.composite == CompositeKind::None
                                ? part.empty()
                                : std::any_of(binding.parts.begin(), binding.parts.end(), [&](const InputBindingPart& p) { return p.name == part; }));
                    if (!hasKey) {
                        CRU_WARN("[InputRebind] {}/{} binding {} has no key \"{}\" to rebind", map.name, action.name, BindingIdToString(bindingId), part);
                        return false;
                    }

                    s_rebind            = RebindState{};
                    s_rebind.state      = State::Listening;
                    s_rebind.bindingId  = bindingId;
                    s_rebind.part       = std::string(part);
                    s_rebind.allowMouse = allowMouse;
                    s_rebind.live       = asset == nullptr;
                    s_rebind.asset      = *source;
                    s_rebind.mapName    = map.name;
                    s_rebind.actionName = action.name;
                    for (const InputControlScheme& scheme : source->schemes)
                        if (scheme.name == binding.scheme) s_rebind.devices = scheme.devices;
                    return true;
                }
            }
        }
        CRU_WARN("[InputRebind] no binding {} in the asset", BindingIdToString(bindingId));
        return false;

    }   // InputRebind::Start()

    void InputRebind::Cancel() {
        if (IsListening()) Finish(State::Cancelled);
    }

    InputRebind::State InputRebind::GetState()    { return s_rebind.state; }
    bool               InputRebind::IsListening() { return s_rebind.state == State::Listening; }
    bool               InputRebind::IsCapturingKeys() { return IsListening() || s_rebind.endedThisFrame; }
    bool               InputRebind::IsCapturingMouse() { return IsCapturingKeys() && s_rebind.allowMouse; }
    KeyChord           InputRebind::GetResult()   { return s_rebind.result; }
    std::string        InputRebind::GetConflict() { return s_rebind.conflict; }
    std::uint64_t      InputRebind::GetConflictBindingId() { return s_rebind.conflictId; }
    std::string        InputRebind::GetConflictPart()      { return s_rebind.conflictPart; }

    void UpdateInputRebind() {

        // A new frame: a rebind that ended last frame no longer holds this frame's keys.
        s_rebind.endedThisFrame = false;
        if (s_rebind.state != InputRebind::State::Listening) return;

        // Alt+Tab: Alt went down here, and leaving the window let go of it. That is no choice of
        // Alt as the key, so forget it and keep listening until the player is back.
        if (!Input::HasFocus()) { s_rebind.pendingModifier = KeyCode::Unknown; return; }

        // Escape cancels, so a player can back out without losing the old key.
        if (Input::IsPressed(KeyCode::Escape)) { Finish(InputRebind::State::Cancelled); return; }

        const bool ctrl  = Input::IsDown(KeyCode::LeftControl) || Input::IsDown(KeyCode::RightControl);
        const bool shift = Input::IsDown(KeyCode::LeftShift)   || Input::IsDown(KeyCode::RightShift);
        const bool alt   = Input::IsDown(KeyCode::LeftAlt)     || Input::IsDown(KeyCode::RightAlt);

        // IsPressed (went down THIS frame), so a key already held when listening started -
        // the Enter or click that pressed the menu's button - doesn't count until pressed again.
        for (auto k = static_cast<std::size_t>(KeyCode::Unknown) + 1; k < static_cast<std::size_t>(KeyCode::Count); ++k) {
            const auto key = static_cast<KeyCode>(k);
            if (!Input::IsPressed(key) || !Allowed(key)) continue;

            if (IsModifier(key)) {
                // Maybe the start of a chord ("Ctrl+..."), maybe a modifier on its own: wait.
                s_rebind.pendingModifier = key;
                continue;
            }

            KeyChord chord{ key };
            if (DeviceOf(key) != InputDevice::Gamepad) {    // Shift+GamepadA would mean nothing
                chord.ctrl  = ctrl;
                chord.shift = shift;
                chord.alt   = alt;
            }
            s_rebind.result = chord;
            Finish(InputRebind::State::Done);
            return;
        }

        // A modifier let go with no key pressed meanwhile: the modifier alone (Quick Boost's LeftShift).
        if (s_rebind.pendingModifier != KeyCode::Unknown && Input::IsReleased(s_rebind.pendingModifier)) {
            s_rebind.result = KeyChord{ s_rebind.pendingModifier };
            Finish(InputRebind::State::Done);
        }

    }   // UpdateInputRebind()

}   // NAMESPACE CRUCIBLE
