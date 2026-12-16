/*************************************************************************
* \file:         InputActionIO.h
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          9 December 2026
* \version       1.1
* \brief
*                Saving and loading Input Actions assets (.inputactions)
*                as versioned JSON, plus the text forms of keys, binding
*                ids and the enums, which the player's saved rebinds and
*                the editor also use.
*
* \details
*                The layout, with every optional field shown once:
*
*                  { "version": 1,
*                    "controlSchemes": [ { "name": "Gamepad", "devices": ["Gamepad"] } ],
*                    "maps": [ { "name": "Player", "id": "4a1f09c3b2e7d685",
*                      "enabledOnStart": true, "editorOnly": false,
*                      "actions": [ { "name": "Jump", "id": "c83e5a1d7f02b964",
*                        "type": "Button", "rebindable": true,
*                        "interaction": { "type": "Hold", "duration": 0.4 },
*                        "bindings": [
*                          { "id": "52ce8f1a0b3d7e96", "scheme": "Keyboard&Mouse", "key": "Space" },
*                          { "id": "e04d2b9c71a6f385", "scheme": "Gamepad", "key": "GamepadA",
*                            "processors": [ { "type": "Scale", "x": 2, "y": 2 } ] },
*                          { "id": "1b7c0e44a9d2f613", "analog": "LeftStick" },
*                          { "id": "9f3a61c2d4e5b708", "composite": "Vector2",
*                            "parts": { "Up": "W", "Down": "S", "Left": "A", "Right": "D" } } ] } ] } ] }
*
*                Fields at their default value are left out when saving, so
*                the file stays short enough to read in a diff. Keys are
*                saved by NAME ("Space", "Ctrl+Z"), so reordering KeyCode.h
*                never changes what a file means.
*
*                Loading never throws. A file that cannot be understood at
*                all (bad JSON, two maps with one name) is refused with an
*                error; smaller problems (an unknown key name, a missing id)
*                are repaired and reported as warnings, so one typo does not
*                take every control away.
*
*                Maps, actions and bindings each have an "id": random,
*                made once, never shown to players. Rebinds are saved
*                against a binding's id and script references against an
*                action's, so renames and reorders break neither.
*
* \history
*    -v1.0       first version
*    -v1.1       12 December 2026: ids on maps and actions
*
**************************************************************************/
#pragma once

// STL
#include <cstddef>
#include <cstdint>
#include <filesystem>
#include <span>
#include <string>
#include <string_view>
#include <vector>

// Crucible engine
#include "EngineExport.h"
#include "Input/InputActionTypes.h"

namespace Crucible {

    // Far bigger than any real asset (the game's is a few KB); stops a broken file eating memory.
    inline constexpr std::size_t kMaxInputActionsBytes = 1024 * 1024;

    // What "virtual path" the game's asset has, for AssetManager::Resolve. One project-wide
    // asset (Unity 1.8+'s "project-wide actions"), so there is one fixed place to find it.
    inline constexpr const char* kGameInputActionsPath = "Config/Game.inputactions";

    struct InputActionsResult {
        bool                     ok = false;
        std::string              error;      // why not, when !ok
        std::vector<std::string> warnings;   // what was repaired, when ok (log each one)
        InputActionAsset         asset;      // empty when !ok
    };  // INPUTACTIONSRESULT STRUCT

    // ------------------------------------------------------------------------------------------- //
    //  The asset
    // ------------------------------------------------------------------------------------------- //

    // Reads a .inputactions file's bytes. Never throws: problems come back in `error` / `warnings`.
    ENGINE_API InputActionsResult DecodeInputActions(std::span<const unsigned char> bytes);

    // Writes an asset as pretty-printed JSON, ready to save. Encode -> Decode gives the same asset.
    ENGINE_API std::string EncodeInputActions(const InputActionAsset& asset);

    // DecodeInputActions on a file's contents. A missing or unreadable file is an error.
    ENGINE_API InputActionsResult LoadInputActions(const std::filesystem::path& file);

    // EncodeInputActions into a file. False, with `error` filled in, if it cannot be written.
    ENGINE_API bool SaveInputActions(const std::filesystem::path& file, const InputActionAsset& asset, std::string& error);

    // ------------------------------------------------------------------------------------------- //
    //  Keys as text
    // ------------------------------------------------------------------------------------------- //

    // "Space", "Ctrl+Z", "Ctrl+Shift+F1", "LeftShift", "MouseLeft", "GamepadA". "None" when unbound.
    // Not KeyChordToString: that one refuses modifiers and mouse buttons as the key (they cannot
    // be shortcut keys), but a binding may well be LeftShift (Quick Boost) or MouseLeft (fire).
    ENGINE_API std::string BindingKeyToString(const KeyChord& chord);

    // The reverse. Modifiers (Ctrl, Control, Shift, Alt) come first, then exactly one key, by its
    // KeyCodeToString name, case-insensitive. A key that IS a modifier cannot also have modifiers
    // ("Ctrl+LeftShift"). "None" or "" gives an unbound chord. False (out untouched) otherwise.
    ENGINE_API bool ParseBindingKey(std::string_view text, KeyChord& out);

    // What a binding looks like in a menu or the editor: "Space", "Ctrl+Z", "LeftStick",
    // "W/A/S/D" (a Vector2 composite: Up/Left/Down/Right, Unity's order), "A/D" (an Axis1D:
    // Negative/Positive). "None" when nothing is bound.
    ENGINE_API std::string BindingDisplayString(const InputBinding& binding);

    // ------------------------------------------------------------------------------------------- //
    //  Binding ids and the player's overrides
    // ------------------------------------------------------------------------------------------- //

    // 16 lower-case hex digits, the way ids are saved.
    ENGINE_API std::string BindingIdToString(std::uint64_t id);
    // The reverse; false for anything but 1 to 16 hex digits, or for 0 (0 means "no id yet").
    ENGINE_API bool ParseBindingId(std::string_view text, std::uint64_t& out);
    // A fresh random id, never 0. Random rather than counted, so two people adding a binding on
    // two branches cannot make the same id.
    ENGINE_API std::uint64_t NewBindingId();

    // The key a player's rebind is saved under in UserSettings.json: the binding's id, plus
    // "/<part>" for one part of a composite ("9f3a61c2d4e5b708/Up").
    ENGINE_API std::string OverrideKey(std::uint64_t id, std::string_view part = {});

    // ------------------------------------------------------------------------------------------- //
    //  Enum names (the exact text saved in the file). FromString is case-sensitive and leaves
    //  `out` untouched when the text is not one of the names.
    // ------------------------------------------------------------------------------------------- //

    ENGINE_API const char* ToString(InputActionType type);
    ENGINE_API const char* ToString(CompositeKind kind);
    ENGINE_API const char* ToString(AnalogSource source);
    ENGINE_API const char* ToString(InputDevice device);
    ENGINE_API const char* ToString(InteractionKind kind);
    ENGINE_API const char* ToString(ProcessorKind kind);

    ENGINE_API bool FromString(std::string_view text, InputActionType& out);
    ENGINE_API bool FromString(std::string_view text, CompositeKind& out);
    ENGINE_API bool FromString(std::string_view text, AnalogSource& out);
    ENGINE_API bool FromString(std::string_view text, InputDevice& out);
    ENGINE_API bool FromString(std::string_view text, InteractionKind& out);
    ENGINE_API bool FromString(std::string_view text, ProcessorKind& out);

}   // NAMESPACE CRUCIBLE
