/*************************************************************************
* \file:         InputBinding.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          9 December 2026
* \version       1.0
* \brief         One binding of an InputAction (a key, a W/A/S/D composite
*                or a stick), and the player's rebind of it.
*                Part of Crucible.ScriptCore.dll.
*
* \details
*    For an options menu. A Vector2 composite (Move's W/A/S/D) is ONE
*    binding with four parts ("Up", "Down", "Left", "Right"); each part has
*    its own key, so the part name picks it. A plain key binding has no
*    parts: leave part out. A stick or mouse binding has no key at all.
*
*        foreach (InputBinding b in jump.Bindings)
*            if (b.ControlScheme == "Gamepad") label.Text = b.GetKeyText();   // "GamepadA"
*        b.ApplyOverride("Ctrl+K");       // the player's rebind, applied at once
*        InputActions.SaveBindingOverrides();
*
*    Keys are text: "Space", "Ctrl+K", "MouseLeft", "None" (unbound) - the
*    same text UserSettings.json holds. A rebind is the PLAYER's (Unity: a
*    binding override): the team's keys in Game.inputactions never change.
*
*    C++ side: Engine/src/Scripting/Bindings/InputActionBindings.cpp.
*
**************************************************************************/
using System.Runtime.CompilerServices;

namespace Crucible
{
    /// <summary>One binding of an action: a key, a composite (W/A/S/D) or a stick.</summary>
    public sealed class InputBinding
    {
        internal InputBinding(InputAction action, uint slot, int index)
        {
            Action = action;
            ulong id;
            int analog;
            if (GetBindingInfoInternal(slot, index, out id, out analog) != 0)
            {
                Id = id;
                IsAnalog = analog != 0;
            }
            ControlScheme = GetBindingSchemeInternal(slot, index) ?? "";
            string parts = GetBindingPartsInternal(slot, index) ?? "";
            Parts = parts.Length == 0 ? new string[0] : parts.Split('\n');
        }

        /// <summary>The action it belongs to.</summary>
        public InputAction Action { get; }

        /// <summary>Its id in Game.inputactions: stays the same when the team edits it, so rebinds survive.</summary>
        public ulong Id { get; }

        /// <summary>"Keyboard&amp;Mouse", "Gamepad", or "" for none.</summary>
        public string ControlScheme { get; }

        /// <summary>A composite's part names ("Up", "Down", "Left", "Right"); empty for a plain key or a stick.</summary>
        public string[] Parts { get; }

        /// <summary>A composite: rebind its parts one by one.</summary>
        public bool IsComposite => Parts.Length > 0;

        /// <summary>A stick, trigger or mouse movement: there is no key to rebind.</summary>
        public bool IsAnalog { get; }

        /// <summary>The key it uses now - the player's rebind, else the team's - as text ("Ctrl+K", "None").</summary>
        public string GetKeyText(string part = "") { return GetKeyTextInternal(Id, part) ?? ""; }

        /// <summary>Just the key, without modifiers (KeyCode.Unknown when unbound).</summary>
        public KeyCode GetKey(string part = "") { int key; return GetKeyInternal(Id, part, out key) != 0 ? (KeyCode)key : KeyCode.Unknown; }

        /// <summary>Has the player rebound it?</summary>
        public bool HasOverride(string part = "") { int v; return HasOverrideInternal(Id, part, out v) != 0 && v != 0; }

        /// <summary>
        /// The player's rebind ("Ctrl+K", "LeftShift", "None" to unbind), applied at once; saved by
        /// InputActions.SaveBindingOverrides. Giving the team's own key removes the rebind.
        /// Unity: ApplyBindingOverride. False for text that is no key, or an action that is not
        /// Rebindable, or a part it doesn't have.
        /// </summary>
        public bool ApplyOverride(string keyText, string part = "") { return SetOverrideInternal(Id, part, keyText) != 0; }

        /// <summary>The same, for a key with no modifiers.</summary>
        public bool ApplyOverride(KeyCode key, string part = "") { return SetOverrideKeyInternal(Id, part, (int)key) != 0; }

        /// <summary>Back to the team's key. Unity: RemoveBindingOverride.</summary>
        public bool RemoveOverride(string part = "") { return RemoveOverrideInternal(Id, part) != 0; }

        public override string ToString() { return Action.Path + " [" + ControlScheme + "]"; }

        // --- internal calls (InputActionBindings.cpp) ------------------------------------ //

        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int GetBindingInfoInternal(uint slot, int index, out ulong id, out int analog);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern string GetBindingPartsInternal(uint slot, int index);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern string GetBindingSchemeInternal(uint slot, int index);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern string GetKeyTextInternal(ulong id, string part);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int GetKeyInternal(ulong id, string part, out int key);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int HasOverrideInternal(ulong id, string part, out int value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int SetOverrideInternal(ulong id, string part, string keyText);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int SetOverrideKeyInternal(ulong id, string part, int key);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int RemoveOverrideInternal(ulong id, string part);
    }
}
