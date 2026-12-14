/*************************************************************************
* \file:         InputActions.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          9 December 2026
* \version       1.1
* \brief         The game's Input Actions asset (Assets/Config/
*                Game.inputactions): find its maps and actions, and save
*                the player's rebinds. Part of Crucible.ScriptCore.dll.
*
* \details
*    Unity's InputActionAsset, for the one project-wide asset. Scripts
*    normally get actions from InputActionReference fields instead, which
*    survive renames; these are for code without an Inspector:
*
*        InputAction jump = InputActions.FindAction("Player/Jump");   // breaks on a rename
*        InputAction jump = InputActions.FindActionById(0xc83e5a1d7f02b964);
*        InputActionMap player = InputActions.FindActionMap("Player");
*        string scheme = InputActions.CurrentControlScheme;   // "Gamepad" -> show pad prompts
*
*    Rebinding: InputBinding.ApplyOverride (or InputRebind for "press a
*    key"), then SaveBindingOverrides on "Apply" or when the menu closes.
*    Raw keys (Input.IsPressed(KeyCode.K)) still work for test scripts.
*
*    C++ side: Engine/src/Scripting/Bindings/InputActionBindings.cpp.
*
*    v1.1 (12 December 2026): FindActionById.
*
**************************************************************************/
using System.Runtime.CompilerServices;

namespace Crucible
{
    /// <summary>The game's actions: find them, and save the player's rebinds.</summary>
    public static class InputActions
    {
        /// <summary>
        /// The action at "Map/Action" ("Player/Jump"). Find it once (OnCreate) and keep it. A wrong
        /// name logs one error and gives an action that never reads as pressed (IsValid false).
        /// </summary>
        public static InputAction FindAction(string path)
        {
            path = path ?? "";
            uint slot;
            if (FindInternal(path, out slot) == 0) slot = InputAction.InvalidSlot;
            return new InputAction(path, slot);
        }

        /// <summary>
        /// The action with this id (Game.inputactions' "id", shown in the Input Actions window). What
        /// an InputActionReference field uses; unlike a name, a rename doesn't change it. A deleted
        /// action logs one error and gives an action that never reads as pressed (IsValid false).
        /// </summary>
        public static InputAction FindActionById(ulong id)
        {
            uint slot;
            if (FindByIdInternal(id, out slot) == 0) slot = InputAction.InvalidSlot;
            return new InputAction("(missing action " + id.ToString("x16") + ")", slot);
        }

        /// <summary>A map by name ("Player"). IsValid is false if there is none.</summary>
        public static InputActionMap FindActionMap(string name) { return new InputActionMap(name ?? ""); }

        /// <summary>Every map's name, in the asset's order.</summary>
        public static string[] ActionMapNames
        {
            get
            {
                string joined = GetMapNamesInternal() ?? "";
                return joined.Length == 0 ? new string[0] : joined.Split('\n');
            }
        }

        /// <summary>
        /// The control scheme of whatever the player used last: "Keyboard&amp;Mouse" or "Gamepad"
        /// ("" until something is pressed). Unity: PlayerInput.currentControlScheme.
        /// </summary>
        public static string CurrentControlScheme { get { return GetCurrentControlSchemeInternal() ?? ""; } }

        /// <summary>Every rebind back to the team's keys ("Reset to defaults"). Save afterwards to keep it.</summary>
        public static void RemoveAllBindingOverrides() { RemoveAllBindingOverridesInternal(); }

        /// <summary>
        /// Writes the player's rebinds (and every other player setting) to UserSettings.json, so the
        /// next launch starts with them. False if the file could not be written.
        /// </summary>
        public static bool SaveBindingOverrides() { return InputSettings.Save(); }

        // --- internal calls (InputActionBindings.cpp) ------------------------------------ //

        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int FindInternal(string path, out uint slot);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int FindByIdInternal(ulong id, out uint slot);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern string GetMapNamesInternal();
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern string GetCurrentControlSchemeInternal();
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int RemoveAllBindingOverridesInternal();
    }
}
