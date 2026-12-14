/*************************************************************************
* \file:         InputActionSystem.h
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          9 December 2026
* \version       1.1
* \brief
*                Crucible::InputActions: named actions ("Player/Jump") on
*                top of Crucible::Input's keys, read once per frame from the
*                game's Input Actions asset. Unity: the Input System's
*                InputAction / InputActionMap.
*
* \details
*                Gameplay looks an action up once and keeps the handle:
*
*                    InputActionHandle jump = InputActions::Find("Player/Jump");
*                    if (InputActions::WasPressedThisFrame(jump)) Jump();
*                    Math::vec2 move = InputActions::ReadVector2(InputActions::Find("Player/Move"));
*                    InputActions::SetMapEnabled("Player", false);   // a menu takes over
*
*                A name breaks when the team renames the action; an id does
*                not. C# scripts hold an InputActionReference field (the id,
*                picked in the Inspector); C++ keeps the id as a constant:
*
*                    InputActionHandle jump = InputActions::FindById(0xc83e5a1d7f02b964);  // Player/Jump
*
*                Core owns the one instance and calls Update right after
*                PollEvents, so every system and script in a frame sees the
*                same action states (the same rule Input's snapshot follows).
*                The queries are static, like Input's, so gameplay never has
*                to reach through Core.
*
*                Pimpl: the asset, the per-action state and every STL member
*                live in InputActions::Impl (InputActionInternal.h), so this
*                exported class holds one pointer and Game's headers never
*                see a container (no C4251).
*
*                Crucible::Input is unchanged and still answers raw key
*                questions (Input::IsPressed(KeyCode::K)) for test scripts.
*
* \history
*    -v1.0       first version: find, read, maps, control schemes,
*                interactions, processors, the player's binding
*                overrides (rebinds)
*    -v1.1       12 December 2026: FindById / GetPathById (action
*                references survive renames); rebinds that fit nothing are
*                parked instead of erased
*
**************************************************************************/
#pragma once

// STL
#include <cstddef>
#include <cstdint>
#include <filesystem>
#include <string>
#include <string_view>

// Crucible engine
#include "EngineExport.h"
#include "Input/KeyChord.h"
#include "Math/Math.h"

namespace Crucible {

    struct InputActionAsset;
    struct InputSettings;

    /*!
        \brief
        A found action: a slot in a table that only ever grows. When the asset changes (the
        editor saves it during Play), each slot is pointed at its action again - by name if it
        came from Find, by id if it came from FindById - so a handle kept from OnCreate never
        dangles: it reads zero while there is no such action, and works again once there is.
    */
    struct InputActionHandle {
        static constexpr std::uint32_t kInvalid = 0xFFFFFFFFu;

        std::uint32_t slot = kInvalid;

        bool IsValid() const { return slot != kInvalid; }
        bool operator==(const InputActionHandle&) const = default;
    };  // INPUTACTIONHANDLE STRUCT

    class ENGINE_API InputActions {

    public:

        InputActions();
        ~InputActions();

        // One instance, owned by Core; the static queries go through it.
        InputActions(const InputActions&) = delete;
        InputActions& operator=(const InputActions&) = delete;

        // --- lifecycle (Core) ------------------------------------------------------------ //

        /*!
            \brief
            Loads the asset and publishes the instance the static queries use. A missing or
            broken asset is logged and leaves no actions (Find fails loudly), rather than
            stopping the engine.
            \param assetFile
            The .inputactions file on disk (AssetManager::Resolve(kGameInputActionsPath)).
            \param inEditor
            True in the editor: only then are editorOnly maps (Debug) switched on.
            \param settings
            The player's settings (Core's UserSettings::input), whose bindingOverrides are
            applied on top of the asset, and which the rebind functions below write. Null = no
            rebinds (a test). An override that fits no binding is kept, unused, with one info
            line (GetParkedBindingOverrideCount), so undoing the team's change brings it back.
        */
        bool Init(const std::filesystem::path& assetFile, bool inEditor, InputSettings* settings);

        /*!
            \brief
            Works out every action's state for this frame. Core MUST call it right after
            Input::BeginFrame + PollEvents and before any system runs.
            \param dt
            Seconds since the last frame, real time: Hold and Tap time the player's fingers, so
            they keep working while the game is paused.
        */
        void Update(float dt);

        /*!  \brief Drops the asset and the static instance pointer. */
        void Shutdown();

        // --- finding --------------------------------------------------------------------- //

        /*!
            \brief
            The action at "Map/Action". Look it up once (OnCreate, a constructor) and keep the
            handle: this compares strings, the queries below do not.
            \return
            An invalid handle, with one error line per name, if the asset has no such action.
            Every query then just reads zero.
        */
        static InputActionHandle Find(std::string_view path);

        /*!
            \brief
            The action whose id (InputAction::id) is `actionId`: what a script's
            InputActionReference field holds, and what C++ gameplay should keep as a constant.
            Unlike a name, the id stays the same when the action or its map is renamed, and the
            handle follows the action through such a rename made during Play.
            \return
            An invalid handle, with one error line per id, if no action has it (deleted).
        */
        static InputActionHandle FindById(std::uint64_t actionId);

        /*!  \brief "Map/Action" of the action with this id, as named now; "" if there is none. Logs nothing. */
        static std::string GetPathById(std::uint64_t actionId);

        // --- reading (Unity's names) ----------------------------------------------------- //
        //
        // A disabled map's actions read as zero: not pressed, value 0, never performed.

        /*!  \brief Held this frame. For an Axis / Vector2: pushed at least halfway (Unity's press point). */
        static bool IsPressed(const InputActionHandle& action);

        /*!  \brief Went down this frame. True for exactly one frame per press. */
        static bool WasPressedThisFrame(const InputActionHandle& action);

        /*!  \brief Came up this frame. True for exactly one frame per release. */
        static bool WasReleasedThisFrame(const InputActionHandle& action);

        /*!
            \brief
            The action's interaction completed this frame: held long enough (Hold), released
            quickly (Tap), the last of the taps (MultiTap). Without an interaction this is
            WasPressedThisFrame. Unity: WasPerformedThisFrame.
        */
        static bool WasPerformedThisFrame(const InputActionHandle& action);

        /*!  \brief An interaction has started and not finished: a Hold being held, a MultiTap between taps. */
        static bool IsInProgress(const InputActionHandle& action);

        /*!
            \brief
            How far a Hold is, 0..1 - for a "hold to swap" ring. 1 once performed, 0 when not
            held or for other interactions. Unity: GetTimeoutCompletionPercentage.
        */
        static float GetTimeoutCompletionPercentage(const InputActionHandle& action);

        /*!
            \brief
            The value as one number: an Axis's value, a Button's 0..1 (1 for a key, the pull for
            a trigger), a Vector2's length (how far it is pushed). Unity: ReadValue<float>().
        */
        static float ReadValue(const InputActionHandle& action);

        /*!
            \brief
            The value as two numbers: a Vector2's (x, y); an Axis or Button gives (value, 0).
            Keys and sticks are kept within length 1; mouse movement is pixels, not scaled.
            Unity: ReadValue<Vector2>().
        */
        static Math::vec2 ReadVector2(const InputActionHandle& action);

        /*!
            \brief
            The action's bindings as text for a menu or a prompt: "Space / GamepadA".
            \param scheme
            Only bindings of this control scheme ("Gamepad"); empty = every binding.
        */
        static std::string GetBindingDisplayString(const InputActionHandle& action, std::string_view scheme = {});

        /*!
            \brief
            The action's "Map/Action" name as the asset names it now (it follows a rename for a
            handle from FindById); the name it was found by while there is no such action; ""
            for an invalid handle.
        */
        static std::string GetPath(const InputActionHandle& action);

        // --- maps ------------------------------------------------------------------------ //

        /*!
            \brief
            Switches a whole map on or off: a pause menu turns "Player" off while it is open,
            so walking and firing stop without each script checking the menu. A Button held
            while its map comes back on needs releasing first, so the click on "Resume" does
            not also fire a weapon. Unity: InputActionMap.Enable() / Disable().
            \return
            False for an unknown map, or for an editorOnly map in the standalone game (it
            stays off there).
        */
        static bool SetMapEnabled(std::string_view map, bool enabled);

        /*!  \brief Is the map on right now? False for an unknown map. */
        static bool IsMapEnabled(std::string_view map);

        // --- control schemes ------------------------------------------------------------- //

        /*!
            \brief
            The scheme of the binding the player used last ("Keyboard&Mouse" or "Gamepad"), so
            prompts can show the right button. Empty until something is pressed.
            Unity: PlayerInput.currentControlScheme.
        */
        static std::string GetCurrentControlScheme();

        // --- the asset (editor, rebinding, options menu) ---------------------------------- //

        /*!  \brief The team's asset as loaded (or as the editor last set it). Null before Init. */
        static const InputActionAsset* GetAsset();

        /*!
            \brief
            Replaces the asset at once - the editor calls it when it saves, so changes show up
            during Play without a restart. Handles stay valid (they find their action again by
            name, or by id for FindById's), map on/off states are kept (by map id), and keys
            already held must be released first.
        */
        static void SetAsset(const InputActionAsset& asset);

        // --- the player's rebinds (overrides) --------------------------------------------- //
        //
        // A binding is named by its id (InputBinding::id) and, for a composite, a part ("Up").
        // Overrides live in UserSettings (input/bindings) and apply at once; Core's
        // SaveUserSettings writes them to disk. GetAsset stays the team's asset: an override
        // never reaches Game.inputactions. The queries above all use the keys WITH overrides.

        /*!  \brief The key a binding uses now: the player's if rebound, else the team's. Unbound if there is no such key binding. */
        static KeyChord GetBindingKey(std::uint64_t bindingId, std::string_view part = {});

        /*!
            \brief
            Rebinds one key binding for this player. Setting the team's own key removes the
            override instead, so the file only holds real changes. Unity: ApplyBindingOverride.
            \return
            False if there is no such key binding (a stick has no key), its action is not
            rebindable, or the chord cannot be saved (a modifier key with modifiers).
        */
        static bool SetBindingOverride(std::uint64_t bindingId, std::string_view part, const KeyChord& chord);

        /*!  \brief Back to the team's key. False if it was not rebound. Unity: RemoveBindingOverride. */
        static bool RemoveBindingOverride(std::uint64_t bindingId, std::string_view part = {});

        /*!  \brief Every binding back to the team's keys ("Reset to defaults"). Unity: RemoveAllBindingOverrides. */
        static void RemoveAllBindingOverrides();

        /*!  \brief Has the player rebound this one? */
        static bool HasBindingOverride(std::uint64_t bindingId, std::string_view part = {});

        /*!
            \brief
            How many of the player's rebinds fit no binding right now: the team deleted the
            binding, or made its action not rebindable. They stay in UserSettings.json, unused
            ("parked"), so undoing the change brings them back; Reset or Clear Rebinds drops them.
        */
        static std::size_t GetParkedBindingOverrideCount();

    private:

        struct Impl;
        Impl* m_impl = nullptr;

        // The published instance's Impl, or null before Init and after Shutdown. Every static
        // query starts here.
        static Impl* Current();

    };  // INPUTACTIONS CLASS

}   // NAMESPACE CRUCIBLE
