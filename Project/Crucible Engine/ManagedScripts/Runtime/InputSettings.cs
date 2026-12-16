/*************************************************************************
* \file:         InputSettings.cs
* \author:       Tan Chun Kwang Xavier
* \par:          Email: chunkwangxavier.tan@digipen.edu
* \date          2 November 2026
* \version       1.2
* \brief         The player's controls settings: look sensitivity and
*                invert Y. Part of Crucible.ScriptCore.dll.
*
* \details
*    These are the PLAYER'S settings (UserSettings.json, next to the .exe),
*    not the scene's: the same values for every scene and every mech, kept
*    between launches, never in git. Build an options menu on them:
*
*        InputSettings.MouseSensitivity = slider;   // applies this frame
*        InputSettings.Save();                      // on "Apply" / menu close
*
*    A change applies at once; Save() writes it to the file so the next
*    launch starts with it (Audio.SaveSettings writes the same file - either
*    saves everything). Not undone by Stop: like the audio volumes, a change
*    made in Play stays until the editor closes, and is kept for good only
*    once saved.
*
*    Keys are not here: they are Input Actions bindings (Assets/Config/
*    Game.inputactions). Rebind one with InputBinding.ApplyOverride or
*    InputRebind, as the options menu (KeyBindOptions.cs) does.
*
*    v1.1 (Hugo Low Ren Hao): the six key properties became [Obsolete]
*    shims over Input Actions bindings.
*
*    v1.2 (Hugo Low Ren Hao): those shims and ResetKeys removed; use
*    InputActions.RemoveAllBindingOverrides to put every key back.
*
*    C++ side: Engine/src/Scripting/Bindings/InputSettingsBindings.cpp.
*
**************************************************************************/
using System.Runtime.CompilerServices;

namespace Crucible
{
    /// <summary>The player's look sensitivity and invert Y (UserSettings.json).</summary>
    public static class InputSettings
    {
        // --- look ---------------------------------------------------------------- //

        /// <summary>Mouse look multiplier, 0.1 .. 10 (1 = as the designer tuned it).</summary>
        public static float MouseSensitivity
        {
            get { float v; return GetMouseSensitivityInternal(out v) != 0 ? v : 1f; }
            set { SetMouseSensitivityInternal(ref value); }
        }

        /// <summary>Right-stick look multiplier, 0.1 .. 10.</summary>
        public static float StickSensitivity
        {
            get { float v; return GetStickSensitivityInternal(out v) != 0 ? v : 1f; }
            set { SetStickSensitivityInternal(ref value); }
        }

        /// <summary>Up on the mouse / right stick looks down.</summary>
        public static bool InvertY
        {
            get { int v; return GetInvertYInternal(out v) != 0 && v != 0; }
            set { SetInvertYInternal(value ? 1 : 0); }
        }

        /// <summary>Writes every player setting to UserSettings.json. False if it could not.</summary>
        public static bool Save() { return SaveInternal() != 0; }

        // --- internal calls (InputSettingsBindings.cpp) -------------------------- //

        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int GetMouseSensitivityInternal(out float value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int SetMouseSensitivityInternal(ref float value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int GetStickSensitivityInternal(out float value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int SetStickSensitivityInternal(ref float value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int GetInvertYInternal(out int value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int SetInvertYInternal(int value);

        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int SaveInternal();
    }
}
