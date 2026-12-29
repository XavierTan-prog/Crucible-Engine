/*************************************************************************
* \file:         InputRebind.h
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          9 December 2026
* \version       1.2
* \brief
*                Crucible::InputRebind: "press a key" for one binding - the
*                options menu's rebind button and the editor's Listen
*                button. Unity: PerformInteractiveRebinding.
*
* \details
*                One rebind at a time, for the whole program (a player only
*                rebinds one key at once), so it is static like InputActions:
*
*                    InputRebind::Start(binding.id, "Up", true);     // after the click
*                    ...every frame:
*                    if (InputRebind::GetState() == InputRebind::State::Done) {
*                        if (!InputRebind::GetConflict().empty()) AskToSwap();
*                        InputActions::SetBindingOverride(binding.id, "Up", InputRebind::GetResult());
*                    }
*
*                It only LISTENS: the game applies the result as an override,
*                the editor writes it into its asset. InputActions::Update
*                drives it (once per frame, from Core), and while it listens
*                every action reads zero, so the key pressed only rebinds -
*                Escape to cancel doesn't also open the pause menu.
*
*                What counts, frame by frame:
*                  - a key, button or gamepad button going down: done, with
*                    the Ctrl / Shift / Alt held at that moment ("Ctrl+Z");
*                  - a modifier pressed and released with nothing between:
*                    the modifier alone ("LeftShift");
*                  - Escape: cancelled, the old key stays (bind Escape from
*                    the editor's key list instead);
*                  - only the binding's control scheme's devices: a Gamepad
*                    binding takes only gamepad buttons, a Keyboard&Mouse one
*                    never takes them; a binding with no scheme takes any;
*                  - mouse buttons and the wheel only when Start allows
*                    them. The UI ignores the mouse meanwhile
*                    (IsCapturingMouse), so the click that becomes the key
*                    doesn't also press the button under it.
*
* \history
*    -v1.0       first version
*    -v1.1       11 December 2026: a composite part clashing with another part
*                of its own composite (Up and Down both S) counts as a conflict;
*                the conflict also gives its binding id and part, for a swap
*    -v1.2       29 December 2026: IsCapturingMouse, for rows that take
*                mouse buttons (Hugo)
*
**************************************************************************/
#pragma once

// STL
#include <cstdint>
#include <string>
#include <string_view>

// Crucible engine
#include "EngineExport.h"
#include "Input/KeyChord.h"

namespace Crucible {

    struct InputActionAsset;

    class ENGINE_API InputRebind {

    public:

        enum class State : std::uint8_t {
            Idle,           // never started
            Listening,      // waiting for a key
            Done,           // GetResult has the key (stays Done until the next Start)
            Cancelled       // Escape or Cancel: nothing to apply
        };

        /*!
            \brief
            Starts listening for a new key for one key binding (a plain binding, or a
            composite's part). A rebind already listening is cancelled first.
            \param bindingId   InputBinding::id
            \param part        the composite's part ("Up"), or empty for a plain binding
            \param allowMouse  true: mouse buttons count too (a "Fire" row in the options menu)
            \param asset       the asset the binding is in: the editor's working copy, or null
                               for the game's live one (then conflicts use the player's keys)
            \return
            False if the asset has no key binding with that id and part (a stick has no key).
        */
        static bool Start(std::uint64_t bindingId, std::string_view part = {}, bool allowMouse = false,
                          const InputActionAsset* asset = nullptr);

        /*!  \brief Stops listening; the state becomes Cancelled. Nothing happens if not listening. */
        static void Cancel();

        static State GetState();
        static bool  IsListening();

        /*!
            \brief
            Listening now, or it ended during this frame's update (the key it took, or the
            Escape that cancelled it, went down this frame). The editor locks the keyboard away
            from its own shortcuts while true, so Ctrl+S bound to an action doesn't also save
            the scene, and Escape doesn't also close a popup.
        */
        static bool  IsCapturingKeys();

        /*!
            \brief
            The same for the mouse: true while a rebind that takes mouse buttons listens, and
            for the rest of the frame it ended in. UIInputSystem gives no element the mouse then.
        */
        static bool  IsCapturingMouse();

        /*!  \brief The key that was pressed, once Done. */
        static KeyChord GetResult();

        /*!
            \brief
            Once Done: who else in the same map already uses the result, or "" if nobody:
            "Map/Action" for a plain key ("Player/ShoulderLeft"), "Map/Action/Part" for a
            composite's part ("Player/Move/Down"). Another part of the binding's own composite
            counts too: Up and Down on one key cancel out, so the player can't walk. The menu
            offers to swap; the editor warns and keeps it.
        */
        static std::string GetConflict();

        /*!  \brief Once Done with a conflict: the binding that already uses the result (0 if none). */
        static std::uint64_t GetConflictBindingId();

        /*!  \brief Once Done with a conflict: that binding's part ("Down"), or "" for a plain key. */
        static std::string GetConflictPart();

    };  // INPUTREBIND CLASS

}   // NAMESPACE CRUCIBLE
