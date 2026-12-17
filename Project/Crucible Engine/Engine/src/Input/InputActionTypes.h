/*************************************************************************
* \file:         InputActionTypes.h
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          9 December 2026
* \version       1.1
* \brief
*                The data inside an Input Actions asset (.inputactions):
*                control schemes, action maps, actions, bindings,
*                interactions and processors. Plain structs, no behaviour.
*
* \details
*                Layers 3 and 4 of the input design (InputSystem.h has 1
*                and 2). Four levels, the same as Unity's Input Actions
*                window:
*
*                    asset -> map ("Player") -> action ("Jump")
*                          -> binding ("Space", or a WASD composite)
*
*                Gameplay asks for an ACTION ("Player/Jump"), never for a
*                key, so a key can change (in the editor, or by the player
*                in the options menu) without touching any code.
*
*                Nothing here reads input: InputActionSystem does that every
*                frame, and InputActionIO saves and loads these structs.
*                The structs are what the editor edits, which is why they
*                are plain data the editor can copy for undo.
*
* \history
*    -v1.0       first version: maps, actions, bindings, composites,
*                control schemes, interactions, processors
*    -v1.1       12 December 2026: maps and actions have ids too, so a
*                script's InputActionReference survives a rename
*
**************************************************************************/
#pragma once

// STL
#include <array>
#include <cstdint>
#include <span>
#include <string>
#include <vector>

// Crucible engine
#include "Input/KeyChord.h"
#include "Input/KeyCode.h"

namespace Crucible {

    // ------------------------------------------------------------------------------------------- //
    //  Enums. Each is saved by NAME (InputActionIO), so their order can change freely.
    // ------------------------------------------------------------------------------------------- //

    // What an action gives back. Unity: Button, Value (float), Value (Vector2).
    enum class InputActionType : std::uint8_t {
        Button,     // down or up: Jump, Reload
        Axis,       // one number, -1..1 for keys and sticks: a throttle, a zoom
        Vector2     // two numbers: Move (WASD or a stick), Look (mouse movement)
    };

    // A binding made of several keys that together give one value. Unity: 1D Axis, 2D Vector.
    enum class CompositeKind : std::uint8_t {
        None,       // not a composite: one key, one chord or one analog control
        Axis1D,     // parts Negative and Positive: positive minus negative (-1, 0 or +1)
        Vector2     // parts Up, Down, Left, Right: (right - left, up - down)
    };

    // A control that gives a number rather than down/up. A KeyCode cannot hold these: they live
    // beside the key bitset in Crucible::Input (GetMouseDelta, GetGamepadLeftStick, ...).
    enum class AnalogSource : std::uint8_t {
        None,
        MouseDelta,     // pixels moved this frame - a distance, so never times dt
        MouseScroll,    // wheel notches this frame
        LeftStick,      // -1..1 per axis, up positive, dead zone already applied
        RightStick,
        LeftTrigger,    // 0..1
        RightTrigger
    };

    // Where a control physically is. Worked out from the KeyCode or AnalogSource, never saved, so a
    // binding cannot claim to be on the gamepad while holding a keyboard key.
    enum class InputDevice : std::uint8_t {
        None,       // an unbound binding
        Keyboard,
        Mouse,
        Gamepad
    };

    // How a held button turns into "performed". Unity: Hold, Tap, MultiTap interactions.
    // Without one, an action is performed the moment it is pressed.
    enum class InteractionKind : std::uint8_t {
        None,
        Hold,       // performed once it has been held for `duration` (a charge, a "hold F to swap")
        Tap,        // performed on release, if released within `duration` (a quick press only)
        MultiTap    // performed on the last of `tapCount` quick taps (a double-tap dodge)
    };

    // A step that changes a binding's value before the action sees it. Unity: processors.
    enum class ProcessorKind : std::uint8_t {
        Invert,     // flips the sign: x != 0 flips X (and an Axis), y != 0 flips Y
        Scale,      // multiplies: X (and an Axis) by x, Y by y
        Clamp,      // Axis: kept within x..y. Vector2: its LENGTH kept within x..y
        Normalize,  // Axis: -1, 0 or +1. Vector2: length 1 (zero stays zero). x, y unused
        Deadzone    // below x reads 0, above y reads full, rescaled between (Unity's StickDeadzone)
    };

    // ------------------------------------------------------------------------------------------- //
    //  Structs. All are plain values with ==, so the editor can keep a copy for undo and tell
    //  whether anything changed by comparing it with the saved one.
    // ------------------------------------------------------------------------------------------- //

    // An action's interaction. Lives on the ACTION, not on each binding (Unity allows both): one
    // rule for the whole action is all the game needs, and it keeps the editor to one dropdown.
    struct InputInteraction {
        InteractionKind kind     = InteractionKind::None;
        float           duration = 0.0f;    // seconds. Hold: how long to hold. Tap / MultiTap: the longest one press may last
        int             tapCount = 2;       // MultiTap: how many taps
        float           tapDelay = 0.75f;   // MultiTap: the longest gap between one release and the next press

        bool operator==(const InputInteraction&) const = default;
    };  // INPUTINTERACTION STRUCT

    // An interaction of `kind` with Unity's default timings (InputSettings.defaultHoldTime 0.4 s,
    // defaultTapTime 0.2 s, multiTapDelayTime 0.75 s), so a new one already feels right.
    inline InputInteraction DefaultInteraction(InteractionKind kind) {
        InputInteraction interaction;
        interaction.kind = kind;
        interaction.duration = kind == InteractionKind::Hold ? 0.4f
                             : kind == InteractionKind::None ? 0.0f
                             : 0.2f;
        return interaction;
    }   // DefaultInteraction()

    // One processor. x and y mean different things per kind (see ProcessorKind) rather than each
    // kind having its own struct: one small struct keeps saving, loading and undo trivial.
    struct InputProcessor {
        ProcessorKind kind = ProcessorKind::Scale;
        float         x    = 1.0f;
        float         y    = 1.0f;

        bool operator==(const InputProcessor&) const = default;
    };  // INPUTPROCESSOR STRUCT

    // A processor of `kind` that changes nothing until edited, except Invert (which flips both
    // axes, the usual reason to add one) and Deadzone (Unity's stick defaults, 0.125 .. 0.925).
    inline InputProcessor DefaultProcessor(ProcessorKind kind) {
        InputProcessor processor;
        processor.kind = kind;
        switch (kind) {
        case ProcessorKind::Invert:    processor.x = 1.0f;   processor.y = 1.0f;   break;
        case ProcessorKind::Scale:     processor.x = 1.0f;   processor.y = 1.0f;   break;
        case ProcessorKind::Clamp:     processor.x = -1.0f;  processor.y = 1.0f;   break;
        case ProcessorKind::Normalize: processor.x = 0.0f;   processor.y = 0.0f;   break;
        case ProcessorKind::Deadzone:  processor.x = 0.125f; processor.y = 0.925f; break;
        }
        return processor;
    }   // DefaultProcessor()

    // One row of a composite: "Up: W". An unbound part has chord.key == KeyCode::Unknown.
    struct InputBindingPart {
        std::string name;       // "Negative", "Positive", "Up", "Down", "Left", "Right"
        KeyChord    chord;      // a key, with Ctrl / Shift / Alt only if they must be held

        bool operator==(const InputBindingPart&) const = default;
    };  // INPUTBINDINGPART STRUCT

    // One control that drives an action. Exactly one of three shapes:
    //   composite != None          -> parts holds 2 (Axis1D) or 4 (Vector2) keys
    //   analog    != None          -> one stick, trigger or mouse movement
    //   otherwise                  -> chord: one key, or a key with modifiers ("Ctrl+Z")
    struct InputBinding {
        // Stable and random, made once when the binding is added. The player's rebinds are saved
        // against it (UserSettings.json), so reordering or renaming in the editor keeps them.
        std::uint64_t id = 0;

        CompositeKind                 composite = CompositeKind::None;
        KeyChord                      chord;
        AnalogSource                  analog    = AnalogSource::None;
        std::vector<InputBindingPart> parts;

        // The control scheme this binding belongs to ("Keyboard&Mouse", "Gamepad"); empty = every
        // scheme. All schemes work at once - this only groups bindings for the options menu's
        // keyboard and gamepad columns, the editor's filter, and which device a rebind listens to.
        std::string scheme;

        std::vector<InputProcessor> processors;   // applied in order, to this binding's value only

        bool operator==(const InputBinding&) const = default;
    };  // INPUTBINDING STRUCT

    struct InputAction {
        // Stable and random like a binding's id, from the same id space (InputActionIO checks the
        // three kinds together). A script's InputActionReference field saves THIS, not the name,
        // so renaming the action or its map never breaks the script (Unity's action GUID).
        std::uint64_t    id = 0;
        std::string      name;                          // "Jump": unique in its map, no '/'
        InputActionType  type       = InputActionType::Button;
        bool             rebindable = true;             // false: the options menu never lists it (debug keys)
        InputInteraction interaction;                   // Button actions only; ignored for Axis / Vector2
        std::vector<InputBinding> bindings;

        bool operator==(const InputAction&) const = default;
    };  // INPUTACTION STRUCT

    // A group of actions switched on and off together: a menu turns "Player" off while it is open.
    struct InputActionMap {
        // Stable and random, like an action's. Keeps the map's on / off state through a rename
        // during Play (InputActions keys that state by id, not by name).
        std::uint64_t id = 0;
        std::string name;                   // "Player": unique in the asset, no '/'
        bool        enabledOnStart = true;
        // On only inside the editor (Edit and Play), never in the standalone game - for test keys
        // like the Debug map's K (damage) and H (heal). Decided by the app, not Debug / Release,
        // because the team runs the editor in Release too.
        bool        editorOnly = false;
        std::vector<InputAction> actions;

        bool operator==(const InputActionMap&) const = default;
    };  // INPUTACTIONMAP STRUCT

    // A named set of devices. Unity: control schemes ("Keyboard&Mouse", "Gamepad").
    struct InputControlScheme {
        std::string              name;
        std::vector<InputDevice> devices;

        bool operator==(const InputControlScheme&) const = default;
    };  // INPUTCONTROLSCHEME STRUCT

    // The whole .inputactions file.
    struct InputActionAsset {
        std::vector<InputControlScheme> schemes;
        std::vector<InputActionMap>     maps;

        bool operator==(const InputActionAsset&) const = default;
    };  // INPUTACTIONASSET STRUCT

    // ------------------------------------------------------------------------------------------- //
    //  Small helpers on the data. Inline: they are a switch or a comparison, nothing to export.
    // ------------------------------------------------------------------------------------------- //

    // Which device a key is on, from where it sits in KeyCode.h (keys, then mouse buttons, then
    // gamepad buttons). Relies on that order, which KeyCode.h already promises to keep.
    constexpr InputDevice DeviceOf(KeyCode key) {
        if (key == KeyCode::Unknown || key >= KeyCode::Count) return InputDevice::None;
        if (key >= KeyCode::GamepadA)                          return InputDevice::Gamepad;
        if (key >= KeyCode::MouseLeft)                         return InputDevice::Mouse;
        return InputDevice::Keyboard;
    }   // DeviceOf(KeyCode)

    constexpr InputDevice DeviceOf(AnalogSource source) {
        switch (source) {
        case AnalogSource::MouseDelta:
        case AnalogSource::MouseScroll:  return InputDevice::Mouse;
        case AnalogSource::LeftStick:
        case AnalogSource::RightStick:
        case AnalogSource::LeftTrigger:
        case AnalogSource::RightTrigger: return InputDevice::Gamepad;
        case AnalogSource::None:         break;
        }
        return InputDevice::None;
    }   // DeviceOf(AnalogSource)

    // A binding's device: its analog control, its key, or a composite's first bound part.
    inline InputDevice DeviceOf(const InputBinding& binding) {
        if (binding.analog != AnalogSource::None) return DeviceOf(binding.analog);
        if (binding.composite == CompositeKind::None) return DeviceOf(binding.chord.key);
        for (const InputBindingPart& part : binding.parts)
            if (part.chord.key != KeyCode::Unknown) return DeviceOf(part.chord.key);
        return InputDevice::None;
    }   // DeviceOf(InputBinding)

    // The part names a composite has, in the order the editor lists them. Empty for None.
    inline std::span<const char* const> CompositePartNames(CompositeKind kind) {
        static constexpr std::array<const char*, 2> kAxis1D  = { "Negative", "Positive" };
        static constexpr std::array<const char*, 4> kVector2 = { "Up", "Down", "Left", "Right" };
        switch (kind) {
        case CompositeKind::Axis1D:  return kAxis1D;
        case CompositeKind::Vector2: return kVector2;
        case CompositeKind::None:    break;
        }
        return {};
    }   // CompositePartNames()

}   // NAMESPACE CRUCIBLE
