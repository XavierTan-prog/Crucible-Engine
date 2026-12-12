/*************************************************************************
* \file:         InputActionMap.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          9 December 2026
* \version       1.0
* \brief         A named group of actions ("Player", "UI") that is switched
*                on and off together. Part of Crucible.ScriptCore.dll.
*
* \details
*    Unity's InputActionMap. A menu turns the game's controls off while it
*    is open, and nothing else has to check whether a menu is up:
*
*        InputActions.FindActionMap("Player").Disable();   // pause menu opens
*        InputActions.FindActionMap("Player").Enable();    // and closes
*
*    A Button held while its map comes back on has to be let go first, so
*    the click on "Resume" doesn't also fire a weapon. The "Debug" map is
*    editor-only: it stays off in the built game, whatever a script asks.
*
*    C++ side: Engine/src/Scripting/Bindings/InputActionBindings.cpp.
*
**************************************************************************/
using System.Runtime.CompilerServices;

namespace Crucible
{
    /// <summary>A group of actions switched on and off together. Get one from InputActions.FindActionMap.</summary>
    public sealed class InputActionMap
    {
        internal InputActionMap(string name) { Name = name; }

        /// <summary>The map's name ("Player").</summary>
        public string Name { get; }

        /// <summary>Is there a map with this name?</summary>
        public bool IsValid
        {
            get
            {
                foreach (string name in InputActions.ActionMapNames) if (name == Name) return true;
                return false;
            }
        }

        /// <summary>Is it on right now?</summary>
        public bool Enabled { get { int v; return IsEnabledInternal(Name, out v) != 0 && v != 0; } }

        /// <summary>Switches it on. False for an unknown map, or an editor-only one in the built game.</summary>
        public bool Enable() { return SetEnabledInternal(Name, 1) != 0; }

        /// <summary>Switches it off: its actions read as not pressed until it is on again.</summary>
        public bool Disable() { return SetEnabledInternal(Name, 0) != 0; }

        /// <summary>Its actions' names, in the asset's order.</summary>
        public string[] ActionNames
        {
            get
            {
                string joined = GetActionNamesInternal(Name) ?? "";
                return joined.Length == 0 ? new string[0] : joined.Split('\n');
            }
        }

        /// <summary>One of its actions, by name ("Jump").</summary>
        public InputAction FindAction(string actionName) { return InputActions.FindAction(Name + "/" + actionName); }

        public override string ToString() { return Name; }

        // --- internal calls (InputActionBindings.cpp) ------------------------------------ //

        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int SetEnabledInternal(string map, int enabled);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int IsEnabledInternal(string map, out int value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern string GetActionNamesInternal(string map);
    }
}
