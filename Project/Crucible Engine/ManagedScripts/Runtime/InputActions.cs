/*************************************************************************
* \file:         InputActions.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          9 December 2026
* \version       1.0
* \brief         The game's Input Actions asset (Assets/Config/
*                Game.inputactions): find its maps and actions, and save
*                the player's rebinds. Part of Crucible.ScriptCore.dll.
*
* \details
*    Unity's InputActionAsset, for the one project-wide asset:
*
*        InputAction jump = InputActions.FindAction("Player/Jump");
*        InputActionMap player = InputActions.FindActionMap("Player");
*        string scheme = InputActions.CurrentControlScheme;   // "Gamepad" -> show pad prompts
*
*    Rebinding: InputBinding.ApplyOverride (or InputRebind for "press a
*    key"), then SaveBindingOverrides on "Apply" or when the menu closes.
*    Raw keys (Input.IsPressed(KeyCode.K)) still work for test scripts.
*
*    C++ side: Engine/src/Scripting/Bindings/InputActionBindings.cpp.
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
            if (FindInternal(path, out slot) == 0) slot = 0xFFFFFFFF;
            int slash = path.IndexOf('/');
            return slash < 0 ? new InputAction("", path, slot)
                             : new InputAction(path.Substring(0, slash), path.Substring(slash + 1), slot);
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
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern string GetMapNamesInternal();
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern string GetCurrentControlSchemeInternal();
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int RemoveAllBindingOverridesInternal();
    }
}
